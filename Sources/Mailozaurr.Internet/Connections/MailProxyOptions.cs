using MailKit.Net.Proxy;
using System.Globalization;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;

namespace Mailozaurr;

/// <summary>Proxy protocols supported for SMTP, IMAP and POP3 connections.</summary>
public enum MailProxyType {
    /// <summary>SOCKS4. The server name is resolved locally.</summary>
    Socks4,
    /// <summary>SOCKS4a. The server name is resolved by the proxy.</summary>
    Socks4a,
    /// <summary>SOCKS5.</summary>
    Socks5,
    /// <summary>HTTP CONNECT.</summary>
    Http,
    /// <summary>HTTP CONNECT over a TLS connection to the proxy.</summary>
    Https
}

/// <summary>Describes a proxy used to reach a mail server.</summary>
public sealed class MailProxyOptions {
    private const string TypeKey = "ProxyType";
    private const string HostKey = "ProxyHost";
    private const string PortKey = "ProxyPort";
    private const string UserNameKey = "ProxyUserName";
    internal const string PasswordKey = "ProxyPassword";

    private static readonly byte[] IdentityKey = CreateIdentityKey();
    private static readonly ConditionalWeakTable<IProxyClient, string> ClientIdentities = new();
    private static readonly ConditionalWeakTable<RemoteCertificateValidationCallback, string> CallbackIdentities = new();
    private static long nextIdentity;

    private readonly string _userName;
    private readonly string _password;

    /// <summary>Initializes proxy settings.</summary>
    /// <param name="type">Proxy protocol.</param>
    /// <param name="host">Proxy host name or IP address.</param>
    /// <param name="port">Proxy port.</param>
    /// <param name="credential">Optional proxy credentials. SOCKS4 and SOCKS4a send only the user name.</param>
    public MailProxyOptions(MailProxyType type, string host, int port, NetworkCredential? credential = null) {
        if (!Enum.IsDefined(typeof(MailProxyType), type)) {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        if (string.IsNullOrWhiteSpace(host)) {
            throw new ArgumentException("A proxy host is required.", nameof(host));
        }

        if (port <= 0 || port > 65535) {
            throw new ArgumentOutOfRangeException(nameof(port), "Proxy port must be between 1 and 65535.");
        }

        Type = type;
        Host = host.Trim();
        Port = port;
        // PSCredential splits DOMAIN\user into two parts; proxies expect the name as it was typed.
        _userName = credential == null ? string.Empty : string.IsNullOrEmpty(credential.Domain)
            ? credential.UserName
            : $"{credential.Domain}\\{credential.UserName}";
        _password = credential?.Password ?? string.Empty;
    }

    /// <summary>Proxy protocol.</summary>
    public MailProxyType Type { get; }

    /// <summary>Proxy host.</summary>
    public string Host { get; }

    /// <summary>Proxy port.</summary>
    public int Port { get; }

    /// <summary>
    /// Optional validation callback for the TLS certificate of an <see cref="MailProxyType.Https"/> proxy.
    /// It is not stored with queued messages.
    /// </summary>
    public RemoteCertificateValidationCallback? ServerCertificateValidationCallback { get; init; }

    /// <summary>
    /// Parses a proxy address such as <c>socks5://proxy.example.com:1080</c>.
    /// Supported schemes are socks4, socks4a, socks5, http and https.
    /// </summary>
    /// <param name="address">Proxy address without user information.</param>
    /// <param name="credential">Optional proxy credentials.</param>
    public static MailProxyOptions Parse(string address, NetworkCredential? credential = null) {
        const string expected = "Use socks4://, socks4a://, socks5://, http:// or https:// followed by host and port.";
        if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            uri.DnsSafeHost.Length == 0) {
            throw new ArgumentException("The proxy address is not valid. " + expected, nameof(address));
        }

        if (uri.UserInfo.Length > 0) {
            throw new ArgumentException("Pass proxy credentials separately instead of placing them in the proxy address.", nameof(address));
        }

        if (uri.PathAndQuery.Length > 1 || uri.Fragment.Length > 0) {
            throw new ArgumentException("The proxy address must not contain a path or query.", nameof(address));
        }

        var type = uri.Scheme.ToLowerInvariant() switch {
            "socks4" => MailProxyType.Socks4,
            "socks4a" => MailProxyType.Socks4a,
            "socks5" => MailProxyType.Socks5,
            "http" => MailProxyType.Http,
            "https" => MailProxyType.Https,
            _ => throw new ArgumentException("The proxy scheme is not supported. " + expected, nameof(address))
        };
        var port = uri.Port > 0 ? uri.Port : 1080;
        return new MailProxyOptions(type, uri.DnsSafeHost, port, credential);
    }

    /// <summary>Creates a MailKit proxy client for these settings.</summary>
    public IProxyClient CreateClient() {
        var credential = _userName.Length == 0 && _password.Length == 0 ? null : new NetworkCredential(_userName, _password);
        ProxyClient client = Type switch {
            MailProxyType.Socks4 => credential == null ? new Socks4Client(Host, Port) : new Socks4Client(Host, Port, credential),
            MailProxyType.Socks4a => credential == null ? new Socks4aClient(Host, Port) : new Socks4aClient(Host, Port, credential),
            MailProxyType.Socks5 => credential == null ? new Socks5Client(Host, Port) : new Socks5Client(Host, Port, credential),
            MailProxyType.Http => credential == null ? new HttpProxyClient(Host, Port) : new HttpProxyClient(Host, Port, credential),
            _ => CreateHttpsClient(credential)
        };
        ClientIdentities.Add(client, CreateIdentity());
        return client;
    }

    private ProxyClient CreateHttpsClient(NetworkCredential? credential) {
#if NETFRAMEWORK
        // MailKit cannot cancel or time out the TLS handshake with the proxy on .NET Framework.
        return new CancellableHttpsProxyClient(Host, Port, credential, ServerCertificateValidationCallback);
#else
        var client = credential == null ? new HttpsProxyClient(Host, Port) : new HttpsProxyClient(Host, Port, credential);
        if (ServerCertificateValidationCallback != null) {
            client.ServerCertificateValidationCallback = ServerCertificateValidationCallback;
        }

        return client;
#endif
    }

    /// <summary>
    /// Returns a value that differs for connections that must not share a pool. Plain MailKit SOCKS and
    /// HTTP clients, such as ones set by a client factory, compare by endpoint and credentials. Other
    /// clients not created from <see cref="MailProxyOptions"/> are only equal to themselves.
    /// </summary>
    internal static string IdentityOf(IProxyClient? client) {
        if (client == null) {
            return string.Empty;
        }

        if (ClientIdentities.TryGetValue(client, out var known)) {
            return known;
        }


        // Exact types only: subclasses and HTTPS clients can carry settings that are not compared here.
        if (client is ProxyClient proxy && (proxy.GetType() == typeof(Socks4Client) || proxy.GetType() == typeof(Socks4aClient) ||
            proxy.GetType() == typeof(Socks5Client) || proxy.GetType() == typeof(HttpProxyClient))) {
            // Read on every lookup, because the caller keeps the credential object and can change it.
            // MailKit sends UserName alone, without Domain.
            var credential = proxy.ProxyCredentials;
            return $"external:{proxy.GetType().Name}|{proxy.ProxyHost.ToUpperInvariant()}|{proxy.ProxyPort}|{proxy.LocalEndPoint}|" +
                HashCredential(credential?.UserName ?? string.Empty, credential?.Password ?? string.Empty);
        }

        return ClientIdentities.GetValue(client,
            _ => "external:" + Interlocked.Increment(ref nextIdentity).ToString(CultureInfo.InvariantCulture));
    }

    private static string HashCredential(string userName, string password) {
        var bytes = Encoding.UTF8.GetBytes($"{userName.Length}:{userName}{password.Length}:{password}");
        try {
            using var hash = new HMACSHA256(IdentityKey);
            return Convert.ToBase64String(hash.ComputeHash(bytes));
        } finally {
            Array.Clear(bytes, 0, bytes.Length);
        }
    }

    /// <summary>Process-local identity of these settings. The password is only present as a keyed hash.</summary>
    internal string CreateIdentity() {
        var callback = ServerCertificateValidationCallback == null ? string.Empty :
            CallbackIdentities.GetValue(ServerCertificateValidationCallback,
                _ => Interlocked.Increment(ref nextIdentity).ToString(CultureInfo.InvariantCulture));
        return $"{Type}|{Host.ToUpperInvariant()}|{Port}|{HashCredential(_userName, _password)}|{callback}";
    }

    /// <summary>Stores the proxy with a queued message. Set the server, port and user name of the record first, because the password only works with them.</summary>
    internal void WriteTo(PendingMessageRecord record, ICredentialProtector protector) {
        var providerData = record.ProviderData;
        providerData[TypeKey] = Type.ToString();
        providerData[HostKey] = Host;
        providerData[PortKey] = Port.ToString(CultureInfo.InvariantCulture);
        if (_userName.Length > 0) {
            providerData[UserNameKey] = _userName;
        }

        if (_password.Length > 0) {
            providerData[PasswordKey] = PendingSmtpSecret.Protect(record, PendingSmtpSecret.Proxy, _password, protector);
        }
    }

    /// <summary>
    /// Restores the proxy of a queued message. Incomplete proxy data is an error so that a queued
    /// message is never sent around the proxy it was queued with.
    /// </summary>
    internal static MailProxyOptions? ReadFrom(PendingMessageRecord record, ICredentialProtector protector) {
        var providerData = record.ProviderData;
        if (!providerData.TryGetValue(TypeKey, out var typeText)) {
            return null;
        }

        if (!Enum.TryParse(typeText, ignoreCase: true, out MailProxyType type) ||
            !providerData.TryGetValue(HostKey, out var host) ||
            !providerData.TryGetValue(PortKey, out var portText) ||
            !int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)) {
            throw new InvalidOperationException("The proxy settings of the queued message are incomplete.");
        }

        providerData.TryGetValue(UserNameKey, out var userName);
        providerData.TryGetValue(PasswordKey, out var password);
        var credential = string.IsNullOrEmpty(userName) && string.IsNullOrEmpty(password) ? null :
            new NetworkCredential(userName ?? string.Empty, PendingSmtpSecret.Unprotect(record, PendingSmtpSecret.Proxy, password, protector));
        return new MailProxyOptions(type, host, port, credential);
    }

    /// <summary>Returns the proxy type and endpoint without credentials.</summary>
    public override string ToString() =>
        $"{Type.ToString().ToLowerInvariant()}://{(Host.IndexOf(':') >= 0 ? $"[{Host}]" : Host)}:{Port}";

    private static byte[] CreateIdentityKey() {
        var key = new byte[32];
        using var random = RandomNumberGenerator.Create();
        random.GetBytes(key);
        return key;
    }
}
