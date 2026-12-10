using System.Text;

namespace SportStats.Domain;

/// <summary>
/// Maximum lengths, in UTF-8 bytes, for text used in keys and indexes. The same limits are shared with the
/// database check constraints (<c>octet_length</c>), so the domain and the database reject the same values.
/// </summary>
public static class TextByteBounds
{
    /// <summary>Provider key, in UTF-8 bytes.</summary>
    public const int ProviderKey = 64;
    /// <summary>External identity scope, in UTF-8 bytes.</summary>
    public const int IdentityScope = 128;
    /// <summary>Provider external id, in UTF-8 bytes.</summary>
    public const int ExternalId = 64;
    /// <summary>Provider match id, in UTF-8 bytes.</summary>
    public const int ProviderMatchId = 64;
    /// <summary>Table type, scope and stage tokens, in UTF-8 bytes.</summary>
    public const int ScopeToken = 32;
    /// <summary>Encoded stage key (stage bound plus the one-byte marker), in UTF-8 bytes.</summary>
    public const int StageKey = 33;
    /// <summary>Group, in UTF-8 bytes. An empty group is allowed.</summary>
    public const int Group = 128;
    /// <summary>Encoded group key (group bound plus the one-byte marker), in UTF-8 bytes.</summary>
    public const int GroupKey = 129;
    /// <summary>Ingestion idempotency key, in UTF-8 bytes.</summary>
    public const int IdempotencyKey = 384;
    /// <summary>Sport code, in UTF-8 bytes.</summary>
    public const int SportCode = 32;
    /// <summary>Competition code, in UTF-8 bytes.</summary>
    public const int CompetitionCode = 64;
    /// <summary>Season key, in UTF-8 bytes.</summary>
    public const int SeasonKey = 32;
    /// <summary>Match status, in UTF-8 bytes.</summary>
    public const int MatchStatus = 32;

    /// <summary>
    /// True when <paramref name="value"/> is not null and its UTF-8 byte count is at most <paramref name="maxBytes"/>.
    /// Does not check minimum length or blankness.
    /// </summary>
    public static bool Within(string? value, int maxBytes) => value is not null && Encoding.UTF8.GetByteCount(value) <= maxBytes;
}
