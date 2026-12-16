using System.Globalization;

namespace SportStats.ControlledIngestion;

internal enum ControlledIngestionMode { Preview, Commit, IngestCommit, LookupBootstrap, LookupBatch, LookupRecentForm }

/// <summary>Exact flags only. No duplicates, no free values except the validated lookup triple.</summary>
internal sealed record ControlledIngestionOptions(ControlledIngestionMode Mode, Guid? StateId = null,
    string? IdempotencyKey = null, string? Fingerprint = null)
{
    internal const string Usage = "No requests made. Usage: [--preview] | --commit | --ingest --commit | --lookup bootstrap | "
        + "--lookup batch --state <guid> --key <key> --fingerprint <64 hex> | --lookup recent-form --state <guid>";

    internal static bool TryParse(IReadOnlyList<string> args, out ControlledIngestionOptions options)
    {
        options = new(ControlledIngestionMode.Preview);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? lookup = null, state = null, key = null, fingerprint = null;
        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            if (!seen.Add(argument)) return false;
            switch (argument)
            {
                case "--preview" or "--commit" or "--ingest": break;
                case "--lookup" when i + 1 < args.Count: lookup = args[++i]; break;
                case "--state" when i + 1 < args.Count: state = args[++i]; break;
                case "--key" when i + 1 < args.Count: key = args[++i]; break;
                case "--fingerprint" when i + 1 < args.Count: fingerprint = args[++i]; break;
                default: return false;
            }
        }
        bool Has(string flag) => seen.Contains(flag);
        var lookupValues = state is not null || key is not null || fingerprint is not null;
        if (lookup is not null)
        {
            if (Has("--preview") || Has("--commit") || Has("--ingest")) return false;
            if (lookup == "bootstrap" && !lookupValues)
            {
                options = new(ControlledIngestionMode.LookupBootstrap);
                return true;
            }
            if (lookup == "recent-form" && key is null && fingerprint is null
                && Guid.TryParseExact(state, "D", out var formState) && formState != Guid.Empty)
            {
                options = new(ControlledIngestionMode.LookupRecentForm, formState);
                return true;
            }
            if (lookup != "batch" || !Guid.TryParseExact(state, "D", out var stateId) || stateId == Guid.Empty
                || !ValidKey(key) || !ValidFingerprint(fingerprint)) return false;
            options = new(ControlledIngestionMode.LookupBatch, stateId, key, fingerprint);
            return true;
        }
        if (lookupValues) return false;
        if (Has("--preview")) { if (Has("--commit") || Has("--ingest")) return false; return true; }
        if (Has("--ingest")) { if (!Has("--commit")) return false; options = new(ControlledIngestionMode.IngestCommit); return true; }
        if (Has("--commit")) { options = new(ControlledIngestionMode.Commit); return true; }
        return true;
    }

    internal static bool ValidKey(string? key) => key is { Length: > 0 and <= 128 }
        && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    internal static bool ValidFingerprint(string? value) => value is { Length: 64 }
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static string NewIdempotencyKey(DateTime utcNow, Guid random) =>
        "p5-trial-" + utcNow.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture) + "-" + random.ToString("N")[..8];
}
