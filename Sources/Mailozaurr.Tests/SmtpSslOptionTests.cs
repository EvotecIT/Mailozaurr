using MailKit.Security;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace Mailozaurr.Tests;

public class SmtpSslOptionTests {
    private class FakeClient : ClientSmtp {
        public SecureSocketOptions? Options;
        public override void Connect(string host, int port, SecureSocketOptions options, System.Threading.CancellationToken cancellationToken = default)
            => Options = options;
        public override Task ConnectAsync(string host, int port, SecureSocketOptions options, System.Threading.CancellationToken cancellationToken = default) {
            Options = options;
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(25, SecureSocketOptions.None, SecureSocketOptions.StartTls)]
    [InlineData(25, SecureSocketOptions.Auto, SecureSocketOptions.StartTls)]
    [InlineData(25, SecureSocketOptions.StartTlsWhenAvailable, SecureSocketOptions.StartTls)]
    [InlineData(25, SecureSocketOptions.SslOnConnect, SecureSocketOptions.SslOnConnect)]
    [InlineData(465, SecureSocketOptions.Auto, SecureSocketOptions.SslOnConnect)]
    [InlineData(465, SecureSocketOptions.None, SecureSocketOptions.SslOnConnect)]
    [InlineData(465, SecureSocketOptions.StartTlsWhenAvailable, SecureSocketOptions.SslOnConnect)]
    [InlineData(465, SecureSocketOptions.StartTls, SecureSocketOptions.StartTls)]
    public async Task Connect_WithUseSsl_AlwaysRequiresEncryption(int port, SecureSocketOptions given, SecureSocketOptions used) {
        foreach (bool asynchronous in new[] { false, true }) {
            var smtp = new Smtp();
            var fake = new FakeClient();
            typeof(Smtp).GetField("<Client>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(smtp, fake);

            if (asynchronous) await smtp.ConnectAsync("h", port, given, true);
            else smtp.Connect("h", port, given, true);

            Assert.Equal(used, fake.Options);
        }
    }
}
