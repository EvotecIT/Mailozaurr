using System.Globalization;

namespace Mailozaurr;

/// <summary>When a mailbox answers by itself.</summary>
public enum GraphAutomaticReplyStatus {
    /// <summary>Never.</summary>
    Disabled,
    /// <summary>Until it is turned off.</summary>
    AlwaysEnabled,
    /// <summary>Between the scheduled start and end.</summary>
    Scheduled
}

/// <summary>Senders outside the organization who get the external reply.</summary>
public enum GraphAutomaticReplyAudience {
    /// <summary>Nobody outside the organization.</summary>
    None,
    /// <summary>Only senders in the contacts of the mailbox.</summary>
    ContactsOnly,
    /// <summary>Everybody.</summary>
    All
}

/// <summary>Automatic replies (out of office) of a mailbox.</summary>
public sealed class GraphAutomaticReplies {
    /// <summary>User principal name of the mailbox.</summary>
    public string UserPrincipalName { get; internal set; } = string.Empty;

    /// <summary>When the mailbox answers by itself.</summary>
    public GraphAutomaticReplyStatus Status { get; internal set; }

    /// <summary>Start of the schedule, in UTC. It matters only while <see cref="Status"/> is Scheduled.</summary>
    public DateTimeOffset? Start { get; internal set; }

    /// <summary>End of the schedule, in UTC. It matters only while <see cref="Status"/> is Scheduled.</summary>
    public DateTimeOffset? End { get; internal set; }

    /// <summary>Reply to senders in the organization, usually HTML.</summary>
    public string InternalMessage { get; internal set; } = string.Empty;

    /// <summary>Reply to senders outside the organization, usually HTML.</summary>
    public string ExternalMessage { get; internal set; } = string.Empty;

    /// <summary>Senders outside the organization who get <see cref="ExternalMessage"/>.</summary>
    public GraphAutomaticReplyAudience ExternalAudience { get; internal set; }

    /// <summary>Reads the <c>automaticRepliesSetting</c> object of Microsoft Graph.</summary>
    internal static GraphAutomaticReplies Parse(string userPrincipalName, JsonElement setting) => new() {
        UserPrincipalName = userPrincipalName,
        Status = ReadEnum<GraphAutomaticReplyStatus>(setting, "status"),
        ExternalAudience = ReadEnum<GraphAutomaticReplyAudience>(setting, "externalAudience"),
        Start = ReadTime(setting, "scheduledStartDateTime"),
        End = ReadTime(setting, "scheduledEndDateTime"),
        InternalMessage = ReadString(setting, "internalReplyMessage") ?? string.Empty,
        ExternalMessage = ReadString(setting, "externalReplyMessage") ?? string.Empty
    };

    private static T ReadEnum<T>(JsonElement setting, string name) where T : struct {
        string? value = ReadString(setting, name);
        return Enum.TryParse(value, ignoreCase: true, out T result) && Enum.IsDefined(typeof(T), result)
            ? result
            : throw new InvalidDataException($"Microsoft Graph returned automatic replies with an unknown {name} '{value}'.");
    }

    // Graph answers in UTC unless a request asks for another time zone.
    private static DateTimeOffset? ReadTime(JsonElement setting, string name) {
        if (!setting.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Object) return null;
        string? zone = ReadString(value, "timeZone");
        if (!DateTime.TryParse(ReadString(value, "dateTime"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime time)) return null;
        try {
            TimeZoneInfo source = zone == null || zone.Equals("UTC", StringComparison.OrdinalIgnoreCase) ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(zone);
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), source));
        } catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) {
            throw new InvalidDataException($"Microsoft Graph returned a schedule in the time zone '{zone}', which this computer can't convert.", exception);
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>Change to the automatic replies of a mailbox. Properties left null keep their current value.</summary>
public sealed class GraphAutomaticRepliesUpdate {
    /// <summary>When the mailbox answers by itself.</summary>
    public GraphAutomaticReplyStatus? Status { get; set; }

    /// <summary>Start of the schedule.</summary>
    public DateTimeOffset? Start { get; set; }

    /// <summary>End of the schedule. It must be later than <see cref="Start"/>.</summary>
    public DateTimeOffset? End { get; set; }

    /// <summary>Reply to senders in the organization, as text or HTML. An empty string removes it.</summary>
    public string? InternalMessage { get; set; }

    /// <summary>Reply to senders outside the organization, as text or HTML. An empty string removes it.</summary>
    public string? ExternalMessage { get; set; }

    /// <summary>Senders outside the organization who get <see cref="ExternalMessage"/>.</summary>
    public GraphAutomaticReplyAudience? ExternalAudience { get; set; }

    /// <summary>Returns the body of the request, which names only the properties to change.</summary>
    /// <exception cref="ArgumentException">Nothing is set, or the schedule ends before it starts.</exception>
    internal string ToJson() {
        if (Status == null && Start == null && End == null && InternalMessage == null && ExternalMessage == null && ExternalAudience == null) {
            throw new ArgumentException("Give at least one automatic reply setting to change.");
        }
        if (Start >= End) throw new ArgumentException("The automatic replies must end later than they start.");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) {
            writer.WriteStartObject();
            writer.WriteStartObject("automaticRepliesSetting");
            if (Status is { } status) writer.WriteString("status", ToName(status.ToString()));
            if (ExternalAudience is { } audience) writer.WriteString("externalAudience", ToName(audience.ToString()));
            WriteTime(writer, "scheduledStartDateTime", Start);
            WriteTime(writer, "scheduledEndDateTime", End);
            if (InternalMessage != null) writer.WriteString("internalReplyMessage", InternalMessage);
            if (ExternalMessage != null) writer.WriteString("externalReplyMessage", ExternalMessage);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string ToName(string value) => char.ToLowerInvariant(value[0]) + value.Substring(1);

    // UTC needs no time zone name that Exchange and this computer would both have to know.
    private static void WriteTime(Utf8JsonWriter writer, string name, DateTimeOffset? time) {
        if (time == null) return;
        writer.WriteStartObject(name);
        writer.WriteString("dateTime", time.Value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
        writer.WriteString("timeZone", "UTC");
        writer.WriteEndObject();
    }
}
