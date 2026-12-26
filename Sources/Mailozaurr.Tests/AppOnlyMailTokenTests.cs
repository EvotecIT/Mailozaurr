using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Security;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Mailozaurr.Tests;

// The transport hook and the token cache belong to the process.
[Collection("GraphCollection")]
public sealed class AppOnlyMailTokenTests : IDisposable {
    private const string Secret = "synthetic-secret-never-shown";

    public void Dispose() => OAuthHelpers.AppOnlyMailTokenTransport = null;

    [Fact]
    public async Task ClientSecret_RequestsTheExchangeOnlineScopeAndReusesTheToken() {
        var transport = Use(new GraphAuthenticationClientTests.TokenTransport());
        GraphCredential credential = App();

        OAuthCredential first = await OAuthHelpers.AcquireO365AppOnlyTokenAsync(" alerts@contoso.com ", credential);
        OAuthCredential second = await OAuthHelpers.AcquireO365AppOnlyTokenAsync("invoices@contoso.com", credential);

        Assert.Equal("alerts@contoso.com", first.UserName);
        Assert.Equal("token-1", first.AccessToken);
        Assert.Equal("token-1", second.AccessToken);
        Assert.Equal("invoices@contoso.com", second.UserName);
        Dictionary<string, string> form = Assert.Single(transport.Forms);
        Assert.Equal("client_credentials", form["grant_type"]);
        Assert.Contains("https://outlook.office365.com/.default", form["scope"].Split(' '));
    }

    [Fact]
    public async Task ExpiringToken_IsRenewedAndOtherAppsTenantsAndSecretsGetTheirOwn() {
        var transport = Use(new GraphAuthenticationClientTests.TokenTransport {
            Respond = (call, _) => Task.FromResult(GraphAuthenticationClientTests.TokenTransport.TokenResponse("token-" + call, call == 1 ? 240 : 3600))
        });
        GraphCredential credential = App();
        Assert.Equal("token-1", await TokenAsync(credential));
        Assert.Equal("token-2", await TokenAsync(credential));
        Assert.Equal("token-2", await TokenAsync(credential));
        credential.ClientSecret += "-rotated";
        Assert.Equal("token-3", await TokenAsync(credential));
        credential.ClientId = Guid.NewGuid().ToString();
        Assert.Equal("token-4", await TokenAsync(credential));

        string otherTenant = Guid.NewGuid().ToString();
        credential.DirectoryId = otherTenant;
        transport = Use(new GraphAuthenticationClientTests.TokenTransport(tenant: otherTenant));
        Assert.Equal("token-1", await TokenAsync(credential));
        Assert.Single(transport.Forms);
    }

    [Fact]
    public async Task CertificateFile_SignsAnAssertionInsteadOfSendingASecret() {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pfx");
        using (RSA key = RSA.Create(2048)) {
            var request = new CertificateRequest("CN=Mailozaurr app-only test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, "file-password"));
        }
        try {
            var transport = Use(new GraphAuthenticationClientTests.TokenTransport());
            GraphCredential credential = App();
            credential.ClientSecret = null;
            credential.CertificatePath = path;
            credential.CertificatePassword = "wrong-password";
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TokenAsync(credential));
            Assert.Contains("certificate file that can be read", error.Message);
            Assert.DoesNotContain("wrong-password", error.ToString());
            Assert.Empty(transport.Forms);

            credential.CertificatePassword = "file-password";
            Assert.Equal("token-1", await TokenAsync(credential));
            Dictionary<string, string> form = Assert.Single(transport.Forms);
            Assert.True(form.ContainsKey("client_assertion"));
            Assert.False(form.ContainsKey("client_secret"));
        } finally {
            File.Delete(path);
        }
    }

#if NETFRAMEWORK
    [Fact]
    public async Task PemFileOnNetFramework_SaysThatTheFormatIsTheProblem() {
        GraphCredential credential = App();
        credential.CertificatePemPath = "app.pem";

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TokenAsync(credential));

        Assert.Contains("use a PFX file instead", error.Message);
    }
#endif

    [Fact]
    public async Task Rejection_NamesTheReasonWithoutProviderTextOrSecret() {
        Use(new GraphAuthenticationClientTests.TokenTransport {
            Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) {
                Content = new StringContent($"{{\"error\":\"invalid_client\",\"error_codes\":[7000222],\"error_description\":\"private-text {Secret}\"}}", Encoding.UTF8, "application/json")
            })
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TokenAsync(App()));

        Assert.Equal("Microsoft 365 app sign-in failed: invalid_client (AADSTS7000222, the client secret has expired).", error.Message);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task AppOnlyProfiles_SignInWithANewTokenInsteadOfAStoredOne() {
        Use(new GraphAuthenticationClientTests.TokenTransport());
        string clientId = Guid.NewGuid().ToString();
        var secrets = new AppSignInSecretStore((MailSecretNames.ClientSecret, Secret), (MailSecretNames.AccessToken, "stale"), (MailSecretNames.Password, "stale"));
        SmtpSessionRequest? smtp = null;
        ImapSessionRequest? imap = null;
        Pop3SessionRequest? pop3 = null;

        await new SmtpSessionFactory(secrets, (request, _) => { smtp = request; return Task.FromResult(new Smtp()); }).ConnectAsync(Profile(MailProfileKind.Smtp, clientId));
        await new ImapSessionFactory(secrets, (request, _) => { imap = request; return Task.FromResult(new ImapClient()); }).ConnectAsync(Profile(MailProfileKind.Imap, clientId));
        await new Pop3SessionFactory(secrets, (request, _) => { pop3 = request; return Task.FromResult(new Pop3Client()); }).ConnectAsync(Profile(MailProfileKind.Pop3, clientId));

        Assert.Equal(("shared@contoso.com", "token-1", ProtocolAuthMode.OAuth2), (smtp!.UserName, smtp.Password, smtp.AuthMode));
        Assert.Equal(("shared@contoso.com", "token-1", ProtocolAuthMode.OAuth2), (imap!.UserName, imap.Secret, imap.AuthMode));
        Assert.Equal(("shared@contoso.com", "token-1", ProtocolAuthMode.OAuth2), (pop3!.UserName, pop3.Secret, pop3.AuthMode));
    }

    [Fact]
    public async Task AppOnlySmtpProfile_RefusesTheQueueThatCanOnlyUseAPassword() {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var handler = new SmtpMailSendHandler(new SmtpSessionFactory(new AppSignInSecretStore((MailSecretNames.ClientSecret, Secret)), (_, _) => Task.FromResult(new Smtp())),
            pendingMessageRepository: new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory }));

        var error = await Assert.ThrowsAsync<NotSupportedException>(() => handler.SendAsync(Profile(MailProfileKind.Smtp, Guid.NewGuid().ToString()),
            new SendMessageRequest { QueueOnFailure = true, Message = new DraftMessage { To = { new MessageRecipient { Address = "a@example.com" } } } }));

        Assert.Contains("Send without queueing", error.Message);
    }

    internal static MailProfile Profile(MailProfileKind kind, string clientId, string flow = MailProfileAuthFlowNames.AppOnly) => new() {
        Id = "work", DisplayName = "Work", Kind = kind, DefaultMailbox = "shared@contoso.com",
        Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            [MailProfileSettingsKeys.Server] = "outlook.example.test",
            [MailProfileSettingsKeys.AuthFlow] = flow,
            [MailProfileSettingsKeys.ClientId] = clientId,
            [MailProfileSettingsKeys.TenantId] = TenantId
        }
    };

    // The tenant the shared fake sign-in service answers for.
    private const string TenantId = "9eb24e6c-1b05-43ef-9751-f50c83548dfa";

    private static GraphCredential App() => new() { ClientId = Guid.NewGuid().ToString(), DirectoryId = TenantId, ClientSecret = Secret };

    private static async Task<string> TokenAsync(GraphCredential credential) =>
        (await OAuthHelpers.AcquireO365AppOnlyTokenAsync("alerts@contoso.com", credential)).AccessToken;

    private static GraphAuthenticationClientTests.TokenTransport Use(GraphAuthenticationClientTests.TokenTransport transport) {
        OAuthHelpers.AppOnlyMailTokenTransport = transport.SendAsync;
        return transport;
    }
}

internal sealed class AppSignInSecretStore(params (string Name, string Value)[] secrets) : IMailSecretStore {
    private readonly Dictionary<string, string> values = secrets.ToDictionary(secret => secret.Name, secret => secret.Value);

    public Task<string?> GetSecretAsync(string profileId, string secretName, CancellationToken cancellationToken = default) =>
        Task.FromResult(values.TryGetValue(secretName, out string? value) ? value : null);

    public Task SetSecretAsync(string profileId, string secretName, string secretValue, CancellationToken cancellationToken = default) {
        values[secretName] = secretValue;
        return Task.CompletedTask;
    }

    public Task<bool> RemoveSecretAsync(string profileId, string secretName, CancellationToken cancellationToken = default) =>
        Task.FromResult(values.Remove(secretName));
}
