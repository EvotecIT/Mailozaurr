using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mailozaurr;

/// <summary>How an IMAP cursor detects changes. The mode is fixed when the cursor is created.</summary>
internal enum ImapSyncMode {
    /// <summary>Compares UIDs and flags with the snapshot in the cursor.</summary>
    Uid,
    /// <summary>Finds flag changes with CONDSTORE and removed messages with the UID snapshot in the cursor.</summary>
    CondStore,
    /// <summary>Finds changed and removed messages with QRESYNC. The cursor holds no snapshot.</summary>
    QuickResync
}

/// <summary>Resume state for one IMAP folder, carried by the caller as an opaque string.</summary>
internal sealed class ImapSyncCursor {
    private const string Prefix = "imap-v1.";
    private const int MaximumLength = 16 * 1024 * 1024;
    private const int MaximumSnapshotMessages = 5_000_000;

    /// <summary>Account and folder that created the cursor.</summary>
    internal string Scope { get; set; } = string.Empty;
    internal uint UidValidity { get; set; }
    internal ImapSyncMode Mode { get; set; }
    /// <summary>Changes up to this mod-sequence have been returned.</summary>
    internal ulong ModSeq { get; set; }
    /// <summary>QRESYNC only: existing messages are still being listed by UID.</summary>
    internal bool Listing { get; set; }
    /// <summary>QRESYNC only: the highest UID listed so far.</summary>
    internal uint LastUid { get; set; }
    /// <summary>Returned messages and, in UID mode, the flags they had. Unused with QRESYNC.</summary>
    internal Dictionary<uint, string> Known { get; } = new();

    internal string Encode() {
        var payload = new ImapSyncCursorPayload {
            Scope = Scope,
            UidValidity = UidValidity,
            Mode = (int)Mode,
            ModSeq = ModSeq,
            Listing = Listing,
            LastUid = LastUid,
            Known = Known.Count == 0 ? null : Known
                .GroupBy(entry => entry.Value, entry => entry.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, FormatUids, StringComparer.Ordinal)
        };
        var encoded = Prefix + MailChangeFeedService.EncodeBase64Url(
            JsonSerializer.Serialize(payload, ImapSyncCursorJsonContext.Default.ImapSyncCursorPayload));
        if (encoded.Length > MaximumLength) {
            throw new NotSupportedException("The IMAP folder is too large to synchronize without QRESYNC. Synchronize smaller folders instead.");
        }
        return encoded;
    }

    internal static ImapSyncCursor Parse(string value, string parameterName) {
        var text = value.Trim();
        try {
            if (text.Length > MaximumLength || !text.StartsWith(Prefix, StringComparison.Ordinal)) throw new FormatException();
            var payload = JsonSerializer.Deserialize(
                MailChangeFeedService.DecodeBase64Url(text.Substring(Prefix.Length)),
                ImapSyncCursorJsonContext.Default.ImapSyncCursorPayload);
            if (payload == null || string.IsNullOrEmpty(payload.Scope) || payload.UidValidity == 0 ||
                payload.Mode is < 0 or > (int)ImapSyncMode.QuickResync) throw new FormatException();
            var cursor = new ImapSyncCursor {
                Scope = payload.Scope!,
                UidValidity = payload.UidValidity,
                Mode = (ImapSyncMode)payload.Mode,
                ModSeq = payload.ModSeq,
                Listing = payload.Listing,
                LastUid = payload.LastUid
            };
            foreach (var group in payload.Known ?? new Dictionary<string, string>()) {
                foreach (var uid in ParseUids(group.Value, MaximumSnapshotMessages - cursor.Known.Count)) cursor.Known.Add(uid, group.Key);
            }
            return cursor;
        } catch (Exception ex) when (ex is FormatException or JsonException or OverflowException or ArgumentException) {
            throw new ArgumentException("The IMAP cursor is invalid. Use the NextCursor value from an earlier IMAP read.", parameterName, ex);
        }
    }

    private static string FormatUids(IEnumerable<uint> uids) {
        var builder = new StringBuilder();
        var ordered = uids.OrderBy(uid => uid).ToArray();
        for (int start = 0, end; start < ordered.Length; start = end + 1) {
            end = start;
            while (end + 1 < ordered.Length && ordered[end + 1] == ordered[end] + 1) end++;
            if (builder.Length > 0) builder.Append(',');
            builder.Append(ordered[start].ToString(CultureInfo.InvariantCulture));
            if (end > start) builder.Append(':').Append(ordered[end].ToString(CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    private static IEnumerable<uint> ParseUids(string value, long remaining) {
        foreach (var part in value.Split(',')) {
            var separator = part.IndexOf(':');
            var first = ParseUid(separator < 0 ? part : part.Substring(0, separator));
            var last = separator < 0 ? first : ParseUid(part.Substring(separator + 1));
            remaining -= (long)last - first + 1;
            if (last < first || remaining < 0) throw new FormatException();
            for (ulong uid = first; uid <= last; uid++) yield return (uint)uid;
        }
    }

    private static uint ParseUid(string value) {
        var uid = uint.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        return uid == 0 ? throw new FormatException() : uid;
    }
}

internal sealed class ImapSyncCursorPayload {
    [JsonPropertyName("s")] public string? Scope { get; set; }
    [JsonPropertyName("v")] public uint UidValidity { get; set; }
    [JsonPropertyName("m")] public int Mode { get; set; }
    [JsonPropertyName("q")] public ulong ModSeq { get; set; }
    [JsonPropertyName("l")] public bool Listing { get; set; }
    [JsonPropertyName("u")] public uint LastUid { get; set; }
    [JsonPropertyName("k")] public Dictionary<string, string>? Known { get; set; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(ImapSyncCursorPayload))]
internal partial class ImapSyncCursorJsonContext : JsonSerializerContext;
