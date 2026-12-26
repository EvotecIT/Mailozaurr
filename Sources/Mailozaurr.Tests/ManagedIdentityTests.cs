using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;

namespace Mailozaurr.Tests;

// The identity endpoint is described by process-wide environment variables.
[Collection("GraphCollection")]
public sealed class ManagedIdentityTests {
    private const string Graph = "https://graph.microsoft.com";
    private const string Marker = "private-provider-text";

    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    [Fact]
    public async Task AppServiceIdentity_FollowsTheProtocolAndKeepsTheTokenInMemoryOnly() {
        OAuthCacheTestHelper.ResetOAuthTokenCache();
        OAuthCacheTestHelper.DeleteOAuthCacheFile();
        using var endpoint = new LoopbackIdentityEndpoint();
        using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IDENTITY_HEADER", "header-value"));
        string clientId = Guid.NewGuid().ToString();
        var credential = new GraphCredential { UseManagedIdentity = true, ClientId = clientId };

        Assert.Equal("Bearer identity-token", await MicrosoftGraphUtils.ConnectO365GraphAsync(credential, string.Empty, Graph));
        Assert.Equal("Bearer identity-token", await MicrosoftGraphUtils.ConnectO365GraphAsync(credential, string.Empty, Graph));

        string request = Assert.Single(endpoint.Requests);
        Assert.StartsWith("GET /msi/token?", request);
        Assert.Contains("api-version=2019-08-01", request);
        Assert.Contains("resource=" + Graph, Uri.UnescapeDataString(request));
        Assert.Contains("client_id=" + clientId, request);
        Assert.Contains("X-IDENTITY-HEADER: header-value\n", request, StringComparison.OrdinalIgnoreCase);
        // Azure Automation refuses requests without it.
        Assert.Contains("Metadata: true\n", request, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(OAuthCacheTestHelper.GetOAuthCacheFilePath()));
    }

    [Fact]
    public async Task DifferentIdentitiesAndResources_NeverShareAToken() {
        int issued = 0;
        using var endpoint = new LoopbackIdentityEndpoint(_ => LoopbackIdentityEndpoint.Token("token-" + ++issued));
        using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IDENTITY_HEADER", "h"));
        string first = Guid.NewGuid().ToString(), second = Guid.NewGuid().ToString();
        string resource = "https://" + Guid.NewGuid().ToString("N") + ".example.test";
        var tokens = new List<string>();
        foreach (var (clientId, target) in new[] { (string.Empty, resource), (first, resource), (second, resource), (first, resource + "/other") }) {
            tokens.Add((await ManagedIdentityTokenClient.GetAuthorizationAsync(new GraphCredential { UseManagedIdentity = true, ClientId = clientId }, target)).AccessToken);
        }

        Assert.Equal(new[] { "token-1", "token-2", "token-3", "token-4" }, tokens);
        Assert.DoesNotContain("client_id", endpoint.Requests[0]);
    }

    [Fact]
    public async Task RedirectFromTheIdentityEndpoint_IsNotFollowed() {
        using var other = new LoopbackIdentityEndpoint();
        using var endpoint = new LoopbackIdentityEndpoint(_ => LoopbackIdentityEndpoint.Response("307 Temporary Redirect", string.Empty, "Location: " + other.Address));
        using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IDENTITY_HEADER", "h"));

        var error = await Assert.ThrowsAsync<ManagedIdentityException>(() => ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph));

        Assert.Contains("HTTP 307", error.Message);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public async Task VirtualMachine_AsksOnlyTheMetadataAddress() {
        using var environment = new IdentityEnvironment();
        var transport = new StubTransport(_ => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent($"{{\"access_token\":\"vm-token\",\"expires_on\":\"{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}\",\"token_type\":\"Bearer\"}}")
        });

        var authorization = await ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph, transport: transport);

        Assert.Equal("vm-token", authorization.AccessToken);
        HttpRequestMessage request = Assert.Single(transport.Requests);
        // A machine that runs the Azure Arc agent answers on its own fixed address instead.
        Assert.Contains(request.RequestUri!.GetLeftPart(UriPartial.Path), new[] {
            "http://169.254.169.254/metadata/identity/oauth2/token", "http://127.0.0.1:40342/metadata/identity/oauth2/token" });
        Assert.Equal("true", Assert.Single(request.Headers.GetValues("Metadata")));
    }

    [Fact]
    public async Task OutsideAzure_SaysWhereItWorksWithoutRepeatingTheRequest() {
        using var environment = new IdentityEnvironment();
        var transport = new StubTransport(_ => throw new HttpRequestException(Marker));

        var error = await Assert.ThrowsAsync<ManagedIdentityException>(() => ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph, transport: transport));

        Assert.StartsWith("No managed identity is available here.", error.Message);
        Assert.DoesNotContain(Marker, error.ToString());
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task DefaultResourceOfAnotherApi_IsRefusedBeforeAnyRequest() {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => MicrosoftGraphUtils.ConnectO365GraphAsync(UserAssigned(), string.Empty));

        Assert.Contains("https://graph.microsoft.com", error.Message);
    }

    [Fact]
    public async Task ShorterCallerTimeout_EndsTheRequest() {
        using var environment = new IdentityEnvironment();
        using var transport = new SilentTransport();

        var error = await Assert.ThrowsAsync<ManagedIdentityException>(() =>
            ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph, timeout: TimeSpan.FromMilliseconds(50), transport: transport));

        Assert.Contains("Use a longer timeout", error.Message);
    }

    [Fact]
    public async Task IdentityNotAssigned_ExplainsTheFixWithoutProviderText() {
        using var environment = new IdentityEnvironment();
        var transport = new StubTransport(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) {
            Content = new StringContent($"{{\"error\":\"invalid_request\",\"error_description\":\"{Marker}\"}}")
        });

        var error = await Assert.ThrowsAsync<ManagedIdentityException>(() => ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph, transport: transport));

        Assert.Contains("assigned to this resource", error.Message);
        Assert.DoesNotContain(Marker, error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task ArcChallenge_ReadsOnlyFilesInTheAgentsTokenFolder() {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".key");
        File.WriteAllText(file, "file-content");
        try {
            using var endpoint = new LoopbackIdentityEndpoint(_ => LoopbackIdentityEndpoint.Response("401 Unauthorized", string.Empty, "WWW-Authenticate: Basic realm=" + file));
            using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IMDS_ENDPOINT", "http://127.0.0.1:1"));

            await Assert.ThrowsAsync<ManagedIdentityException>(() => ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph));

            Assert.DoesNotContain("Authorization", Assert.Single(endpoint.Requests));
        } finally {
            File.Delete(file);
        }
    }

    [Fact(Skip = "The token folder can be redirected only on Windows.", SkipUnless = nameof(IsWindows))]
    public async Task ArcChallenge_IsAnsweredWithTheFileContent() {
        string programData = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(programData, "AzureConnectedMachineAgent", "Tokens");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "challenge.key");
        File.WriteAllText(file, "file-content");
        try {
            GraphCredential credential = UserAssigned();
            using var endpoint = new LoopbackIdentityEndpoint(request => request.Contains("Authorization: Basic file-content\n")
                ? LoopbackIdentityEndpoint.Token("arc-token", credential.ClientId)
                : LoopbackIdentityEndpoint.Response("401 Unauthorized", string.Empty, "WWW-Authenticate: Basic realm=" + file));
            using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IMDS_ENDPOINT", "http://127.0.0.1:1"), ("ProgramData", programData));

            Assert.Equal("arc-token", (await ManagedIdentityTokenClient.GetAuthorizationAsync(credential, Graph)).AccessToken);
        } finally {
            Directory.Delete(programData, recursive: true);
        }
    }

    [Theory]
    [InlineData("Service Fabric", "IDENTITY_ENDPOINT=http://127.0.0.1:1", "IDENTITY_HEADER=h", "IDENTITY_SERVER_THUMBPRINT=t")]
    [InlineData("Cloud Shell", "MSI_ENDPOINT=http://127.0.0.1:1")]
    [InlineData("without IDENTITY_HEADER", "IDENTITY_ENDPOINT=http://127.0.0.1:1")]
    [InlineData("another machine", "IDENTITY_ENDPOINT=http://192.0.2.1/token", "IMDS_ENDPOINT=http://192.0.2.1")]
    public async Task EnvironmentWithAnotherProtocol_IsRefusedBeforeAnyRequest(string expected, params string[] variables) {
        using var environment = new IdentityEnvironment(variables.Select(value => (value.Split('=')[0], value.Split('=')[1])).ToArray());
        var transport = new StubTransport(_ => new HttpResponseMessage(HttpStatusCode.OK));

        var error = await Assert.ThrowsAsync<ManagedIdentityException>(() => ManagedIdentityTokenClient.GetAuthorizationAsync(UserAssigned(), Graph, transport: transport));

        Assert.Contains(expected, error.Message);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task ConvertedCredential_SignsInAndReportsTheReasonWhenItFails() {
        bool available = true;
        using var endpoint = new LoopbackIdentityEndpoint(_ => available
            ? LoopbackIdentityEndpoint.Token("sender-token")
            : LoopbackIdentityEndpoint.Response("400 Bad Request", $"{{\"message\":\"{Marker}\"}}"));
        using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IDENTITY_HEADER", "h"));

        using var graph = new Graph { ErrorAction = ActionPreference.Continue };
        graph.Authenticate(new NetworkCredential(GraphCredential.GetManagedIdentityUserName(Guid.NewGuid().ToString()), "managed-identity"));
        Assert.True((await graph.ConnectO365GraphAsync()).Status);
        Assert.Equal("sender-token", graph.AccessToken);

        available = false;
        graph.Authenticate(new NetworkCredential(GraphCredential.GetManagedIdentityUserName(Guid.NewGuid().ToString()), "managed-identity"));
        GraphSmtpResult failed = await graph.ConnectO365GraphAsync();
        Assert.False(failed.Status);
        Assert.Contains("assigned to this resource", failed.Error);
        Assert.DoesNotContain(Marker, failed.Error);
    }

    // MSAL shares its token cache across the process, so each test uses its own identity.
    private static GraphCredential UserAssigned() => new() { UseManagedIdentity = true, ClientId = Guid.NewGuid().ToString() };

    private sealed class SilentTransport : HttpMessageHandler {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Never answers.");
        }
    }

    private sealed class StubTransport(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler {
        internal List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }
}
