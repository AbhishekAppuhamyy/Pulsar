using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Pulsar.Tests;

public sealed class FixtureHub : Hub { }

public class PinnedTransportTests
{
    [Fact]
    public async Task EphemeralHostRequiresItsPinnedLeafOnHttpsAndSignalRWebSockets()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Pulsar fixture", key, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using var leaf = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(10));
        // Kestrel on Windows needs a certificate with a Schannel-accessible key.
        using var certificate = X509CertificateLoader.LoadPkcs12(
            leaf.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0,
            listen => listen.UseHttps(certificate)));
        builder.Services.AddSignalR();
        await using var app = builder.Build();
        string ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers.Authorization != "Bearer " + ticket)
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else
                await next(context);
        });
        app.MapGet("/fixture", () => "fixture");
        app.MapHub<FixtureHub>("/fixture-hub");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await app.StartAsync(timeout.Token);
        var address = new Uri(app.Urls.Single());
        var hub = new UriBuilder(address) { Scheme = "wss", Path = "/fixture-hub" }.Uri;

        foreach (bool matches in new[] { true, false })
        {
            byte[] pin = matches ? SHA256.HashData(certificate.RawData) : new byte[32];
            bool Accept(X509Certificate? presented, SslPolicyErrors errors) =>
                presented != null && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0
                && CryptographicOperations.FixedTimeEquals(pin, SHA256.HashData(presented.GetRawCertData()));
            using var http = new HttpClient(new HttpClientHandler {
                UseProxy = false, AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = (_, cert, _, errors) => Accept(cert, errors)
            }) { BaseAddress = address };
            using var socket = new ClientWebSocket();
            socket.Options.Proxy = null;
            socket.Options.RemoteCertificateValidationCallback = (_, cert, _, errors) => Accept(cert, errors);
            socket.Options.SetRequestHeader("Authorization", "Bearer " + ticket);

            if (!matches)
            {
                await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("/fixture", timeout.Token));
                await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(hub, timeout.Token));
                continue;
            }

            using var denied = await http.GetAsync("/fixture", timeout.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            http.DefaultRequestHeaders.Authorization = new("Bearer", ticket);
            Assert.Equal("fixture", await http.GetStringAsync("/fixture", timeout.Token));
            await socket.ConnectAsync(hub, timeout.Token);
            byte[] handshake = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
            await socket.SendAsync(handshake.AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
            var reply = new byte[256];
            int received = 0;
            while (Array.IndexOf(reply, (byte)0x1e, 0, received) < 0)
            {
                var part = await socket.ReceiveAsync(reply.AsMemory(received), timeout.Token);
                Assert.True(part.Count > 0);
                received += part.Count;
            }
            Assert.StartsWith("{}\u001e", Encoding.UTF8.GetString(reply, 0, received));
        }
    }
}
