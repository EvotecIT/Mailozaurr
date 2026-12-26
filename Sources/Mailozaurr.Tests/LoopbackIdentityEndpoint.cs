using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Mailozaurr.Tests;

/// <summary>Local stand-in for a managed identity endpoint. One request per connection.</summary>
internal sealed class LoopbackIdentityEndpoint : IDisposable {
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly Func<string, string> respond;
    private readonly List<string> requests = new();

    internal LoopbackIdentityEndpoint(Func<string, string>? respond = null) {
        this.respond = respond ?? (_ => Token("identity-token"));
        listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/msi/token";
        _ = AcceptAsync();
    }

    internal string Address { get; }

    /// <summary>Request line and headers of each request received.</summary>
    internal string[] Requests { get { lock (requests) return requests.ToArray(); } }

    internal static string Token(string token, string? clientId = null) => Response("200 OK",
        $"{{\"access_token\":\"{token}\",\"expires_on\":\"{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}\",\"resource\":\"r\",\"token_type\":\"Bearer\",\"client_id\":\"{clientId}\"}}");

    internal static string Response(string status, string body, string? header = null) =>
        $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n{(header == null ? string.Empty : header + "\r\n")}\r\n{body}";

    private async Task AcceptAsync() {
        try {
            while (true) {
                using TcpClient client = await listener.AcceptTcpClientAsync();
                using NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                var request = new StringBuilder();
                while (await reader.ReadLineAsync() is { Length: > 0 } line) request.Append(line).Append('\n');
                lock (requests) requests.Add(request.ToString());
                byte[] response = Encoding.ASCII.GetBytes(respond(request.ToString()));
                await stream.WriteAsync(response, 0, response.Length);
            }
        } catch (Exception exception) when (exception is ObjectDisposedException or SocketException or IOException or InvalidOperationException) {
            // The test ended or the client gave up.
        }
    }

    public void Dispose() => listener.Stop();
}

/// <summary>Describes a fake Azure environment and restores the real one afterwards. Values are never read out.</summary>
internal sealed class IdentityEnvironment : IDisposable {
    private static readonly string[] Names = { "IDENTITY_ENDPOINT", "IDENTITY_HEADER", "IDENTITY_SERVER_THUMBPRINT", "IMDS_ENDPOINT", "MSI_ENDPOINT", "MSI_SECRET", "ProgramData" };
    private readonly string?[] original = Names.Select(Environment.GetEnvironmentVariable).ToArray();

    internal IdentityEnvironment(params (string Name, string Value)[] values) {
        foreach (string name in Names) {
            if (name != "ProgramData") Environment.SetEnvironmentVariable(name, null);
        }
        foreach (var (name, value) in values) Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose() {
        for (int index = 0; index < Names.Length; index++) Environment.SetEnvironmentVariable(Names[index], original[index]);
    }
}
