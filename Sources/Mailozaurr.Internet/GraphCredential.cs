namespace Mailozaurr;

/// <summary>
/// Represents credentials required for Microsoft Graph authentication.
/// </summary>
/// <remarks>
/// This POCO is typically deserialized from a secure source
/// and passed to the <c>Graph</c> helper class.
/// </remarks>
public class GraphCredential {
    /// <summary>Gets or sets the Microsoft 365 cloud of the tenant. It decides where to sign in and which hosts get the token.</summary>
    public MicrosoftCloud Cloud { get; set; }

    /// <summary>Directory part that marks a <c>clientid@directoryid</c> user name as a managed identity.</summary>
    internal const string ManagedIdentityDirectory = "managed-identity";

    /// <summary>Client part used for the identity Azure assigned to the machine or app itself.</summary>
    internal const string SystemAssignedClient = "system-assigned";

    /// <summary>
    /// Gets or sets whether to sign in with the managed identity of the Azure resource this code runs on, without a
    /// secret, certificate or tenant ID. Leave <see cref="ClientId"/> empty for the system-assigned identity, or set
    /// it to the client ID of a user-assigned identity.
    /// </summary>
    public bool UseManagedIdentity { get; set; }

    /// <summary>Gets or sets a caller-owned certificate with its private key. The key need not be exportable.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Security.Cryptography.X509Certificates.X509Certificate2? Certificate { get; set; }

    /// <summary>Gets or sets a certificate thumbprint to resolve from the specified Windows certificate store.</summary>
    public string? CertificateThumbprint { get; set; }

    /// <summary>Gets or sets the certificate store location. Defaults to the current user.</summary>
    public System.Security.Cryptography.X509Certificates.StoreLocation CertificateStoreLocation { get; set; } = System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser;

    /// <summary>Gets or sets the certificate store name. Defaults to the personal store.</summary>
    public System.Security.Cryptography.X509Certificates.StoreName CertificateStoreName { get; set; } = System.Security.Cryptography.X509Certificates.StoreName.My;

    /// <summary>
    /// Gets or sets the application (client) identifier.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the directory (tenant) identifier.
    /// </summary>
    public string DirectoryId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the client secret if using secret-based auth.
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Gets or sets an access token for delegated Microsoft Graph operations.
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>
    /// Gets or sets the path to a certificate used for authentication.
    /// </summary>
    public string? CertificatePath { get; set; }

    /// <summary>
    /// Gets or sets the certificate password.
    /// </summary>
    public string? CertificatePassword { get; set; }

    /// <summary>
    /// Gets or sets certificate bytes when provided programmatically.
    /// </summary>
    public byte[]? CertificateBytes { get; set; }

    /// <summary>
    /// Gets or sets the PEM certificate path, if applicable.
    /// </summary>
    public string? CertificatePemPath { get; set; }

    /// <summary>Adds the cloud to a <c>clientid@directoryid</c> user name, as in <c>clientid@directoryid|USGov</c>. The worldwide cloud adds nothing.</summary>
    internal static string AddCloud(string userName, MicrosoftCloud cloud) =>
        cloud == MicrosoftCloud.Global ? userName : $"{userName}|{cloud}";

    /// <summary>Takes the cloud off a user name, or returns null when it has none.</summary>
    /// <exception cref="ArgumentException">The user name ends with an unknown cloud.</exception>
    internal static MicrosoftCloud? TakeCloud(ref string userName) {
        int separator = userName.LastIndexOf('|');
        if (separator < 0) return null;
        MicrosoftCloud cloud = MicrosoftCloudEndpoints.ParseCloud(userName.Substring(separator + 1));
        userName = userName.Substring(0, separator);
        return cloud;
    }

    /// <summary>User name that carries a managed identity through a user name and password pair.</summary>
    internal static string GetManagedIdentityUserName(string? clientId) =>
        $"{(string.IsNullOrWhiteSpace(clientId) ? SystemAssignedClient : clientId!.Trim())}@{ManagedIdentityDirectory}";

    /// <summary>Builds a credential from the parts of a <c>clientid@directoryid</c> user name and its password.</summary>
    internal static GraphCredential FromUserNameParts(string clientId, string directoryId, string? secret) {
        if (!string.Equals(directoryId, ManagedIdentityDirectory, StringComparison.OrdinalIgnoreCase)) {
            return new GraphCredential { ClientId = clientId, DirectoryId = directoryId, ClientSecret = secret };
        }
        return new GraphCredential {
            UseManagedIdentity = true,
            ClientId = string.Equals(clientId, SystemAssignedClient, StringComparison.OrdinalIgnoreCase) ? string.Empty : clientId
        };
    }
}
