namespace Mailozaurr;

/// <summary>Hosts, scopes and mail servers of one Microsoft 365 cloud. Every other class takes them from here.</summary>
/// <remarks>
/// Microsoft lists the Graph and sign-in hosts under "Microsoft Graph national cloud deployments" and "Microsoft Entra
/// authentication and national clouds", and the mail servers in the endpoint lists of each cloud. For IMAP, POP and SMTP
/// it documents OAuth scopes only for the worldwide cloud. The scopes of the other clouds are built from their
/// Exchange Online host.
/// </remarks>
public sealed class MicrosoftCloudEndpoints {
    private static readonly MicrosoftCloudEndpoints Global = new(MicrosoftCloud.Global,
        graph: "graph.microsoft.com", login: "login.microsoftonline.com",
        exchange: "https://outlook.office365.com", exchangeScopes: "https://outlook.office.com",
        imapAndPop: "outlook.office365.com", smtp: "smtp.office365.com",
        uploadHosts: new[] { "office.com", "office365.com", "outlook.com", "microsoft.com", "cloud.microsoft" });

    private static readonly MicrosoftCloudEndpoints USGov = new(MicrosoftCloud.USGov,
        graph: "graph.microsoft.us", login: "login.microsoftonline.us",
        exchange: "https://outlook.office365.us", exchangeScopes: "https://outlook.office365.us",
        imapAndPop: "outlook.office365.us", smtp: "outlook.office365.us",
        uploadHosts: new[] { "outlook.office365.us" });

    private static readonly MicrosoftCloudEndpoints USGovDoD = new(MicrosoftCloud.USGovDoD,
        graph: "dod-graph.microsoft.us", login: "login.microsoftonline.us",
        exchange: "https://outlook-dod.office365.us", exchangeScopes: "https://outlook-dod.office365.us",
        imapAndPop: "outlook-dod.office365.us", smtp: "outlook-dod.office365.us",
        uploadHosts: new[] { "outlook-dod.office365.us", "webmail.apps.mil" });

    private static readonly MicrosoftCloudEndpoints China = new(MicrosoftCloud.China,
        graph: "microsoftgraph.chinacloudapi.cn", login: "login.partner.microsoftonline.cn",
        exchange: "https://partner.outlook.cn", exchangeScopes: "https://partner.outlook.cn",
        imapAndPop: "partner.outlook.cn", smtp: "smtp.partner.outlook.cn",
        uploadHosts: new[] { "partner.outlook.cn" });

    private static readonly MicrosoftCloudEndpoints[] All = { Global, USGov, USGovDoD, China };

    private readonly string _graphHost;
    private readonly string _exchangeScopes;
    private readonly string[] _uploadHosts;

    private MicrosoftCloudEndpoints(MicrosoftCloud cloud, string graph, string login, string exchange, string exchangeScopes,
        string imapAndPop, string smtp, string[] uploadHosts) {
        Cloud = cloud;
        _graphHost = graph;
        _exchangeScopes = exchangeScopes;
        _uploadHosts = uploadHosts;
        LoginAddress = new Uri($"https://{login}/");
        ExchangeResource = exchange;
        ImapServer = PopServer = imapAndPop;
        SmtpServer = smtp;
    }

    /// <summary>Returns the endpoints of a cloud.</summary>
    /// <param name="cloud">Cloud of the tenant.</param>
    public static MicrosoftCloudEndpoints For(MicrosoftCloud cloud) => cloud switch {
        MicrosoftCloud.Global => Global,
        MicrosoftCloud.USGov => USGov,
        MicrosoftCloud.USGovDoD => USGovDoD,
        MicrosoftCloud.China => China,
        _ => throw new ArgumentOutOfRangeException(nameof(cloud), cloud, KnownClouds)
    };

    /// <summary>Returns the cloud with this name, such as <c>USGov</c>. Upper and lower case are the same.</summary>
    /// <param name="name">Name of the cloud.</param>
    /// <exception cref="ArgumentException">No cloud has this name.</exception>
    public static MicrosoftCloud ParseCloud(string name) => TryParseCloud(name, out MicrosoftCloud cloud)
        ? cloud
        : throw new ArgumentException($"'{name}' is not a Microsoft 365 cloud. {KnownClouds}", nameof(name));

    internal const string KnownClouds = "Use Global, USGov, USGovDoD or China.";

    // Enum.TryParse would also accept numbers and lists.
    internal static bool TryParseCloud(string? name, out MicrosoftCloud cloud) {
        foreach (MicrosoftCloud known in All.Select(endpoints => endpoints.Cloud)) {
            cloud = known;
            if (known.ToString().Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        }
        cloud = MicrosoftCloud.Global;
        return false;
    }

    /// <summary>Returns the cloud whose Microsoft Graph has this address, or null for another server.</summary>
    internal static MicrosoftCloudEndpoints? FindByGraph(Uri address) =>
        All.FirstOrDefault(endpoints => endpoints.IsGraph(address));

    /// <summary>The cloud these endpoints belong to.</summary>
    public MicrosoftCloud Cloud { get; }

    /// <summary>Microsoft Graph as a token resource, for example <c>https://graph.microsoft.com</c>.</summary>
    public string GraphResource => $"https://{_graphHost}";

    /// <summary>Scope that asks for every Microsoft Graph permission the app registration has.</summary>
    public string GraphDefaultScope => $"{GraphResource}/.default";

    /// <summary>Microsoft Entra address that issues the tokens.</summary>
    public Uri LoginAddress { get; }

    /// <summary>Redirect address of apps that sign in a user without a web server of their own.</summary>
    public string NativeClientRedirectUri => $"{LoginAddress}common/oauth2/nativeclient";

    /// <summary>Exchange Online as a token resource, for IMAP, POP and SMTP.</summary>
    public string ExchangeResource { get; }

    /// <summary>Scopes for a user who reads mail with IMAP or POP and sends with SMTP.</summary>
    public IReadOnlyList<string> MailScopes => new[] {
        "email",
        "offline_access",
        $"{_exchangeScopes}/IMAP.AccessAsUser.All",
        $"{_exchangeScopes}/POP.AccessAsUser.All",
        $"{_exchangeScopes}/SMTP.Send"
    };

    /// <summary>IMAP server, on port 993 with TLS.</summary>
    public string ImapServer { get; }

    /// <summary>POP3 server, on port 995 with TLS.</summary>
    public string PopServer { get; }

    /// <summary>SMTP server for signed-in senders, on port 587 with STARTTLS.</summary>
    public string SmtpServer { get; }

    /// <summary>Returns the root address of Microsoft Graph, such as <c>https://graph.microsoft.com/v1.0</c>.</summary>
    /// <param name="endpoint">API version.</param>
    public string GetGraphAddress(GraphEndpoint endpoint = GraphEndpoint.V1) => endpoint switch {
        GraphEndpoint.V1 => $"{GraphResource}/v1.0",
        GraphEndpoint.Beta => $"{GraphResource}/beta",
        _ => throw new ArgumentOutOfRangeException(nameof(endpoint))
    };

    /// <summary>Root address for clients, which needs the slash at its end.</summary>
    internal Uri GraphBaseAddress => new(GetGraphAddress() + "/");

    /// <summary>Whether an address is Microsoft Graph in this cloud.</summary>
    internal bool IsGraph(Uri address) => IsHttps(address) && address.Host.Equals(_graphHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>Refuses an address outside Microsoft Graph in this cloud, before a token is sent to it.</summary>
    /// <exception cref="InvalidOperationException">The address belongs to another host.</exception>
    internal string RequireGraph(string address) {
        if (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && IsGraph(uri)) return address;
        throw new InvalidOperationException($"The request was not sent, because {Describe(uri)} is not Microsoft Graph in the {Cloud} cloud ({_graphHost}).");
    }

    /// <summary>Whether attachments may be uploaded to an address, which holds a token of its own.</summary>
    internal bool IsUpload(Uri address) => IsGraph(address) ||
        IsHttps(address) && _uploadHosts.Any(host => IsHostOrSubdomain(address.Host, host));

    /// <summary>Refuses an upload address outside this cloud.</summary>
    /// <exception cref="InvalidOperationException">The address belongs to another host.</exception>
    internal string RequireUpload(string address) {
        if (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && IsUpload(uri)) return address;
        throw new InvalidOperationException($"The attachment was not uploaded, because {Describe(uri)} is not part of the {Cloud} cloud.");
    }

    /// <summary>
    /// Refuses an upload address outside the cloud of the Graph answer it came in, for a sign-in whose cloud is not known here.
    /// Without a known <c>@odata.context</c> in the answer, any Microsoft 365 cloud is accepted.
    /// </summary>
    /// <exception cref="InvalidOperationException">The address belongs to another host.</exception>
    internal static string RequireUploadFrom(string? context, string address) {
        if (Uri.TryCreate(context, UriKind.Absolute, out Uri? graph) && FindByGraph(graph) is { } endpoints) return endpoints.RequireUpload(address);
        if (Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && All.Any(endpoints => endpoints.IsUpload(uri))) return address;
        throw new InvalidOperationException($"The attachment was not uploaded, because {Describe(uri)} is not part of Microsoft 365.");
    }

    /// <summary>Refuses a mail server of another cloud, before a token is sent to it.</summary>
    /// <param name="server">Host name of the IMAP, POP or SMTP server.</param>
    /// <remarks>The worldwide cloud also accepts servers Microsoft doesn't run, such as a relay.</remarks>
    /// <exception cref="InvalidOperationException">The server belongs to another cloud.</exception>
    internal void RequireMailServer(string server) {
        MicrosoftCloud? owner = GetMailCloud(server);
        if (owner == Cloud || owner == null && Cloud == MicrosoftCloud.Global) return;
        throw new InvalidOperationException($"The mail server '{server}' is not part of the {Cloud} cloud, so the token was not sent to it. Use {ImapServer}" +
            (SmtpServer == ImapServer ? "." : $", or {SmtpServer} for SMTP."));
    }

    private static MicrosoftCloud? GetMailCloud(string server) {
        string host = server.Trim().TrimEnd('.');
        if (IsHostOrSubdomain(host, "partner.outlook.cn")) return MicrosoftCloud.China;
        if (IsHostOrSubdomain(host, "apps.mil")) return MicrosoftCloud.USGovDoD;
        if (IsHostOrSubdomain(host, "office365.us")) {
            return host.Split('.')[0].EndsWith("-dod", StringComparison.OrdinalIgnoreCase) ? MicrosoftCloud.USGovDoD : MicrosoftCloud.USGov;
        }
        return new[] { "office365.com", "office.com", "outlook.com" }.Any(name => IsHostOrSubdomain(host, name)) ? MicrosoftCloud.Global : null;
    }

    private static bool IsHttps(Uri address) => address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort && address.UserInfo.Length == 0;

    private static bool IsHostOrSubdomain(string host, string name) =>
        host.Equals(name, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + name, StringComparison.OrdinalIgnoreCase);

    // An upload address has its token in the query, so only the host is shown.
    private static string Describe(Uri? address) => address == null ? "the address" : $"'{address.Scheme}://{address.Authority}'";
}
