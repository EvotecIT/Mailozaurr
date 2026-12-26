using MimeKit;

namespace Mailozaurr.Tests;

[Collection("GraphCollection")]
public sealed class ManagedIdentityProfileTests {
    [Fact]
    public async Task GraphProfile_SignsInWithoutAnySecretAndIgnoresAStoredToken() {
        using var endpoint = new LoopbackIdentityEndpoint(_ => LoopbackIdentityEndpoint.Token("profile-token"));
        using var environment = new IdentityEnvironment(("IDENTITY_ENDPOINT", endpoint.Address), ("IDENTITY_HEADER", "h"));

        using GraphSession session = await new GraphSessionFactory(new AppSignInSecretStore((MailSecretNames.AccessToken, "stale"))).ConnectAsync(GraphProfile());

        Assert.Equal("profile-token", session.Credential!.AccessToken);
        Assert.Equal(GraphSessionAuthenticationMode.Application, session.AuthenticationMode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueuedMessage_HoldsNoAppTokenAndSignsInAgainWhenDelivered(bool managedIdentity) {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var application = managedIdentity
            ? new GraphCredential { UseManagedIdentity = true, ClientId = Guid.NewGuid().ToString(), Cloud = MicrosoftCloud.USGov }
            : new GraphCredential { ClientId = "client", DirectoryId = "tenant", ClientSecret = "secret" };
        try {
            var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });
            var queued = await new GraphMailSendHandler(new ApplicationSessions(application), pendingMessageRepository: repository).SendAsync(GraphProfile(), new SendMessageRequest {
                NotBefore = DateTimeOffset.UtcNow.AddHours(3),
                Message = new DraftMessage { Subject = "Later", TextBody = "text", To = { new MessageRecipient { Address = "a@example.com" } } }
            });
            Assert.True(queued.Queued, queued.Message);
            PendingMessageRecord record = (await repository.GetByMessageIdAsync(queued.QueueMessageId!, CancellationToken.None))!;
            Assert.DoesNotContain(record.ProviderData.Keys, key => key.StartsWith("AccessToken", StringComparison.Ordinal));

            GraphCredential? used = null;
            var sender = new GraphPendingMessageSender(_ => throw new InvalidOperationException("stop before sending"), (credential, _) => {
                used = credential;
                return Task.FromResult("fresh-token");
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(record, CancellationToken.None));

            Assert.Equal(managedIdentity, used!.UseManagedIdentity);
            Assert.Equal(application.Cloud, used.Cloud);
            Assert.Equal(application.ClientId, used.ClientId);
            Assert.Equal(application.ClientSecret, used.ClientSecret);
            // A failed attempt saves the record again, so the new token must not be in it.
            Assert.DoesNotContain(record.ProviderData.Keys, key => key.StartsWith("AccessToken", StringComparison.Ordinal));
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedMessage_KeepsTheTokenOfAnAppWhoseCertificateCannotBeStored(bool withUnusedAlternatives) {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var application = new GraphCredential { ClientId = "client", DirectoryId = "tenant", CertificateBytes = new byte[] { 1 } };
        if (withUnusedAlternatives) {
            // The thumbprint takes precedence, so delivery must not sign in with the file or the secret.
            application.CertificateThumbprint = "00";
            application.CertificatePath = "other.pfx";
            application.ClientSecret = "secret";
        }
        try {
            var repository = new FilePendingMessageRepository(new PendingMessageRepositoryOptions { DirectoryPath = directory });
            var queued = await new GraphMailSendHandler(new ApplicationSessions(application), pendingMessageRepository: repository).SendAsync(GraphProfile(), new SendMessageRequest {
                NotBefore = DateTimeOffset.UtcNow.AddMinutes(5),
                Message = new DraftMessage { Subject = "Later", TextBody = "text", To = { new MessageRecipient { Address = "a@example.com" } } }
            });
            PendingMessageRecord record = (await repository.GetByMessageIdAsync(queued.QueueMessageId!, CancellationToken.None))!;

            OAuthCredential? used = null;
            var sender = new GraphPendingMessageSender(credential => {
                used = credential;
                throw new InvalidOperationException("stop before sending");
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(record, CancellationToken.None));

            Assert.Equal("short-lived", used?.AccessToken);
            Assert.DoesNotContain(record.ProviderData.Values, value => value.Contains("short-lived"));

            used = null;
            record.ProviderData[GraphPendingMessageSender.ExpiresOnKey] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            var expired = await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(record, CancellationToken.None));
            Assert.Contains("has expired", expired.Message);
            Assert.Null(used);
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(MailProfileKind.Imap, MailProfileAuthFlowNames.ManagedIdentity, null, null, "Graph profiles only")]
    [InlineData(MailProfileKind.Smtp, MailProfileAuthFlowNames.ManagedIdentity, null, null, "Graph profiles only")]
    [InlineData(MailProfileKind.Imap, MailProfileAuthFlowNames.AppOnly, MailProfileSettingsKeys.TenantId, null, "'tenantId' is required")]
    [InlineData(MailProfileKind.Pop3, MailProfileAuthFlowNames.AppOnly, MailProfileSettingsKeys.AuthMode, "basic", "signs in with OAuth2")]
    [InlineData(MailProfileKind.Graph, MailProfileAuthFlowNames.ManagedIdentity, MailProfileSettingsKeys.ClientId, "my-identity", "must be a GUID")]
    [InlineData(MailProfileKind.Graph, MailProfileAuthFlowNames.ManagedIdentity, MailProfileSettingsKeys.CertificatePath, "a.pfx", "needs no certificate")]
    [InlineData(MailProfileKind.Graph, MailProfileAuthFlowNames.ManagedIdentity, MailProfileSettingsKeys.Cloud, "Moon", "unknown value 'Moon'")]
    [InlineData(MailProfileKind.Imap, MailProfileAuthFlowNames.AppOnly, MailProfileSettingsKeys.Cloud, "USGov", "'outlook.example.test' is not part of the USGov cloud")]
    [InlineData(MailProfileKind.Imap, MailProfileAuthFlowNames.AppOnly, MailProfileSettingsKeys.Server, "outlook.office365.us", "not part of the Global cloud")]
    public void SettingsThatCannotWork_AreRejectedWhenTheProfileIsSaved(MailProfileKind kind, string flow, string? key, string? value, string expected) {
        MailProfile profile = AppOnlyMailTokenTests.Profile(kind, Guid.NewGuid().ToString(), flow);
        if (key != null && value == null) profile.Settings.Remove(key);
        else if (key != null) profile.Settings[key] = value!;

        MailProfileValidationResult result = MailProfileValidator.Validate(profile);

        Assert.False(result.Succeeded);
        Assert.Contains(expected, Assert.Single(result.Errors));
    }

    [Fact]
    public void DeliveryEngine_AcceptsAppProfilesOnlyWithTheCredentialsTheyNeed() {
        using (new MailDeliveryEngine(Configuration(GraphProfile()))) { }
        MailProfile smtp = AppOnlyMailTokenTests.Profile(MailProfileKind.Smtp, Guid.NewGuid().ToString());
        smtp.Settings[MailProfileSettingsKeys.SecureSocketOptions] = "StartTls";

        Assert.Throws<ArgumentException>(() => new MailDeliveryEngine(Configuration(smtp)));
        using (new MailDeliveryEngine(Configuration(smtp, MailSecretNames.ClientSecret))) { }
    }

    [Fact]
    public async Task DeliveryEngine_UsesTheNextProfileWhenTheAppCannotSignIn() {
        await using var backup = new LoopbackSmtpServer();
        MailProfile app = AppOnlyMailTokenTests.Profile(MailProfileKind.Smtp, Guid.NewGuid().ToString());
        app.Settings[MailProfileSettingsKeys.SecureSocketOptions] = "StartTls";
        // Fails while the certificate is read, before any connection.
        app.Settings[MailProfileSettingsKeys.CertificatePath] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pfx");
        MailDeliveryConfiguration configuration = Configuration(app);
        configuration.Profiles["backup"] = new MailDeliveryProfile {
            Profile = new MailProfile {
                Id = "backup", DisplayName = "Backup", Kind = MailProfileKind.Smtp, DefaultSender = "alerts@contoso.com",
                Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    [MailProfileSettingsKeys.Server] = "127.0.0.1",
                    [MailProfileSettingsKeys.Port] = backup.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    [MailProfileSettingsKeys.SecureSocketOptions] = "None",
                    [MailProfileSettingsKeys.AuthenticationEnabled] = "false"
                }
            }
        };
        configuration.Routes["route"].Profiles.Add("backup");
        using var engine = new MailDeliveryEngine(configuration);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        MailDeliveryResult result = await engine.SendAsync("route", new DraftMessage { Subject = "s", TextBody = "t", To = { new MessageRecipient { Address = "a@example.com" } } }, timeout.Token);

        Assert.True(result.Accepted);
        Assert.Equal(MailDeliveryOutcome.SafeToFallback, result.Attempts[0].Outcome);
        Assert.Equal(1, backup.Accepted);
    }

    private static MailDeliveryConfiguration Configuration(MailProfile profile, string? secret = null) {
        profile.DefaultSender = "alerts@contoso.com";
        var delivery = new MailDeliveryProfile { Profile = profile };
        if (secret != null) delivery.Credentials[secret] = new MailCredentialReference("environment", "MAILOZAURR_TEST_UNUSED");
        var configuration = new MailDeliveryConfiguration();
        configuration.Profiles["work"] = delivery;
        configuration.Routes["route"] = new MailDeliveryRoute { Profiles = { "work" } };
        return configuration;
    }

    private static MailProfile GraphProfile() => new() {
        Id = "work", DisplayName = "Work", Kind = MailProfileKind.Graph, DefaultMailbox = "alerts@contoso.com", DefaultSender = "alerts@contoso.com",
        Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            [MailProfileSettingsKeys.AuthFlow] = MailProfileAuthFlowNames.ManagedIdentity,
            [MailProfileSettingsKeys.ClientId] = Guid.NewGuid().ToString()
        }
    };

    private sealed class ApplicationSessions(GraphCredential application) : IGraphSessionFactory {
        public Task<GraphSession> ConnectAsync(MailProfile profile, CancellationToken cancellationToken = default) {
            var credential = new OAuthCredential { UserName = "alerts@contoso.com", AccessToken = "short-lived", ExpiresOn = DateTimeOffset.MaxValue };
            return Task.FromResult(new GraphSession(new GraphApiClient(credential), "alerts@contoso.com", credential, application, GraphSessionAuthenticationMode.Application));
        }
    }
}
