using System.Net;
using System.Net.Sockets;
using System.Text;
using MailKit.Security;

namespace Mailozaurr.Tests;

/// <summary>Verifies that SMTP, IMAP and POP3 connections really go through the configured proxy.</summary>
[Collection("GraphCollection")]
public sealed class MailProxyTests {
    [Theory]
    [InlineData("socks4", "127.0.0.1", "relay", null)]
    [InlineData("socks4a", "mail.invalid", null, null)]
    [InlineData("socks5", "mail.invalid", null, null)]
    [InlineData("socks5", "mail.invalid", "relay", "proxy-secret")]
    [InlineData("http", "mail.invalid", null, null)]
    [InlineData("http", "mail.invalid", "ACME\\alice", "secret")]
    [InlineData("http", "mail.invalid", "relay", "proxy-secret")]
    public async Task Smtp_SendsThroughTheProxy(string scheme, string server, string? user, string? password) {
        await using var smtpServer = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer();
        // PSCredential.GetNetworkCredential() splits a DOMAIN\user name like this.
        var parts = user?.Split('\\');
        var credential = parts == null ? null : new NetworkCredential(parts[parts.Length - 1], password, parts.Length > 1 ? parts[0] : string.Empty);
        var smtp = new Smtp {
            From = "sender@example.com", To = new object[] { "recipient@example.com" }, TextBody = "text",
            AutoCreateMessage = true, Proxy = MailProxyOptions.Parse($"{scheme}://127.0.0.1:{proxy.Port}", credential)
        };

        var connected = await smtp.ConnectAsync(server, smtpServer.Port, SecureSocketOptions.None);
        Assert.True(connected.Status, connected.Error);
        var sent = await smtp.SendAsync();

        Assert.True(sent.Status, sent.Error);
        Assert.Equal(1, smtpServer.Accepted);
        Assert.Equal($"{server}:{smtpServer.Port}", Assert.Single(proxy.Targets));
        if (user == null) Assert.Empty(proxy.Credentials);
        else Assert.Equal($"{user}:{password}", Assert.Single(proxy.Credentials));
    }

    [Fact]
    public async Task Smtp_ConnectsThroughAnHttpsProxy() {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=127.0.0.1", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Schannel needs a key handle. The import installs nothing in a certificate store.
        using var certificate = CertificateDataLoader.LoadPkcs12(
            generated.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null);
        await using var smtpServer = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer(certificate);
        var smtp = new Smtp {
            Proxy = new MailProxyOptions(MailProxyType.Https, "127.0.0.1", proxy.Port) {
                ServerCertificateValidationCallback = (_, presented, _, _) => presented?.GetCertHashString() == certificate.GetCertHashString()
            }
        };

        var connected = await smtp.ConnectAsync("mail.invalid", smtpServer.Port, SecureSocketOptions.None);

        Assert.True(connected.Status, connected.Error);
        Assert.Equal($"mail.invalid:{smtpServer.Port}", Assert.Single(proxy.Targets));
    }

    [Theory]
    [InlineData(MailProxyType.Socks4, "127.0.0.1")]
    [InlineData(MailProxyType.Socks4a, "127.0.0.1")]
    [InlineData(MailProxyType.Socks5, "127.0.0.1")]
    [InlineData(MailProxyType.Http, "127.0.0.1")]
    [InlineData(MailProxyType.Https, "127.0.0.1")]
    [InlineData(MailProxyType.Https, "::1")]
    public async Task Proxy_ThatNeverAnswers_TimesOut(MailProxyType type, string address) {
        var listener = new TcpListener(IPAddress.Parse(address), 0);
        listener.Start();
        var accepted = listener.AcceptTcpClientAsync();
        var client = new MailProxyOptions(type, address, ((IPEndPoint)listener.LocalEndpoint).Port).CreateClient();
        try {
            var attempt = client.ConnectAsync("127.0.0.1", 25, 1000);

            Assert.Same(attempt, await Task.WhenAny(attempt, Task.Delay(TimeSpan.FromSeconds(20))));
            await Assert.ThrowsAnyAsync<Exception>(() => attempt);
            // The failure must come from the silent proxy, not from being unable to reach it.
            Assert.Equal(TaskStatus.RanToCompletion, accepted.Status);
        } finally {
            listener.Stop();
            if (accepted.Status == TaskStatus.RanToCompletion) (await accepted).Dispose();
        }
    }

    [Fact]
    public async Task ConnectionTest_WithoutAProxy_KeepsTheClientFactoryProxy() {
        await using var smtpServer = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer();
        var originalFactory = Smtp.ClientFactory;
        Smtp.ClientFactory = _ => new ClientSmtp { ProxyClient = new MailKit.Net.Proxy.Socks5Client("127.0.0.1", proxy.Port) };
        try {
            var info = await Task.Run(() => Smtp.TestConnection("mail.invalid", smtpServer.Port, SecureSocketOptions.None, false,
                "recipient@example.com", "sender@example.com", "localhost", null));

            Assert.True(info.RecipientProbe!.Accepted, info.RecipientProbe.Error);
            Assert.Equal(2, proxy.Targets.Count);
            Assert.All(proxy.Targets, target => Assert.Equal($"mail.invalid:{smtpServer.Port}", target));
        } finally {
            Smtp.ClientFactory = originalFactory;
        }
    }

#if NETFRAMEWORK
    [Fact]
    public async Task HttpsProxy_WithoutItsOwnCallback_UsesTheProcessWideOne() {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=127.0.0.1", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var certificate = CertificateDataLoader.LoadPkcs12(
            generated.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null);
        await using var smtpServer = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer(certificate);
        var original = ServicePointManager.ServerCertificateValidationCallback;
        ServicePointManager.ServerCertificateValidationCallback = (sender, presented, _, errors) =>
            presented?.GetCertHashString() == certificate.GetCertHashString() ? Equals(sender, "127.0.0.1")
                : errors == System.Net.Security.SslPolicyErrors.None;
        try {
            var client = new MailProxyOptions(MailProxyType.Https, "127.0.0.1", proxy.Port).CreateClient();
            using var stream = await client.ConnectAsync("mail.invalid", smtpServer.Port, 10000);

            Assert.Equal($"mail.invalid:{smtpServer.Port}", Assert.Single(proxy.Targets));
        } finally {
            ServicePointManager.ServerCertificateValidationCallback = original;
        }
    }
#endif

    [Fact]
    public void RecipientProbe_ReportsAProxyThatCannotBeCreated() {
        var proxy = new MailProxyOptions(MailProxyType.Socks5, new string('a', 256), 1080);

        var info = Smtp.TestRecipient("mail.invalid", 25, "recipient@example.com", "sender@example.com", "localhost",
            SecureSocketOptions.None, false, proxy);

        Assert.False(info.Accepted);
        Assert.NotNull(info.Error);
    }

    [Fact]
    public async Task ConnectionPool_ReusesConnectionsThroughAFactoryProxy() {
        await using var smtpServer = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer();
        var originalFactory = Smtp.ClientFactory;
        SmtpConnectionPool.ClearConnectionPool();
        Smtp.ClientFactory = _ => new ClientSmtp { ProxyClient = new MailKit.Net.Proxy.Socks5Client("127.0.0.1", proxy.Port) };
        try {
            for (var send = 0; send < 2; send++) {
                var smtp = new Smtp { UseConnectionPool = true };
                var result = await smtp.ConnectAsync("127.0.0.1", smtpServer.Port, SecureSocketOptions.None);
                Assert.True(result.Status, result.Error);
                smtp.Dispose();
            }

            Assert.Equal(1, smtpServer.Connections);
        } finally {
            SmtpConnectionPool.ClearConnectionPool();
            Smtp.ClientFactory = originalFactory;
        }
    }

    [Fact]
    public void ConnectionPool_IdentifiesFactoryProxiesByWhatTheySend() {
        var credential = new NetworkCredential("alice", "first", "ACME");
        var client = new MailKit.Net.Proxy.Socks5Client("proxy.invalid", 1080, credential);
        var typedName = new MailKit.Net.Proxy.Socks5Client("proxy.invalid", 1080, new NetworkCredential("ACME\\alice", "first"));
        var before = MailProxyOptions.IdentityOf(client);

        Assert.NotEqual(before, MailProxyOptions.IdentityOf(typedName));
        credential.Password = "second";
        Assert.NotEqual(before, MailProxyOptions.IdentityOf(client));
    }

    [Fact]
    public async Task ConnectionPool_KeepsProxiesApart() {
        await using var smtpServer = new LoopbackSmtpServer();
        await using var first = new LoopbackProxyServer();
        await using var second = new LoopbackProxyServer();
        var originalFactory = Smtp.ClientFactory;
        SmtpConnectionPool.ClearConnectionPool();
        Smtp.ResetClientFactory();
        try {
            await ConnectAndReturnAsync(first);
            await ConnectAndReturnAsync(second);
            await ConnectAndReturnAsync(null);
            await ConnectAndReturnAsync(first);
            await ConnectAndReturnAsync(second);

            Assert.Single(first.Targets);
            Assert.Single(second.Targets);
            Assert.Equal(3, smtpServer.Connections);
        } finally {
            SmtpConnectionPool.ClearConnectionPool();
            Smtp.ClientFactory = originalFactory;
        }

        async Task ConnectAndReturnAsync(LoopbackProxyServer? proxy) {
            var smtp = new Smtp {
                UseConnectionPool = true,
                Proxy = proxy == null ? null : new MailProxyOptions(MailProxyType.Socks5, "127.0.0.1", proxy.Port)
            };
            var result = await smtp.ConnectAsync("127.0.0.1", smtpServer.Port, SecureSocketOptions.None);
            Assert.True(result.Status, result.Error);
            smtp.Dispose(); // hands the connection back to the pool
        }
    }

    [Fact]
    public async Task ConnectionTest_AndRecipientProbe_UseTheProxy() {
        await using var smtpServer = new LoopbackSmtpServer();
        await using var proxy = new LoopbackProxyServer();

        var info = await Task.Run(() => Smtp.TestConnection("mail.invalid", smtpServer.Port, SecureSocketOptions.None, false,
            "recipient@example.com", "sender@example.com", "localhost", null,
            new MailProxyOptions(MailProxyType.Socks5, "127.0.0.1", proxy.Port)));

        Assert.True(info.RecipientProbe!.Accepted, info.RecipientProbe.Error);
        Assert.Equal(2, proxy.Targets.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImapAndPop3_ConnectThroughTheProxy(bool imap) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serving = ServeAsync();
        await using var proxy = new LoopbackProxyServer();
        var options = new MailProxyOptions(MailProxyType.Socks5, "127.0.0.1", proxy.Port);

        if (imap) {
            using var client = await ImapConnector.ConnectAuthenticatedAsync(
                new ImapConnectionRequest("mail.invalid", port, SecureSocketOptions.None, retryCount: 0) { Proxy = options },
                "user", "password", cancellationToken: timeout.Token);
            Assert.True(client.IsAuthenticated);
        } else {
            using var client = await Pop3Connector.ConnectAsync(
                new Pop3ConnectionRequest("mail.invalid", port, SecureSocketOptions.None, retryCount: 0) { Proxy = options },
                (pop3, token) => pop3.AuthenticateAsync("user", "password", token), timeout.Token);
            Assert.True(client.IsAuthenticated);
        }

        Assert.Equal($"mail.invalid:{port}", Assert.Single(proxy.Targets));
        listener.Stop();
        await serving;

        // Just enough protocol for MailKit to connect and sign in.
        async Task ServeAsync() {
            try {
                using var connection = await listener.AcceptTcpClientAsync();
                using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync(imap ? "* OK ready" : "+OK ready");
                while (await reader.ReadLineAsync() is { } line) {
                    var parts = line.Split(' ');
                    if (!imap) {
                        var command = parts[0].ToUpperInvariant();
                        await writer.WriteLineAsync(command switch {
                            "CAPA" => "+OK\r\nUSER\r\n.",
                            "STAT" => "+OK 0 0",
                            _ => "+OK"
                        });
                    } else {
                        var verb = parts[1].ToUpperInvariant();
                        if (verb == "CAPABILITY") await writer.WriteLineAsync("* CAPABILITY IMAP4rev1");
                        if (verb == "LIST") await writer.WriteLineAsync("* LIST () \"/\" \"INBOX\"");
                        await writer.WriteLineAsync(parts[0] + " OK done");
                    }
                }
            } catch (IOException) {
            } catch (ObjectDisposedException) {
            } catch (SocketException) {
            }
        }
    }
}
