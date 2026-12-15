using Npgsql;

namespace SportStats.ControlledIngestion;

internal enum TargetRole { Ingest, TrialReader }

/// <summary>The only targets the tool accepts: the trial database with the ingest role (writes) or the trial
/// reader role (lookups). sportstats_test, the commit probe and every other name or role are refused before any query.</summary>
internal static class TargetConfiguration
{
    internal const string Database = "sportstats_ingest_trial";
    internal const string IngestRole = "sportstats_ingest";
    internal const string ReaderRole = "sportstats_trial_reader";
    internal const string Marker = "sportstats-p5-disposable:sportstats_ingest_trial";
    internal const string IngestVariable = "SPORTSTATS_INGEST_CONNECTION_STRING";
    internal const string ReaderVariable = "SPORTSTATS_TRIAL_READER_CONNECTION_STRING";
    internal const string TokenVariable = "FootballData__ApiToken";
    internal const string OptionsVariable = "PGOPTIONS";
    internal const string OptionsRefused = "Target refused: pgoptions_set. Unset PGOPTIONS; its value is not shown.";
    internal const string ConfigurationRefused = "Target refused: the explicit nonpooled sportstats_ingest_trial configuration for the expected role is required.";
    internal const string IdentityRefused = "Target refused: database identity, role or marker verification failed.";
    private const string ApplicationName = "SportStats.ControlledIngestion";

    internal const string ServerIdentitySql = """
        SELECT pg_catalog.current_database(), current_user, session_user,
               r.rolsuper, r.rolcreatedb, r.rolcreaterole, r.rolbypassrls, r.rolreplication,
               EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.member = r.oid),
               pg_catalog.shobj_description(d.oid, 'pg_database'), pg_catalog.current_setting('role')
        FROM pg_catalog.pg_roles r
        JOIN pg_catalog.pg_database d ON d.datname = pg_catalog.current_database()
        WHERE r.rolname = current_user
        """;

    internal static string RoleName(TargetRole role) => role == TargetRole.Ingest ? IngestRole : ReaderRole;

    /// <summary>Npgsql applies PGOPTIONS when the connection string has no Options, so it could change session settings
    /// behind the checks below. Any value, even an empty one, is refused.</summary>
    internal static void RefuseAmbientOptions(string? value)
    {
        if (value is not null) throw new TargetRefusedException(OptionsRefused);
    }

    /// <summary>Returns the hardened connection string. Never echoes any part of the input.</summary>
    internal static string Validate(string? value, TargetRole role)
    {
        NpgsqlConnectionStringBuilder settings;
        try
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException();
            settings = new NpgsqlConnectionStringBuilder(value);
        }
        catch
        {
            throw new TargetRefusedException(ConfigurationRefused);
        }
        if (!string.Equals(settings.Database, Database, StringComparison.Ordinal)
            || !string.Equals(settings.Username, RoleName(role), StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(settings.Host) || settings.Host.Contains(',', StringComparison.Ordinal)
            // Pooling and enlist must be switched off by the operator, not silently corrected here.
            || settings.Pooling || settings.Enlist
            || !string.IsNullOrEmpty(settings.Options) || !string.IsNullOrEmpty(settings.SearchPath))
            throw new TargetRefusedException(ConfigurationRefused);
        settings.IncludeErrorDetail = false;
        settings.LogParameters = false;
        settings.PersistSecurityInfo = false;
        settings.ApplicationName = ApplicationName;
        // Explicit values win over PGCLIENTENCODING and PGTZ; another client encoding could store garbled names.
        settings.ClientEncoding = "UTF8";
        settings.Encoding = "UTF8";
        settings.Timezone = "UTC";
        return settings.ConnectionString;
    }

    internal static void VerifyServerIdentity(TargetRole role, string? database, string? currentUser, string? sessionUser,
        bool superuser, bool createDb, bool createRole, bool bypassRls, bool replication, bool memberOfAnyRole,
        string? marker, string? roleSetting)
    {
        var expected = RoleName(role);
        if (!string.Equals(database, Database, StringComparison.Ordinal)
            || !string.Equals(currentUser, expected, StringComparison.Ordinal)
            || !string.Equals(sessionUser, expected, StringComparison.Ordinal)
            || superuser || createDb || createRole || bypassRls || replication || memberOfAnyRole
            || !string.Equals(marker, Marker, StringComparison.Ordinal)
            || !string.Equals(roleSetting, "none", StringComparison.Ordinal))
            throw new TargetRefusedException(IdentityRefused);
    }

    internal static async Task VerifyServerIdentityAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        TargetRole role, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(ServerIdentitySql, connection, transaction) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new TargetRefusedException(IdentityRefused);
        VerifyServerIdentity(role, reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3),
            reader.GetBoolean(4), reader.GetBoolean(5), reader.GetBoolean(6), reader.GetBoolean(7), reader.GetBoolean(8),
            reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10));
        if (await reader.ReadAsync(token)) throw new TargetRefusedException(IdentityRefused);
    }
}

/// <summary>Carries only a fixed message. Never an inner exception, which could name the endpoint.</summary>
internal sealed class TargetRefusedException(string message) : Exception(message);
