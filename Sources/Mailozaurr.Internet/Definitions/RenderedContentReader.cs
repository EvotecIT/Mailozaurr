using MimeKit;
using System.Collections.Specialized;

namespace Mailozaurr.Definitions;

/// <summary>Maps an object with subject, body, attachment and header properties. Content that can't be mapped is refused.</summary>
internal static class RenderedContentReader {
    /// <summary>Reads one property. Returns false when the object does not have it.</summary>
    internal delegate bool PropertyReader(object source, string name, out object? value);

    private const string BodyHint = "Provide the body as Html, HtmlBody, PlainText, TextBody or Text.";
    private static readonly string[] HtmlNames = { "Html", "HtmlBody" };
    private static readonly string[] TextNames = { "PlainText", "TextBody", "Text" };
    private static readonly string[] OtherNames = { "Subject", "InlineResources", "Attachments", "Headers" };
    private static readonly string[] DataNames = { "Data", "Bytes" };

    // Common names for content that is not mapped. An object that fills one must not be sent without it.
    private static readonly string[] UnmappedNames = {
        "Body", "BodyHtml", "BodyText", "BodyRtf", "Rtf", "RtfBody", "HtmlContent", "TextContent", "Content"
    };
    private static readonly string[] UnmappedResources = { "AlternateViews", "LinkedResources" };

    /// <summary>Reads the content of <paramref name="source"/>.</summary>
    /// <param name="source">Object to read.</param>
    /// <param name="read">Property access for this kind of object.</param>
    /// <param name="replacesBody">Whether the caller replaces the body, so the one of the object isn't needed.</param>
    /// <param name="addsAttachments">Whether the caller adds attachments, so the message needs no body.</param>
    /// <param name="typeName">Name of the source type for messages, when <paramref name="source"/> is wrapped.</param>
    internal static EmailMessageContent Read(object source, PropertyReader read, bool replacesBody = false, bool addsAttachments = false, string? typeName = null) {
        typeName ??= source.GetType().FullName;
        bool hasBodyProperty = HtmlNames.Concat(TextNames).Any(name => read(source, name, out _));
        if (!hasBodyProperty && !OtherNames.Any(name => read(source, name, out _))) {
            throw new ArgumentException($"Type '{typeName}' does not expose a supported email content shape.", nameof(source));
        }

        var result = new EmailMessageContent {
            Subject = ReadString(source, read, "Subject"),
            HtmlBody = ReadString(source, read, HtmlNames),
            TextBody = ReadString(source, read, TextNames)
        };
        foreach (string name in replacesBody ? UnmappedResources : UnmappedNames.Concat(UnmappedResources)) {
            if (!read(source, name, out object? value) || !HasContent(value)) continue;
            // A second name for a body that is mapped already loses nothing.
            if (value is string text && (text == result.HtmlBody || text == result.TextBody)) continue;
            throw new MessageContentException($"Type '{typeName}' has content in '{name}', which would not be sent. {BodyHint}");
        }

        if (read(source, "InlineResources", out object? inlineResources)) {
            AddResources(inlineResources, result.InlineAttachments, read, inline: true);
        }
        if (read(source, "Attachments", out object? attachments)) {
            AddResources(attachments, result.Attachments, read, inline: false);
        }
        if (read(source, "Headers", out object? headers)) AddHeaders(headers, result.Headers, read);

        if (!hasBodyProperty && !replacesBody && !addsAttachments && result.Attachments.Count == 0 && result.InlineAttachments.Count == 0) {
            throw new MessageContentException($"Type '{typeName}' has no body that can be sent. {BodyHint}");
        }
        return result;
    }

    private static bool HasContent(object? value) => value switch {
        null => false,
        string text => !string.IsNullOrWhiteSpace(text),
        IEnumerable items => items.Cast<object?>().Any(item => item != null),
        _ => true
    };

    private static string ReadString(object source, PropertyReader read, params string[] names) {
        foreach (string name in names) {
            if (!read(source, name, out object? value)) continue;
            // Scripts often keep a body as an array of lines.
            string? text = value is IEnumerable lines and not string
                ? string.Join("\r\n", lines.Cast<object?>())
                : value?.ToString();
            if (!string.IsNullOrEmpty(text)) return text!;
        }
        return string.Empty;
    }

    private static void AddResources(object? resources, IList<AttachmentDescriptor> destination, PropertyReader read, bool inline) {
        // Not HasContent: it would use up a sequence that can be read only once.
        if (resources is null || resources is string text && string.IsNullOrWhiteSpace(text)) return;
        bool single = resources is AttachmentDescriptor or string or not IEnumerable || DataNames.Any(name => read(resources!, name, out _));
        foreach (object? resource in single ? new[] { resources } : ((IEnumerable)resources!).Cast<object?>()) {
            if (resource != null) destination.Add(CreateResource(resource, read, inline));
        }
    }

    private static AttachmentDescriptor CreateResource(object resource, PropertyReader read, bool inline) {
        if (resource is AttachmentDescriptor descriptor) return descriptor;

        string contentId = ReadString(resource, read, "ContentId");
        string fileName = ReadString(resource, read, "FileName", "Name");
        byte[]? data = null;
        foreach (string name in DataNames) {
            if (data == null && read(resource, name, out object? value)) data = ToBytes(value);
        }
        if (data == null) {
            string label = fileName.Length > 0 ? fileName : contentId.Length > 0 ? contentId : resource.GetType().Name;
            throw new MessageContentException(
                $"The {(inline ? "inline resource" : "attachment")} '{label}' has no readable content, so it would not be sent. " +
                "Provide its bytes as Data or Bytes, or attach the file separately.");
        }

        if (string.IsNullOrWhiteSpace(fileName)) {
            fileName = inline && !string.IsNullOrWhiteSpace(contentId) ? contentId : "attachment";
        }
        string mimeType = ReadString(resource, read, "MimeType", "ContentType");
        return new ByteArrayAttachmentDescriptor(data, fileName) {
            ContentType = string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType,
            ContentId = string.IsNullOrWhiteSpace(contentId) ? null : contentId,
            ContentDisposition = new ContentDisposition(inline ? ContentDisposition.Inline : ContentDisposition.Attachment)
        };
    }

    // PowerShell returns the bytes of a file as an array of objects.
    private static byte[]? ToBytes(object? value) => value switch {
        byte[] bytes => bytes,
        object[] items when items.All(item => item is byte) => items.Cast<byte>().ToArray(),
        _ => null
    };

    private static void AddHeaders(object? headers, IDictionary<string, string> destination, PropertyReader read) {
        if (headers is null || headers is string text && string.IsNullOrWhiteSpace(text)) return;
        switch (headers) {
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary) AddHeader(entry.Key, entry.Value, destination);
                return;
            case NameValueCollection collection:
                foreach (string? name in collection.AllKeys) AddHeader(name, collection[name], destination);
                return;
        }

        bool single = headers is string or not IEnumerable;
        foreach (object? item in single ? new[] { headers } : ((IEnumerable)headers!).Cast<object?>()) {
            if (item == null) continue;
            if (item is DictionaryEntry entry) {
                AddHeader(entry.Key, entry.Value, destination);
            } else if ((read(item, "Key", out object? name) || read(item, "Name", out name)) && read(item, "Value", out object? value)) {
                AddHeader(name, value, destination);
            } else {
                throw new MessageContentException(
                    $"The headers of type '{item.GetType().FullName}' can't be read, so they would not be sent. Provide a dictionary, or items with Key and Value.");
            }
        }
    }

    private static void AddHeader(object? key, object? value, IDictionary<string, string> destination) {
        string? name = key?.ToString();
        if (!string.IsNullOrWhiteSpace(name) && value != null) destination[name!] = value.ToString() ?? string.Empty;
    }
}
