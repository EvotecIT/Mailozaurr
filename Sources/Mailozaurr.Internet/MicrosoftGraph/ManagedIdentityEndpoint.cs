namespace Mailozaurr;

internal enum ManagedIdentityEndpointKind {
    /// <summary>Azure virtual machines and other hosts with the instance metadata service.</summary>
    VirtualMachine,
    /// <summary>App Service, Functions, Container Apps and Azure Automation.</summary>
    AppService,
    /// <summary>Azure Arc-enabled servers.</summary>
    AzureArc
}

/// <summary>The identity endpoint Microsoft documents for the environment this process runs in.</summary>
internal sealed class ManagedIdentityEndpoint {
    private const string TokenPath = "/metadata/identity/oauth2/token";
    private static readonly Uri InstanceMetadata = new("http://169.254.169.254" + TokenPath);
    private static readonly Uri LocalArcAgent = new("http://127.0.0.1:40342" + TokenPath);

    private readonly Uri[] _accepted;

    private ManagedIdentityEndpoint(ManagedIdentityEndpointKind kind, TimeSpan timeout, params Uri[] accepted) {
        Kind = kind;
        Timeout = timeout;
        _accepted = accepted;
    }

    internal ManagedIdentityEndpointKind Kind { get; }

    internal TimeSpan Timeout { get; }

    internal bool Accepts(Uri? uri) => uri != null && string.IsNullOrEmpty(uri.UserInfo) && _accepted.Any(accepted =>
        Uri.Compare(uri, accepted, UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0);

    /// <summary>Reads the documented environment variables and refuses environments with another protocol.</summary>
    internal static ManagedIdentityEndpoint Detect() {
        string? endpoint = Read("IDENTITY_ENDPOINT");
        bool hasHeader = Read("IDENTITY_HEADER") != null;
        if (endpoint != null && hasHeader) {
            if (Read("IDENTITY_SERVER_THUMBPRINT") != null) throw NotSupported("Service Fabric");
            return new ManagedIdentityEndpoint(ManagedIdentityEndpointKind.AppService, TimeSpan.FromSeconds(30), ParseEndpoint(endpoint));
        }
        if (Read("MSI_ENDPOINT") != null) throw NotSupported("Azure Cloud Shell and Azure Machine Learning");
        if (endpoint != null && Read("IMDS_ENDPOINT") != null) {
            Uri arc = ParseEndpoint(endpoint);
            if (!arc.IsLoopback) {
                throw new ManagedIdentityException("IDENTITY_ENDPOINT points to another machine. The Azure Arc agent listens only on this server.");
            }
            return new ManagedIdentityEndpoint(ManagedIdentityEndpointKind.AzureArc, TimeSpan.FromSeconds(30), arc);
        }
        if (endpoint != null) {
            throw new ManagedIdentityException("IDENTITY_ENDPOINT is set without IDENTITY_HEADER or IMDS_ENDPOINT, so this environment has no managed identity Mailozaurr can use.");
        }
        // A service that started before the Arc agent was installed has no variables yet; its endpoint is fixed.
        return new ManagedIdentityEndpoint(ManagedIdentityEndpointKind.VirtualMachine, TimeSpan.FromSeconds(10), InstanceMetadata, LocalArcAgent);
    }

    private static string? Read(string name) {
        string? value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static Uri ParseEndpoint(string value) {
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
            string.IsNullOrEmpty(uri.UserInfo)) return uri;
        throw new ManagedIdentityException("IDENTITY_ENDPOINT is not a valid web address.");
    }

    private static ManagedIdentityException NotSupported(string environment) =>
        new($"The managed identity of {environment} is not supported. Sign in with a client ID, tenant ID and a client secret or certificate.");
}
