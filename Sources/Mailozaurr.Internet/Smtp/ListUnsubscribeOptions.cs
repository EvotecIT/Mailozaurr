namespace Mailozaurr;

/// <summary>
/// Builds the <c>List-Unsubscribe</c> (RFC 2369) and <c>List-Unsubscribe-Post</c> (RFC 8058) headers.
/// </summary>
public sealed class ListUnsubscribeOptions {
    /// <summary>Name of the unsubscribe header.</summary>
    public const string HeaderName = "List-Unsubscribe";

    /// <summary>Name of the one-click unsubscribe header.</summary>
    public const string PostHeaderName = "List-Unsubscribe-Post";

    private const string OneClickValue = "List-Unsubscribe=One-Click";

    /// <summary>Initializes unsubscribe targets.</summary>
    /// <param name="mailto">Address or <c>mailto:</c> URI that accepts unsubscribe requests.</param>
    /// <param name="url">HTTPS URL that unsubscribes the recipient.</param>
    /// <param name="oneClick">Whether <paramref name="url"/> accepts an RFC 8058 one-click POST.</param>
    public ListUnsubscribeOptions(string? mailto = null, string? url = null, bool oneClick = false) {
        Mailto = string.IsNullOrWhiteSpace(mailto) ? null : NormalizeMailto(mailto!.Trim());
        Url = string.IsNullOrWhiteSpace(url) ? null : NormalizeUrl(url!.Trim());
        OneClick = oneClick;
        if (Mailto == null && Url == null) {
            throw new ArgumentException("List-Unsubscribe requires a mailto address or an https URL.");
        }

        if (oneClick && Url == null) {
            throw new ArgumentException("One-click unsubscribe requires an https URL.");
        }
    }

    /// <summary>Normalized <c>mailto:</c> URI.</summary>
    public string? Mailto { get; }

    /// <summary>Normalized HTTPS URL.</summary>
    public string? Url { get; }

    /// <summary>Whether the <c>List-Unsubscribe-Post</c> header is added.</summary>
    public bool OneClick { get; }

    /// <summary>Creates options from a list holding at most one mailto target and one https target.</summary>
    /// <param name="targets">Addresses, <c>mailto:</c> URIs or https URLs.</param>
    /// <param name="oneClick">Whether the URL accepts an RFC 8058 one-click POST.</param>
    public static ListUnsubscribeOptions FromTargets(IEnumerable<string> targets, bool oneClick = false) {
        if (targets == null) {
            throw new ArgumentNullException(nameof(targets));
        }

        string? mailto = null;
        string? url = null;
        foreach (var entry in targets) {
            var target = entry?.Trim();
            if (string.IsNullOrEmpty(target)) {
                continue;
            }

            var isUrl = target!.StartsWith("http:", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
            if ((isUrl ? url : mailto) != null) {
                throw new ArgumentException("Supply at most one mailto target and one https target.", nameof(targets));
            }

            if (isUrl) {
                url = target;
            } else {
                mailto = target;
            }
        }

        return new ListUnsubscribeOptions(mailto, url, oneClick);
    }

    /// <summary>Sets the unsubscribe headers on a message, replacing existing ones.</summary>
    /// <param name="message">Message to update.</param>
    public void ApplyTo(MimeMessage message) {
        if (message == null) {
            throw new ArgumentNullException(nameof(message));
        }

        message.Headers.RemoveAll(HeaderName);
        message.Headers.RemoveAll(PostHeaderName);
        message.Headers.Add(HeaderName, BuildValue());
        if (OneClick) {
            message.Headers.Add(PostHeaderName, OneClickValue);
        }
    }

    /// <summary>
    /// Sets the unsubscribe headers in a custom header collection, such as the one accepted by
    /// the SendGrid, Mailgun and Amazon SES clients, replacing existing ones.
    /// </summary>
    /// <param name="headers">Header collection to update.</param>
    public void AddTo(IDictionary<string, string> headers) {
        if (headers == null) {
            throw new ArgumentNullException(nameof(headers));
        }

        foreach (var name in headers.Keys.Where(IsUnsubscribeHeader).ToArray()) {
            headers.Remove(name);
        }

        headers[HeaderName] = BuildValue();
        if (OneClick) {
            headers[PostHeaderName] = OneClickValue;
        }
    }

    private static bool IsUnsubscribeHeader(string name) =>
        name.Equals(HeaderName, StringComparison.OrdinalIgnoreCase) ||
        name.Equals(PostHeaderName, StringComparison.OrdinalIgnoreCase);

    private string BuildValue() => string.Join(", ",
        new[] { Mailto, Url }.Where(target => target != null).Select(target => "<" + target + ">"));

    private static string NormalizeMailto(string value) {
        const string scheme = "mailto:";
        var target = value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? value.Substring(scheme.Length) : value;
        var query = target.IndexOf('?');
        var address = query < 0 ? target : target.Substring(0, query);
        if (!IsSafe(target) || address.IndexOf('@') <= 0 || address.IndexOf(':') >= 0 ||
            !MailboxAddress.TryParse(address, out var mailbox) || !string.Equals(mailbox.Address, address, StringComparison.Ordinal)) {
            throw new ArgumentException("The unsubscribe mailto target must be a single ASCII address, optionally followed by an encoded query.");
        }

        return scheme + target;
    }

    private static string NormalizeUrl(string value) {
        if (!IsSafe(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host.Length == 0) {
            throw new ArgumentException("The unsubscribe URL must be an absolute https URL with no spaces or unencoded characters.");
        }

        return value;
    }

    // Anything outside printable ASCII, or that would end the angle-bracketed list entry, is rejected.
    private static bool IsSafe(string value) => value.All(c => c > ' ' && c < 127 && c != '<' && c != '>' && c != ',');
}
