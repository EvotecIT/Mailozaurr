using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Mailozaurr.Tests;

public class GraphApplicationCredentialRotationTests {
    private const string ClientId = "16fa6cf1-0230-46dd-934b-4a5042cd3355";
    private const string TenantId = "9eb24e6c-1b05-43ef-9751-f50c83548dfa";
    private const string ObjectId = "5b2c7e1a-3f4d-4c8e-9a6b-1d2e3f4a5b6c";
    private const string NewKeyId = "f1d8a1e4-7d4b-4a52-9d6c-0f3c2b1a9e87";
    private const string OldSecret = "Abc~synthetic-old-secret";

    [Fact]
    public async Task RotateCertificateAsync_AddsKeyWithProofSignedByCurrentCertificate_AndVerifiesNewCertificate() {
        using X509Certificate2 current = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=current.contoso.com", 2048, TimeSpan.FromDays(10));
        var graph = new FakeGraph(request => request.RequestUri!.AbsolutePath.EndsWith("/addKey", StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, new { keyId = NewKeyId, type = "AsymmetricX509Cert", usage = "Verify" })
            : throw new InvalidOperationException("Unexpected Graph request " + request.RequestUri));
        var tokens = new FakeTokens();
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        GraphCertificateRotationResult result = await rotation.RotateCertificateAsync(
            Credential(current), new GraphCertificateRotationRequest { ApplicationObjectId = ObjectId, KeySize = 3072 });
        using X509Certificate2 replacement = result.Certificate;

        Assert.True(result.Verified);
        Assert.Equal(Guid.Parse(NewKeyId), result.KeyId);
        Assert.True(replacement.HasPrivateKey);
        using (RSA privateKey = replacement.GetRSAPrivateKey()!) Assert.Equal(3072, privateKey.KeySize);
        using (RSA publicKey = replacement.GetRSAPublicKey()!) Assert.Equal(3072, publicKey.KeySize);
        RecordedRequest addKey = Assert.Single(graph.Requests);
        Assert.Equal(HttpMethod.Post, addKey.Method);
        Assert.Equal($"https://graph.microsoft.com/v1.0/applications(appId='{ClientId}')/addKey", Uri.UnescapeDataString(addKey.Uri.AbsoluteUri));
        Assert.Equal("Bearer token-1", addKey.Authorization);
        using JsonDocument body = JsonDocument.Parse(addKey.Body);
        JsonElement key = body.RootElement.GetProperty("keyCredential");
        Assert.Equal("AsymmetricX509Cert", key.GetProperty("type").GetString());
        Assert.Equal("Verify", key.GetProperty("usage").GetString());
        Assert.Equal(replacement.RawData, Convert.FromBase64String(key.GetProperty("key").GetString()!));
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("passwordCredential").ValueKind);
        AssertProof(body.RootElement.GetProperty("proof").GetString()!, current);
        // Sign-in with the current certificate, then a fresh sign-in with the replacement before success.
        Assert.Equal(new[] { CertificateId(current), CertificateId(replacement) }, tokens.AssertionCertificates);
    }

    [Fact]
    public async Task RotateCertificateAsync_AddKeyFails_SendsItOnceAndRemovesNothing() {
        using X509Certificate2 current = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=current.contoso.com", 2048, TimeSpan.FromDays(10));
        using X509Certificate2 replacement = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=next.contoso.com", 2048, TimeSpan.FromDays(90));
        var graph = new FakeGraph(_ => Json(HttpStatusCode.ServiceUnavailable, new { error = new { code = "serviceNotAvailable" } }));
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(new FakeTokens()));

        var error = await Assert.ThrowsAsync<GraphApiException>(() => rotation.RotateCertificateAsync(
            Credential(current), new GraphCertificateRotationRequest { ApplicationObjectId = ObjectId, NewCertificate = replacement }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.EndsWith("/addKey", Assert.Single(graph.Requests).Uri.AbsolutePath);
        Assert.True(replacement.HasPrivateKey); // A caller-supplied certificate is not disposed.
    }

    [Fact]
    public async Task RotateCertificateAsync_NewCertificateNeverSignsIn_ReportsUnverifiedWithinTimeout() {
        using X509Certificate2 current = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=current.contoso.com", 2048, TimeSpan.FromDays(10));
        var graph = new FakeGraph(_ => Json(HttpStatusCode.OK, new { keyId = NewKeyId }));
        var tokens = new FakeTokens { Accept = form => form.ContainsKey("client_assertion") && AssertionCertificate(form) == CertificateId(current) };
        using var http = new HttpClient(graph);
        GraphApplicationCredentialRotationOptions options = Options(tokens);
        options.VerificationTimeout = TimeSpan.FromSeconds(2);

        GraphCertificateRotationResult result = await new GraphApplicationCredentialRotation(http, options).RotateCertificateAsync(
            Credential(current), new GraphCertificateRotationRequest { ApplicationObjectId = ObjectId });
        using X509Certificate2 replacement = result.Certificate;

        Assert.False(result.Verified);
        Assert.Equal(Guid.Parse(NewKeyId), result.KeyId);
        Assert.InRange(tokens.AssertionCertificates.Count(t => t == CertificateId(replacement)), 2, 3);
        Assert.Single(graph.Requests);
    }

    [Fact]
    public async Task RotateCertificateAsync_CanceledDuringVerification_ReturnsUsableUnverifiedCertificate() {
        using X509Certificate2 current = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=current.contoso.com", 2048, TimeSpan.FromDays(10));
        using var cancellation = new CancellationTokenSource();
        var graph = new FakeGraph(_ => Json(HttpStatusCode.OK, new { keyId = NewKeyId }));
        // The first sign-in with the replacement cancels, after addKey has returned.
        var tokens = new FakeTokens {
            Accept = form => {
                if (AssertionCertificate(form) == CertificateId(current)) return true;
                cancellation.Cancel();
                return false;
            }
        };
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        GraphCertificateRotationResult result = await rotation.RotateCertificateAsync(
            Credential(current), new GraphCertificateRotationRequest { ApplicationObjectId = ObjectId }, cancellation.Token);
        using X509Certificate2 replacement = result.Certificate;

        Assert.False(result.Verified);
        Assert.Equal(Guid.Parse(NewKeyId), result.KeyId);
        Assert.Equal(2, tokens.AssertionCertificates.Count);
        using RSA key = replacement.GetRSAPrivateKey()!;
        Assert.NotEmpty(key.SignData(new byte[] { 1 }, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public async Task RotateSecretAsync_CanceledDuringVerification_ReturnsUnverifiedSecret() {
        using var cancellation = new CancellationTokenSource();
        var graph = new FakeGraph(_ => Json(HttpStatusCode.OK, new { keyId = NewKeyId, secretText = "New~synthetic-secret" }));
        // The first sign-in with the new secret cancels, after addPassword has returned.
        var tokens = new FakeTokens {
            Accept = form => {
                if (form["client_secret"] == OldSecret) return true;
                cancellation.Cancel();
                return false;
            }
        };
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        GraphSecretRotationResult result = await rotation.RotateSecretAsync(
            new GraphCredential { ClientId = ClientId, DirectoryId = TenantId, ClientSecret = OldSecret }, cancellationToken: cancellation.Token);

        Assert.False(result.Verified);
        Assert.Equal("New~synthetic-secret", result.SecretText);
        Assert.Equal(Guid.Parse(NewKeyId), result.KeyId);
        Assert.Equal(new[] { OldSecret, "New~synthetic-secret" }, tokens.Secrets);
    }

    [Fact]
    public async Task RotateSecretAsync_CanceledDuringAddPassword_Throws() {
        using var cancellation = new CancellationTokenSource();
        var graph = new FakeGraph(_ => {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        var tokens = new FakeTokens();
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rotation.RotateSecretAsync(
            new GraphCredential { ClientId = ClientId, DirectoryId = TenantId, ClientSecret = OldSecret }, cancellationToken: cancellation.Token));

        Assert.EndsWith("/addPassword", Assert.Single(graph.Requests).Uri.AbsolutePath);
        Assert.Equal(new[] { OldSecret }, tokens.Secrets);
    }

    [Fact]
    public async Task RenewIfDueAsync_SuppliedCertificateExpiresWithinLeadTime_IsRejectedBeforeAnyRequest() {
        using X509Certificate2 current = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=current.contoso.com", 2048, TimeSpan.FromDays(10));
        using X509Certificate2 replacement = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=next.contoso.com", 2048, TimeSpan.FromDays(20));
        var graph = new FakeGraph(_ => throw new InvalidOperationException("No Graph request expected."));
        var tokens = new FakeTokens();
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        await Assert.ThrowsAsync<ArgumentException>(() => rotation.RenewIfDueAsync(Credential(current),
            new GraphCredentialRenewalRequest { RenewBefore = TimeSpan.FromDays(30), Certificate = { NewCertificate = replacement, ApplicationObjectId = ObjectId } }));

        Assert.Empty(graph.Requests);
        Assert.Equal(0, tokens.RequestCount);
    }

    [Fact]
    public async Task RemoveCertificateAsync_CertificateExpiringInMinutes_ProofEndsWithCertificate() {
        using RSA rsa = RSA.Create(2048);
        var certificateRequest = new CertificateRequest("CN=expiring.contoso.com", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 expiring = certificateRequest.CreateSelfSigned(now.AddMinutes(-5), now.AddMinutes(4));
        var graph = new FakeGraph(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(new FakeTokens()));

        await rotation.RemoveCertificateAsync(Credential(expiring), Guid.NewGuid(), ObjectId);

        using JsonDocument body = JsonDocument.Parse(Assert.Single(graph.Requests).Body);
        string proof = body.RootElement.GetProperty("proof").GetString()!;
        AssertProof(proof, expiring);
        using JsonDocument payload = JsonDocument.Parse(DecodeBase64Url(proof.Split('.')[1]));
        Assert.True(payload.RootElement.GetProperty("exp").GetInt64() <= new DateTimeOffset(expiring.NotAfter.ToUniversalTime()).ToUnixTimeSeconds());
    }

    [Fact]
    public async Task RemoveCertificateAsync_SignsProofWithRemainingCertificate() {
        using X509Certificate2 remaining = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=next.contoso.com", 2048, TimeSpan.FromDays(90));
        var graph = new FakeGraph(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(new FakeTokens()));
        Guid oldKey = Guid.NewGuid();

        await rotation.RemoveCertificateAsync(Credential(remaining), oldKey, ObjectId);

        RecordedRequest removeKey = Assert.Single(graph.Requests);
        Assert.EndsWith("/removeKey", removeKey.Uri.AbsolutePath);
        using JsonDocument body = JsonDocument.Parse(removeKey.Body);
        Assert.Equal(oldKey.ToString("D"), body.RootElement.GetProperty("keyId").GetString());
        AssertProof(body.RootElement.GetProperty("proof").GetString()!, remaining);
    }

    [Fact]
    public async Task RenewIfDueAsync_SecretDue_ReadsExpiryRetryingThrottle_AddsAndVerifiesSecretWithoutRemoval() {
        int reads = 0;
        var graph = new FakeGraph(request => {
            if (request.Method == HttpMethod.Get) {
                return ++reads == 1
                    ? Throttled()
                    : Json(HttpStatusCode.OK, new {
                        id = ObjectId, appId = ClientId,
                        keyCredentials = new[] { new { keyId = Guid.NewGuid(), customKeyIdentifier = Convert.ToBase64String(new byte[20]), endDateTime = "2027-05-01T00:00:00Z", type = "AsymmetricX509Cert", usage = "Verify" } },
                        passwordCredentials = new[] {
                            new { keyId = Guid.NewGuid().ToString(), hint = "Xyz", endDateTime = "2026-12-01T00:00:00Z" },
                            new { keyId = Guid.NewGuid().ToString(), hint = "Abc", endDateTime = DateTimeOffset.UtcNow.AddDays(5).ToString("o", CultureInfo.InvariantCulture) }
                        }
                    });
            }
            return Json(HttpStatusCode.OK, new { keyId = NewKeyId, hint = "New", secretText = "New~synthetic-secret", endDateTime = "2027-06-01T00:00:00Z" });
        });
        var tokens = new FakeTokens();
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        GraphCredentialRenewalResult result = await rotation.RenewIfDueAsync(
            new GraphCredential { ClientId = ClientId, DirectoryId = TenantId, ClientSecret = OldSecret },
            new GraphCredentialRenewalRequest { Secret = { DisplayName = "contoso mail service", SecretLifetime = TimeSpan.FromDays(90) } });

        Assert.True(result.Renewed);
        Assert.Equal(GraphApplicationCredentialKind.Secret, result.Kind);
        Assert.True(result.Secret!.Verified);
        Assert.Equal("New~synthetic-secret", result.Secret.SecretText);
        Assert.Equal(Guid.Parse(NewKeyId), result.Secret.KeyId);
        Assert.Equal(new[] { "GET", "GET", "POST" }, graph.Requests.Select(r => r.Method.Method));
        Assert.Contains("$select=id,appId,keyCredentials,passwordCredentials", Uri.UnescapeDataString(graph.Requests[0].Uri.Query));
        RecordedRequest addPassword = graph.Requests[2];
        Assert.EndsWith("/addPassword", addPassword.Uri.AbsolutePath);
        using JsonDocument body = JsonDocument.Parse(addPassword.Body);
        JsonElement password = body.RootElement.GetProperty("passwordCredential");
        Assert.Equal("contoso mail service", password.GetProperty("displayName").GetString());
        DateTimeOffset end = DateTimeOffset.Parse(password.GetProperty("endDateTime").GetString()!, CultureInfo.InvariantCulture);
        Assert.InRange(end, DateTimeOffset.UtcNow.AddDays(89), DateTimeOffset.UtcNow.AddDays(91));
        Assert.Equal(new[] { OldSecret, "New~synthetic-secret" }, tokens.Secrets.Distinct());
        Assert.Equal("New~synthetic-secret", tokens.Secrets.Last());
    }

    [Fact]
    public async Task RenewIfDueAsync_NotDue_SendsNothing() {
        using X509Certificate2 certificate = GraphApplicationCredentialRotation.CreateSelfSignedCertificate("CN=current.contoso.com", 2048, TimeSpan.FromDays(90));
        var graph = new FakeGraph(_ => throw new InvalidOperationException("No Graph request expected."));
        var tokens = new FakeTokens();
        using var http = new HttpClient(graph);
        var rotation = new GraphApplicationCredentialRotation(http, Options(tokens));

        GraphCredentialRenewalResult certificateResult = await rotation.RenewIfDueAsync(Credential(certificate));
        GraphCredentialRenewalResult secretResult = await rotation.RenewIfDueAsync(
            new GraphCredential { ClientId = ClientId, DirectoryId = TenantId, ClientSecret = OldSecret },
            // Only the secret settings apply: the default certificate lifetime is shorter than this lead time.
            new GraphCredentialRenewalRequest {
                RenewBefore = TimeSpan.FromDays(180),
                CurrentSecretExpiresOn = DateTimeOffset.UtcNow.AddDays(200),
                Secret = { SecretLifetime = TimeSpan.FromDays(365) }
            });

        Assert.False(certificateResult.Renewed);
        Assert.Null(certificateResult.Certificate);
        Assert.Equal(new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero), certificateResult.CurrentExpiresOn);
        Assert.False(secretResult.Renewed);
        Assert.Empty(graph.Requests);
        Assert.Equal(0, tokens.RequestCount);
    }

    private static GraphCredential Credential(X509Certificate2 certificate) =>
        new() { ClientId = ClientId, DirectoryId = TenantId, Certificate = certificate };

    private static GraphApplicationCredentialRotationOptions Options(FakeTokens tokens) => new() {
        AuthenticationSend = tokens.SendAsync,
        VerificationDelay = TimeSpan.Zero,
        VerificationTimeout = TimeSpan.FromSeconds(30)
    };

    private static void AssertProof(string proof, X509Certificate2 signer) {
        string[] parts = proof.Split('.');
        Assert.Equal(3, parts.Length);
        using JsonDocument header = JsonDocument.Parse(DecodeBase64Url(parts[0]));
        using JsonDocument payload = JsonDocument.Parse(DecodeBase64Url(parts[1]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal(signer.GetCertHash(), DecodeBase64Url(header.RootElement.GetProperty("x5t").GetString()!));
        Assert.Equal("00000002-0000-0000-c000-000000000000", payload.RootElement.GetProperty("aud").GetString());
        Assert.Equal(ObjectId, payload.RootElement.GetProperty("iss").GetString());
        long notBefore = payload.RootElement.GetProperty("nbf").GetInt64();
        long expires = payload.RootElement.GetProperty("exp").GetInt64();
        Assert.InRange(expires - notBefore, 1, 600);
        Assert.InRange(notBefore, DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        using RSA publicKey = signer.GetRSAPublicKey()!;
        Assert.True(publicKey.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), DecodeBase64Url(parts[2]),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    private static string? AssertionCertificate(IReadOnlyDictionary<string, string> form) {
        if (!form.TryGetValue("client_assertion", out string? assertion)) return null;
        using JsonDocument header = JsonDocument.Parse(DecodeBase64Url(assertion.Split('.')[0]));
        // MSAL identifies the signing certificate by its SHA-256 hash.
        return BitConverter.ToString(DecodeBase64Url(header.RootElement.GetProperty("x5t#S256").GetString()!)).Replace("-", string.Empty);
    }

    private static string CertificateId(X509Certificate2 certificate) {
        using SHA256 sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(certificate.RawData)).Replace("-", string.Empty);
    }

    private static byte[] DecodeBase64Url(string value) {
        string base64 = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '='));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object value) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Throttled() {
        HttpResponseMessage response = Json((HttpStatusCode)429, new { error = new { code = "TooManyRequests" } });
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
        return response;
    }

    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, string Body);

    private sealed class FakeGraph(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler {
        internal List<RecordedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            string body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync();
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
            return respond(request);
        }
    }

    private sealed class FakeTokens {
        private readonly Uri _tokenEndpoint = new("https://login.microsoftonline.com/" + TenantId + "/oauth2/v2.0/token");
        private int _issued;

        internal Func<IReadOnlyDictionary<string, string>, bool> Accept { get; set; } = _ => true;
        internal int RequestCount { get; private set; }
        internal List<string> AssertionCertificates { get; } = new();
        internal List<string> Secrets { get; } = new();

        internal async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken) {
            using HttpRequestMessage request = createRequest();
            lock (this) RequestCount++;
            if (request.Method == HttpMethod.Get) {
                return Json(HttpStatusCode.OK, new {
                    authorization_endpoint = "https://login.microsoftonline.com/" + TenantId + "/oauth2/v2.0/authorize",
                    token_endpoint = _tokenEndpoint.AbsoluteUri,
                    issuer = "https://login.microsoftonline.com/" + TenantId + "/v2.0",
                    jwks_uri = "https://login.microsoftonline.com/" + TenantId + "/discovery/v2.0/keys"
                });
            }
            Assert.Equal(_tokenEndpoint, request.RequestUri);
            string body = await request.Content!.ReadAsStringAsync();
            Dictionary<string, string> form = body.Split('&').ToDictionary(
                field => WebUtility.UrlDecode(field.Substring(0, field.IndexOf('='))),
                field => WebUtility.UrlDecode(field.Substring(field.IndexOf('=') + 1)));
            lock (this) {
                if (AssertionCertificate(form) is string certificate) AssertionCertificates.Add(certificate);
                if (form.TryGetValue("client_secret", out string? secret)) Secrets.Add(secret);
            }
            if (!Accept(form)) {
                return Json(HttpStatusCode.Unauthorized, new { error = "invalid_client", error_description = "AADSTS700027: synthetic", error_codes = new[] { 700027 } });
            }
            int issued = Interlocked.Increment(ref _issued);
            return Json(HttpStatusCode.OK, new { access_token = "token-" + issued, token_type = "Bearer", expires_in = 3600, ext_expires_in = 3600 });
        }
    }
}
