using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Security;
using System.Net;
using Xunit;

namespace Mailozaurr.Tests;

public sealed class ProtocolAuthTests {
    [Theory]
    [InlineData(null, ProtocolAuthMode.Basic)]
    [InlineData("", ProtocolAuthMode.Basic)]
    [InlineData(" ", ProtocolAuthMode.Basic)]
    [InlineData("basic", ProtocolAuthMode.Basic)]
    [InlineData("BASIC", ProtocolAuthMode.Basic)]
    [InlineData("oauth2", ProtocolAuthMode.OAuth2)]
    [InlineData("oauth", ProtocolAuthMode.OAuth2)]
    [InlineData("xoauth2", ProtocolAuthMode.OAuth2)]
    [InlineData("unexpected", ProtocolAuthMode.Basic)]
    public void ParseMode_ParsesExpectedValues(string? raw, ProtocolAuthMode expected) {
        var mode = ProtocolAuth.ParseMode(raw);
        Assert.Equal(expected, mode);
    }

    [Fact]
    public void ParseMode_UsesProvidedFallbackForUnknownValue() {
        var mode = ProtocolAuth.ParseMode("unexpected", fallback: ProtocolAuthMode.OAuth2);
        Assert.Equal(ProtocolAuthMode.OAuth2, mode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccessToken_IsNotSentToSmtpServerWithoutEncryption(bool asynchronous) {
        await using var server = new LoopbackSmtpServer(authenticationCode: 235);
        var smtp = new Smtp();
        Assert.True((await smtp.ConnectAsync("127.0.0.1", server.Port, SecureSocketOptions.None)).Status);
        var credential = new NetworkCredential("user@example.com", "token");

        SmtpResult result = asynchronous ? await smtp.AuthenticateAsync(credential, isOAuth: true) : smtp.Authenticate(credential, isOAuth: true);

        Assert.False(result.Status);
        Assert.Contains("not encrypted", result.Error);
        Assert.Equal(0, server.Authentications);
        smtp.Dispose();
    }

    [Fact]
    public async Task AccessToken_IsNotSentToImapOrPop3ServerWithoutEncryption() {
        using var imap = new ImapClient();
        using var pop3 = new Pop3Client();
        Assert.Contains("not encrypted", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ProtocolAuth.AuthenticateImapAsync(imap, "user@example.com", "token", ProtocolAuthMode.OAuth2))).Message);
        Assert.Contains("not encrypted", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ProtocolAuth.AuthenticatePop3Async(pop3, "user@example.com", "token", ProtocolAuthMode.OAuth2))).Message);
    }

    [Theory]
    [InlineData("eyJhbGciOi", true)]
    [InlineData("ya29.token", false)]
    public async Task RejectedMicrosoftToken_ExplainsTheExchangeSetup(string token, bool explained) {
        using var client = new RejectingClient();

        var error = await Assert.ThrowsAsync<AuthenticationException>(() =>
            ProtocolAuth.AuthenticateSmtpAsync(client, "user@example.com", token, ProtocolAuthMode.OAuth2));

        Assert.StartsWith("535: 5.7.3 Authentication unsuccessful", error.Message);
        Assert.Equal(explained, error.Message.Contains("SMTP.SendAsApp"));
        Assert.DoesNotContain(token, error.ToString());
    }

    private sealed class RejectingClient : ClientSmtp {
        public override bool IsSecure => true;
        public override Task AuthenticateAsync(SaslMechanism mechanism, CancellationToken cancellationToken = default) =>
            Task.FromException(new AuthenticationException("535: 5.7.3 Authentication unsuccessful"));
    }
}
