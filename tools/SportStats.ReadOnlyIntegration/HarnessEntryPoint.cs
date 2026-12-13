using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SportStats.ReadOnlyIntegration;

internal static class HarnessEntryPoint
{
    internal const int MaximumApprovalBytes = 16384;

    public static async Task<int> Main(string[] args)
    {
        HarnessReport report;
        using var processDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        try
        {
            report = await Task.Run(() => ExecuteAsync(args, Console.OpenStandardInput(), ArtifactHash,
                async request =>
                {
                    HarnessConfiguration? configuration = null;
                    var artifact = ArtifactHash();
                    return await ReadOnlyApiHarness.RunAsync(
                        () => { configuration = HarnessApproval.Validate(request, artifact); return true; },
                        () => new InProcessReadOnlyApiTransport(configuration!, () =>
                        {
                            // Recheck the approval lease before every fresh connection.
                            var current = HarnessApproval.Validate(request, artifact);
                            return new NpgsqlReadOnlySession(current.ConnectionString,
                                current.ExpectedDatabase, current.ExpectedRole);
                        }), processDeadline.Token);
                }, processDeadline.Token), processDeadline.Token).WaitAsync(processDeadline.Token);
        }
        catch (OperationCanceledException) { report = new(HarnessStatus.TimedOut); }
        catch { report = new(HarnessStatus.Failed); }

        // The only process output is a fixed category and bounded public counts.
        try { Console.WriteLine(Format(report)); }
        catch { return 2; }
        return report.Status == HarnessStatus.Passed ? 0 : 2;
    }

    internal static async Task<HarnessReport> ExecuteAsync(string[] args, Stream approvalInput,
        Func<string> artifactHash, Func<HarnessApprovalRequest, Task<HarnessReport>> execute,
        CancellationToken cancellationToken = default)
    {
        if (args.Length != 1 || args[0] != "--approved-readonly") return new(HarnessStatus.Refused);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            using var bytes = new MemoryStream();
            var chunk = new byte[1024];
            int read;
            while ((read = await approvalInput.ReadAsync(chunk, deadline.Token).AsTask().WaitAsync(deadline.Token)) != 0)
            {
                if (bytes.Length + read > MaximumApprovalBytes) return new(HarnessStatus.Refused);
                bytes.Write(chunk, 0, read);
            }
            using var document = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) return new(HarnessStatus.Refused);
            var names = document.RootElement.EnumerateObject().Select(x => x.Name).ToArray();
            if (names.Length != names.Distinct(StringComparer.Ordinal).Count()) return new(HarnessStatus.Refused);
            var request = document.RootElement.Deserialize<HarnessApprovalRequest>(new JsonSerializerOptions
            {
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                PropertyNameCaseInsensitive = false
            });
            if (request is null) return new(HarnessStatus.Refused);
            _ = HarnessApproval.Validate(request, artifactHash());
            deadline.Token.ThrowIfCancellationRequested();
            return await execute(request);
        }
        catch { return new(HarnessStatus.Refused); }
    }

    internal static string Format(HarnessReport report) => report.Status switch
    {
        HarnessStatus.Passed when report.CompetitionCount is >= 0 and <= 2 && report.SeasonCount is >= 0 and <= 2
            => $"READONLY|PASSED|{report.CompetitionCount}|{report.SeasonCount}",
        HarnessStatus.Partial when report.CompetitionCount is >= 0 and <= 2 && report.SeasonCount is >= 0 and <= 2
            => $"READONLY|PARTIAL|{report.CompetitionCount}|{report.SeasonCount}",
        HarnessStatus.Refused => "READONLY|REFUSED",
        HarnessStatus.TimedOut => "READONLY|TIMED_OUT",
        _ => "READONLY|FAILED"
    };

    private static string ArtifactHash()
    {
        // Bind every file in the reviewed, immutable output bundle, including
        // native/apphost binaries, rather than just this executable.
        var root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(path => Path.GetRelativePath(root, path), StringComparer.Ordinal);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            var name = System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(root, file).Replace('\\', '/'));
            hash.AppendData(BitConverter.GetBytes(name.Length));
            hash.AppendData(name);
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
