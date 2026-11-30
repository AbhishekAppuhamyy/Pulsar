using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Pulsar.Core;
using Pulsar.Server;
using Xunit;

namespace Pulsar.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public ManualTimeProvider(DateTimeOffset? start = null)
    {
        _utcNow = start ?? new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta)
    {
        _utcNow = _utcNow.Add(delta);
    }
}

public sealed class SecureConnectionTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(20);

    private static async Task<(PulsarServerHost Host, TlsCertificateBundle Cert, ManualTimeProvider Clock)> StartTestHostAsync(
        IDeviceGrantStore? grantStore = null,
        IHostIdentityStore? identityStore = null,
        ManualTimeProvider? clock = null)
    {
        clock ??= new ManualTimeProvider();
        var cert = TlsCertificateManager.CreateEphemeralSelfSigned(IPAddress.Loopback, clock);
        var host = new PulsarServerHost(
            grantStore ?? new InMemoryDeviceGrantStore(),
            identityStore ?? new InMemoryHostIdentityStore(),
            new DeterministicFixtureProvider(clock, "TEST-PC"),
            clock);

        using var cts = new CancellationTokenSource(TestTimeout);
        await host.StartAsync(new PulsarHostOptions(
            IPAddress.Loopback,
            Port: 0,
            SubnetPrefixLength: 8,
            cert,
            EnableFixtureTicker: false,
            ClearDefaultLogging: true), cts.Token);

        return (host, cert, clock);
    }

    private static HttpClient CreatePinnedHttpClient(Uri baseAddress, string certPinBase64Url, DateTimeOffset? utcNow = null)
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, cert, _, errors) =>
                TlsCertificateManager.ValidatePinnedCertificate(cert, errors, certPinBase64Url, IPAddress.Loopback, utcNow)
        };
        return new HttpClient(handler) { BaseAddress = baseAddress };
    }

    private static async Task<ClientWebSocket> ConnectPinnedSignalRAsync(
        Uri baseAddress,
        string certPinBase64Url,
        string accessToken,
        DateTimeOffset utcNow,
        CancellationToken ct)
    {
        var wsUri = new UriBuilder(baseAddress) { Scheme = "wss", Path = "/hubs/v1/dashboard" }.Uri;
        var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        socket.Options.RemoteCertificateValidationCallback = (_, cert, _, errors) =>
            TlsCertificateManager.ValidatePinnedCertificate(cert, errors, certPinBase64Url, IPAddress.Loopback, utcNow);
        socket.Options.SetRequestHeader("Authorization", "Bearer " + accessToken);

        await socket.ConnectAsync(wsUri, ct);

        byte[] handshake = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
        await socket.SendAsync(handshake, WebSocketMessageType.Text, true, ct);
        string reply = await ReceiveSignalRMessageAsync(socket, ct);
        Assert.Equal("{}", reply);
        return socket;
    }

    private static async Task SendSignalRAsync(ClientWebSocket socket, object message, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(message, PulsarJson.Options) + "\u001e";
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private static async Task<string> ReceiveSignalRMessageAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException("WebSocket closed by server.");
            if (result.Count > 0)
            {
                ms.Write(buffer, 0, result.Count);
                byte[] current = ms.ToArray();
                int sep = Array.IndexOf(current, (byte)0x1e);
                if (sep >= 0)
                    return Encoding.UTF8.GetString(current, 0, sep);
            }
        }
    }

    private static async Task WaitForServerCloseAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (socket.State == WebSocketState.Open)
        {
            try
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    return;
            }
            catch (WebSocketException)
            {
                return;
            }
        }
    }

    private static async Task<(string DeviceId, string DeviceSecret, string AccessToken)> PairAndIssueTokenAsync(
        PulsarServerHost host,
        HttpClient http,
        string deviceName,
        CancellationToken ct)
    {
        ActiveInviteView invite = host.CreatePairingInvitation();
        PairingQrPayload? qr = JsonSerializer.Deserialize<PairingQrPayload>(invite.QrPayloadJson, PulsarJson.Options);
        Assert.NotNull(qr);

        string deviceId = Guid.NewGuid().ToString("D");
        string deviceSecret = CryptoHelpers.GenerateRandomBase64Url(32);

        using var claimReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new PairingClaimRequest(deviceId, deviceSecret, deviceName), PulsarJson.Options),
                Encoding.UTF8,
                "application/json")
        };
        claimReq.Headers.Authorization = new AuthenticationHeaderValue("Pairing", qr.InviteSecret);

        using HttpResponseMessage claimRes = await http.SendAsync(claimReq, ct);
        Assert.Equal(HttpStatusCode.Accepted, claimRes.StatusCode);

        PendingPairingClaim? pending = host.Security.GetPendingClaim();
        Assert.NotNull(pending);
        Assert.Equal(deviceId, pending.DeviceId);
        Assert.Equal(
            CryptoHelpers.ComputeConfirmationCode(CryptoHelpers.Sha256Utf8(deviceSecret)),
            pending.ConfirmationCode);

        Assert.True(host.Security.ApprovePendingClaim(deviceId));

        using var sessionReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
        sessionReq.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{deviceSecret}");
        using HttpResponseMessage sessionRes = await http.SendAsync(sessionReq, ct);
        Assert.Equal(HttpStatusCode.OK, sessionRes.StatusCode);

        SessionTokenResponse? token = JsonSerializer.Deserialize<SessionTokenResponse>(
            await sessionRes.Content.ReadAsStringAsync(ct), PulsarJson.Options);
        Assert.NotNull(token);
        Assert.Equal("Bearer", token.TokenType);
        Assert.Equal(deviceId, token.DeviceId);

        return (deviceId, deviceSecret, token.AccessToken);
    }

    [Fact]
    public async Task ServerStartupShutdownAndPinValidationWorkForHttpsAndWss()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var _ = host;
        using var __ = cert;
        using var cts = new CancellationTokenSource(TestTimeout);

        Assert.True(host.IsRunning);
        Assert.NotNull(host.BaseUri);

        // Valid pin succeeds
        using var goodHttp = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());
        var (_, _, accessToken) = await PairAndIssueTokenAsync(host, goodHttp, "Phone One", cts.Token);

        using var snapReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/snapshot");
        snapReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage snapRes = await goodHttp.SendAsync(snapReq, cts.Token);
        Assert.Equal(HttpStatusCode.OK, snapRes.StatusCode);
        Assert.Equal("no-store", snapRes.Headers.CacheControl?.ToString());

        using ClientWebSocket goodWs = await ConnectPinnedSignalRAsync(
            host.BaseUri!, cert.Sha256Base64Url, accessToken, clock.GetUtcNow(), cts.Token);
        Assert.Equal(WebSocketState.Open, goodWs.State);

        // Invalid pin is rejected on both HTTPS and WSS
        string badPin = CryptoHelpers.ToBase64Url(new byte[32]);
        using var badHttp = CreatePinnedHttpClient(host.BaseUri!, badPin, clock.GetUtcNow());
        await Assert.ThrowsAsync<HttpRequestException>(() => badHttp.GetAsync("/api/v1/snapshot", cts.Token));
        await Assert.ThrowsAsync<WebSocketException>(() =>
            ConnectPinnedSignalRAsync(host.BaseUri!, badPin, accessToken, clock.GetUtcNow(), cts.Token));

        // Clean shutdown releases listener
        await host.StopAsync(cts.Token);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task PairingRejectsInvalidExpiredReusedAndConcurrentInvitesAndDeviceIdCollisions()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var _ = host;
        using var __ = cert;
        using var cts = new CancellationTokenSource(TestTimeout);
        using var http = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());

        // 1. Expired invitation rejected
        ActiveInviteView expiringInvite = host.CreatePairingInvitation();
        PairingQrPayload expiringQr = JsonSerializer.Deserialize<PairingQrPayload>(expiringInvite.QrPayloadJson, PulsarJson.Options)!;
        clock.Advance(TimeSpan.FromSeconds(121));

        using (var expiredReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new PairingClaimRequest(Guid.NewGuid().ToString("D"), CryptoHelpers.GenerateRandomBase64Url(32), "Late Phone"), PulsarJson.Options),
                Encoding.UTF8, "application/json")
        })
        {
            expiredReq.Headers.Authorization = new AuthenticationHeaderValue("Pairing", expiringQr.InviteSecret);
            using HttpResponseMessage res = await http.SendAsync(expiredReq, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // 2. Concurrent pairing attempts against one valid invite: at most ONE succeeds
        host.RateLimiter.Reset();
        ActiveInviteView raceInvite = host.CreatePairingInvitation();
        PairingQrPayload raceQr = JsonSerializer.Deserialize<PairingQrPayload>(raceInvite.QrPayloadJson, PulsarJson.Options)!;

        Task<HttpStatusCode>[] raceTasks = Enumerable.Range(0, 10).Select(async i =>
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new PairingClaimRequest(
                        Guid.NewGuid().ToString("D"),
                        CryptoHelpers.GenerateRandomBase64Url(32),
                        $"Race Phone {i}"), PulsarJson.Options),
                    Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Pairing", raceQr.InviteSecret);
            using HttpResponseMessage res = await http.SendAsync(req, cts.Token);
            return res.StatusCode;
        }).ToArray();

        HttpStatusCode[] raceResults = await Task.WhenAll(raceTasks);
        Assert.Equal(1, raceResults.Count(s => s == HttpStatusCode.Accepted));
        Assert.True(raceResults.Count(s => s is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests) == 9);

        // 3. Reusing the already-consumed invite fails
        host.RateLimiter.Reset();
        using (var reuseReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new PairingClaimRequest(Guid.NewGuid().ToString("D"), CryptoHelpers.GenerateRandomBase64Url(32), "Replay Phone"), PulsarJson.Options),
                Encoding.UTF8, "application/json")
        })
        {
            reuseReq.Headers.Authorization = new AuthenticationHeaderValue("Pairing", raceQr.InviteSecret);
            using HttpResponseMessage res = await http.SendAsync(reuseReq, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // 4. Approve winner, then verify deviceId collision returns 409 without overwriting
        PendingPairingClaim winner = host.Security.GetPendingClaim()!;
        Assert.True(host.Security.ApprovePendingClaim(winner.DeviceId));

        host.RateLimiter.Reset();
        ActiveInviteView freshInvite = host.CreatePairingInvitation();
        PairingQrPayload freshQr = JsonSerializer.Deserialize<PairingQrPayload>(freshInvite.QrPayloadJson, PulsarJson.Options)!;
        using (var collisionReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new PairingClaimRequest(winner.DeviceId, CryptoHelpers.GenerateRandomBase64Url(32), "Impostor"), PulsarJson.Options),
                Encoding.UTF8, "application/json")
        })
        {
            collisionReq.Headers.Authorization = new AuthenticationHeaderValue("Pairing", freshQr.InviteSecret);
            using HttpResponseMessage res = await http.SendAsync(collisionReq, cts.Token);
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
            ApiProblemDetails? problem = JsonSerializer.Deserialize<ApiProblemDetails>(await res.Content.ReadAsStringAsync(cts.Token), PulsarJson.Options);
            Assert.Equal(ApiErrorCode.DeviceIdInUse, problem?.Code);
        }

        // Original device name must remain untouched
        ConnectedDeviceSummary? existing = host.Security.GetDevices().SingleOrDefault(d => d.DeviceId == winner.DeviceId);
        Assert.NotNull(existing);
        Assert.NotEqual("Impostor", existing.DeviceName);
    }

    [Fact]
    public async Task PendingPollReturns202WithoutPenaltyAndPendingClaimExpiresAfter60Seconds()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var _ = host;
        using var __ = cert;
        using var cts = new CancellationTokenSource(TestTimeout);
        using var http = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());

        ActiveInviteView invite = host.CreatePairingInvitation();
        PairingQrPayload qr = JsonSerializer.Deserialize<PairingQrPayload>(invite.QrPayloadJson, PulsarJson.Options)!;
        string deviceId = Guid.NewGuid().ToString("D");
        string secret = CryptoHelpers.GenerateRandomBase64Url(32);

        using var claimReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
        {
            Content = new StringContent(JsonSerializer.Serialize(new PairingClaimRequest(deviceId, secret, "Polling Phone"), PulsarJson.Options), Encoding.UTF8, "application/json")
        };
        claimReq.Headers.Authorization = new AuthenticationHeaderValue("Pairing", qr.InviteSecret);
        using HttpResponseMessage claimRes = await http.SendAsync(claimReq, cts.Token);
        Assert.Equal(HttpStatusCode.Accepted, claimRes.StatusCode);

        // Poll 8 times (> auth failure limit of 5): must keep returning 202 and never 429
        for (int i = 0; i < 8; i++)
        {
            using var pollReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
            pollReq.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{secret}");
            using HttpResponseMessage pollRes = await http.SendAsync(pollReq, cts.Token);
            Assert.Equal(HttpStatusCode.Accepted, pollRes.StatusCode);
            clock.Advance(TimeSpan.FromSeconds(2));
        }

        // Advance past 60s total: pending claim expires
        clock.Advance(TimeSpan.FromSeconds(50));
        Assert.False(host.Security.ApprovePendingClaim(deviceId));

        using var expiredPoll = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
        expiredPoll.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{secret}");
        using HttpResponseMessage expiredRes = await http.SendAsync(expiredPoll, cts.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredRes.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedSignalRSubscriptionMediaCommandsAndDeduplicationWork()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var _ = host;
        using var __ = cert;
        using var cts = new CancellationTokenSource(TestTimeout);
        using var http = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());

        var (_, _, token) = await PairAndIssueTokenAsync(host, http, "Dashboard Phone", cts.Token);
        using ClientWebSocket ws = await ConnectPinnedSignalRAsync(
            host.BaseUri!, cert.Sha256Base64Url, token, clock.GetUtcNow(), cts.Token);

        // Subscribe with spectrum enabled
        await SendSignalRAsync(ws, new { type = 1, invocationId = "sub-1", target = "Subscribe", arguments = new object[] { new SubscribeRequest(true) } }, cts.Token);
        string subRaw = await ReceiveSignalRMessageAsync(ws, cts.Token);
        using JsonDocument subDoc = JsonDocument.Parse(subRaw);
        Assert.Equal(3, subDoc.RootElement.GetProperty("type").GetInt32());
        Assert.Equal("sub-1", subDoc.RootElement.GetProperty("invocationId").GetString());
        JsonElement snapshot = subDoc.RootElement.GetProperty("result");
        Assert.Equal(1, snapshot.GetProperty("protocolVersion").GetInt32());
        Assert.Equal("TEST-PC", snapshot.GetProperty("computerName").GetString());
        string epoch = snapshot.GetProperty("epoch").GetString()!;
        string sessionId = snapshot.GetProperty("media").GetProperty("data").GetProperty("sessionId").GetString()!;

        // Publish deterministic metrics & spectrum and verify delivery
        var fixtureProvider = (DeterministicFixtureProvider)host.DataProvider;
        fixtureProvider.PublishNextMetrics();
        string metricsMsg = await ReceiveSignalRMessageAsync(ws, cts.Token);
        Assert.Contains("MetricsUpdated", metricsMsg);

        fixtureProvider.PublishNextSpectrum();
        string spectrumMsg = await ReceiveSignalRMessageAsync(ws, cts.Token);
        Assert.Contains("SpectrumFrame", spectrumMsg);

        // Valid media command
        string reqId = Guid.NewGuid().ToString("D");
        await SendSignalRAsync(ws, new
        {
            type = 1,
            invocationId = "cmd-1",
            target = "ControlMedia",
            arguments = new object[] { new ControlMediaRequest(reqId, epoch, sessionId, MediaAction.Pause) }
        }, cts.Token);

        // Receive MediaUpdated + completion (order may vary)
        string msgA = await ReceiveSignalRMessageAsync(ws, cts.Token);
        string msgB = await ReceiveSignalRMessageAsync(ws, cts.Token);
        string completionMsg = msgA.Contains("\"invocationId\":\"cmd-1\"") ? msgA : msgB;
        Assert.Contains("\"status\":\"applied\"", completionMsg);

        // Replay same requestId + same args -> returns cached "applied"
        await SendSignalRAsync(ws, new
        {
            type = 1,
            invocationId = "cmd-2",
            target = "ControlMedia",
            arguments = new object[] { new ControlMediaRequest(reqId, epoch, sessionId, MediaAction.Pause) }
        }, cts.Token);
        string replayMsg = await ReceiveSignalRMessageAsync(ws, cts.Token);
        Assert.Contains("\"status\":\"applied\"", replayMsg);

        // Reuse same requestId with DIFFERENT action -> conflict
        await SendSignalRAsync(ws, new
        {
            type = 1,
            invocationId = "cmd-3",
            target = "ControlMedia",
            arguments = new object[] { new ControlMediaRequest(reqId, epoch, sessionId, MediaAction.Next) }
        }, cts.Token);
        string conflictMsg = await ReceiveSignalRMessageAsync(ws, cts.Token);
        Assert.Contains("\"status\":\"conflict\"", conflictMsg);

        // Invalid action -> invalidRequest
        await SendSignalRAsync(ws, new
        {
            type = 1,
            invocationId = "cmd-4",
            target = "ControlMedia",
            arguments = new object[] { new ControlMediaRequest(Guid.NewGuid().ToString("D"), epoch, sessionId, "shellExec") }
        }, cts.Token);
        string invalidMsg = await ReceiveSignalRMessageAsync(ws, cts.Token);
        Assert.Contains("\"status\":\"invalidRequest\"", invalidMsg);

        // Wrong epoch -> sessionChanged
        await SendSignalRAsync(ws, new
        {
            type = 1,
            invocationId = "cmd-5",
            target = "ControlMedia",
            arguments = new object[] { new ControlMediaRequest(Guid.NewGuid().ToString("D"), "old-epoch", sessionId, MediaAction.Play) }
        }, cts.Token);
        string staleEpochMsg = await ReceiveSignalRMessageAsync(ws, cts.Token);
        Assert.Contains("\"status\":\"sessionChanged\"", staleEpochMsg);
    }

    [Fact]
    public async Task UnauthenticatedRequestsBrowserOriginsOversizedPayloadsAndRateLimitsAreRejected()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var _ = host;
        using var __ = cert;
        using var cts = new CancellationTokenSource(TestTimeout);
        using var http = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());

        // Unauthenticated snapshot -> 401
        using (HttpResponseMessage res = await http.GetAsync("/api/v1/snapshot", cts.Token))
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        // Unauthenticated hub upgrade -> WebSocketException (401)
        await Assert.ThrowsAsync<WebSocketException>(() =>
            ConnectPinnedSignalRAsync(host.BaseUri!, cert.Sha256Base64Url, "not-a-valid-token", clock.GetUtcNow(), cts.Token));

        // Browser Origin header rejected -> 403
        using (var originReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/snapshot"))
        {
            originReq.Headers.Add("Origin", "http://127.0.0.1:4173");
            using HttpResponseMessage res = await http.SendAsync(originReq, cts.Token);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }

        // Oversized payload (> 4 KiB) -> 413 tooLarge
        ActiveInviteView invite = host.CreatePairingInvitation();
        PairingQrPayload qr = JsonSerializer.Deserialize<PairingQrPayload>(invite.QrPayloadJson, PulsarJson.Options)!;
        using (var bigReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairings")
        {
            Content = new StringContent(new string('x', 5000), Encoding.UTF8, "application/json")
        })
        {
            bigReq.Headers.Authorization = new AuthenticationHeaderValue("Pairing", qr.InviteSecret);
            bigReq.Headers.ConnectionClose = true;
            using HttpResponseMessage res = await http.SendAsync(bigReq, cts.Token);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, res.StatusCode);
            ApiProblemDetails? problem = JsonSerializer.Deserialize<ApiProblemDetails>(await res.Content.ReadAsStringAsync(cts.Token), PulsarJson.Options);
            Assert.Equal(ApiErrorCode.TooLarge, problem?.Code);
        }

        // Non-empty body on /api/v1/sessions -> 400 invalidRequest
        using (var nonEmptySession = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        })
        {
            using HttpResponseMessage res = await http.SendAsync(nonEmptySession, cts.Token);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        // 5 invalid auth failures -> 6th returns 429 rateLimited with Retry-After
        host.RateLimiter.Reset();
        for (int i = 0; i < 5; i++)
        {
            using var badAuth = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
            badAuth.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{Guid.NewGuid():D}.{CryptoHelpers.GenerateRandomBase64Url(32)}");
            using HttpResponseMessage res = await http.SendAsync(badAuth, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        using (var limited = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions"))
        {
            limited.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{Guid.NewGuid():D}.{CryptoHelpers.GenerateRandomBase64Url(32)}");
            using HttpResponseMessage res = await http.SendAsync(limited, cts.Token);
            Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
            Assert.True(res.Headers.RetryAfter is not null);
        }

        // Media command rate limit: > 5 commands/sec per device returns rateLimited
        host.RateLimiter.Reset();
        var (_, _, token) = await PairAndIssueTokenAsync(host, http, "Fast Tapper", cts.Token);
        using ClientWebSocket ws = await ConnectPinnedSignalRAsync(host.BaseUri!, cert.Sha256Base64Url, token, clock.GetUtcNow(), cts.Token);
        string epoch = host.DataProvider.Epoch;
        string sessionId = host.DataProvider.LatestMedia!.Data.SessionId!;

        bool sawRateLimited = false;
        for (int i = 0; i < 7; i++)
        {
            string invId = $"rate-{i}";
            await SendSignalRAsync(ws, new
            {
                type = 1,
                invocationId = invId,
                target = "ControlMedia",
                arguments = new object[] { new ControlMediaRequest(Guid.NewGuid().ToString("D"), epoch, sessionId, MediaAction.Play) }
            }, cts.Token);

            // Drain until our invocation completion arrives
            while (true)
            {
                string msg = await ReceiveSignalRMessageAsync(ws, cts.Token);
                if (msg.Contains($"\"invocationId\":\"{invId}\""))
                {
                    if (msg.Contains("\"status\":\"rateLimited\""))
                        sawRateLimited = true;
                    break;
                }
            }
        }

        Assert.True(sawRateLimited);
    }

    [Fact]
    public async Task RevocationImmediatelyClosesLiveStreamAndPersistsAcrossRestart()
    {
        var sharedGrants = new InMemoryDeviceGrantStore();
        var sharedIdentity = new InMemoryHostIdentityStore();
        var clock = new ManualTimeProvider();

        (PulsarServerHost host1, TlsCertificateBundle cert1, _) = await StartTestHostAsync(sharedGrants, sharedIdentity, clock);
        string deviceId;
        string deviceSecret;
        string token;

        await using (host1)
        using (cert1)
        {
            using var cts = new CancellationTokenSource(TestTimeout);
            using var http = CreatePinnedHttpClient(host1.BaseUri!, cert1.Sha256Base64Url, clock.GetUtcNow());

            (deviceId, deviceSecret, token) = await PairAndIssueTokenAsync(host1, http, "Revocable Phone", cts.Token);
            using ClientWebSocket ws = await ConnectPinnedSignalRAsync(host1.BaseUri!, cert1.Sha256Base64Url, token, clock.GetUtcNow(), cts.Token);

            // Subscribe
            await SendSignalRAsync(ws, new { type = 1, invocationId = "s1", target = "Subscribe", arguments = new object[] { new SubscribeRequest(false) } }, cts.Token);
            _ = await ReceiveSignalRMessageAsync(ws, cts.Token);

            // Revoke live device and verify stream terminates quickly (< 1s)
            DateTimeOffset beforeRevoke = DateTimeOffset.UtcNow;
            Assert.True(host1.Security.RevokeDevice(deviceId));

            using var abortWait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await WaitForServerCloseAsync(ws, abortWait.Token);
            Assert.True((DateTimeOffset.UtcNow - beforeRevoke) < TimeSpan.FromSeconds(1));
            Assert.NotEqual(WebSocketState.Open, ws.State);

            // Existing bearer token rejected
            using var snapReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/snapshot");
            snapReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage snapRes = await http.SendAsync(snapReq, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, snapRes.StatusCode);

            // Cannot mint a new session
            using var sessReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
            sessReq.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{deviceSecret}");
            using HttpResponseMessage sessRes = await http.SendAsync(sessReq, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, sessRes.StatusCode);
        }

        // Restart host with persisted grant store: revocation MUST survive restart
        (PulsarServerHost host2, TlsCertificateBundle cert2, _) = await StartTestHostAsync(sharedGrants, sharedIdentity, clock);
        await using (host2)
        using (cert2)
        {
            using var cts = new CancellationTokenSource(TestTimeout);
            using var http2 = CreatePinnedHttpClient(host2.BaseUri!, cert2.Sha256Base64Url, clock.GetUtcNow());

            using var sessReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
            sessReq.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{deviceSecret}");
            using HttpResponseMessage sessRes = await http2.SendAsync(sessReq, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, sessRes.StatusCode);
        }
    }

    [Fact]
    public async Task SessionExpiryClosesIdleConnectionAndRestartRetainsApprovedGrantsForRecovery()
    {
        var sharedGrants = new InMemoryDeviceGrantStore();
        var sharedIdentity = new InMemoryHostIdentityStore();
        var clock = new ManualTimeProvider();

        string deviceId;
        string deviceSecret;
        string epoch1;

        (PulsarServerHost host1, TlsCertificateBundle cert1, _) = await StartTestHostAsync(sharedGrants, sharedIdentity, clock);
        await using (host1)
        using (cert1)
        {
            using var cts = new CancellationTokenSource(TestTimeout);
            using var http = CreatePinnedHttpClient(host1.BaseUri!, cert1.Sha256Base64Url, clock.GetUtcNow());

            epoch1 = host1.DataProvider.Epoch;
            (deviceId, deviceSecret, string token1) = await PairAndIssueTokenAsync(host1, http, "Recoverable Phone", cts.Token);
            using ClientWebSocket ws = await ConnectPinnedSignalRAsync(host1.BaseUri!, cert1.Sha256Base64Url, token1, clock.GetUtcNow(), cts.Token);
            await SendSignalRAsync(ws, new { type = 1, invocationId = "sub-idle", target = "Subscribe", arguments = new object[] { new SubscribeRequest(false) } }, cts.Token);
            _ = await ReceiveSignalRMessageAsync(ws, cts.Token);

            // Advance clock past 5-minute access ticket lifetime and trigger sweep
            clock.Advance(TimeSpan.FromMinutes(5).Add(TimeSpan.FromSeconds(1)));
            host1.Security.SweepExpiredSessions();

            using var closeWait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await WaitForServerCloseAsync(ws, closeWait.Token);
            Assert.NotEqual(WebSocketState.Open, ws.State);

            // Expired token rejected on HTTP
            using var expiredSnap = new HttpRequestMessage(HttpMethod.Get, "/api/v1/snapshot");
            expiredSnap.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token1);
            using HttpResponseMessage expiredRes = await http.SendAsync(expiredSnap, cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, expiredRes.StatusCode);
        }

        // Restart host: approved grant survives restart, client renews ticket and reconnects with a new epoch
        (PulsarServerHost host2, TlsCertificateBundle cert2, _) = await StartTestHostAsync(sharedGrants, sharedIdentity, clock);
        await using (host2)
        using (cert2)
        {
            using var cts = new CancellationTokenSource(TestTimeout);
            using var http2 = CreatePinnedHttpClient(host2.BaseUri!, cert2.Sha256Base64Url, clock.GetUtcNow());

            using var renewReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
            renewReq.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{deviceSecret}");
            using HttpResponseMessage renewRes = await http2.SendAsync(renewReq, cts.Token);
            Assert.Equal(HttpStatusCode.OK, renewRes.StatusCode);
            SessionTokenResponse? token2 = JsonSerializer.Deserialize<SessionTokenResponse>(
                await renewRes.Content.ReadAsStringAsync(cts.Token), PulsarJson.Options);
            Assert.NotNull(token2);

            using ClientWebSocket ws2 = await ConnectPinnedSignalRAsync(
                host2.BaseUri!, cert2.Sha256Base64Url, token2.AccessToken, clock.GetUtcNow(), cts.Token);
            await SendSignalRAsync(ws2, new { type = 1, invocationId = "rec-1", target = "Subscribe", arguments = new object[] { new SubscribeRequest(false) } }, cts.Token);
            string subRaw = await ReceiveSignalRMessageAsync(ws2, cts.Token);
            using JsonDocument doc = JsonDocument.Parse(subRaw);
            string epoch2 = doc.RootElement.GetProperty("result").GetProperty("epoch").GetString()!;
            Assert.NotEqual(epoch1, epoch2);
        }
    }

    [Fact]
    public async Task TwoPhonesPairIndependentlyAndRevokingOneKeepsTheOtherLive()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var hostDispose = host;
        using var certDispose = cert;
        using var cts = new CancellationTokenSource(TestTimeout);
        using var http = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());

        var (device1, _, token1) = await PairAndIssueTokenAsync(host, http, "Phone A", cts.Token);
        var (_, _, token2) = await PairAndIssueTokenAsync(host, http, "Phone B", cts.Token);

        using ClientWebSocket ws1 = await ConnectPinnedSignalRAsync(host.BaseUri!, cert.Sha256Base64Url, token1, clock.GetUtcNow(), cts.Token);
        using ClientWebSocket ws2 = await ConnectPinnedSignalRAsync(host.BaseUri!, cert.Sha256Base64Url, token2, clock.GetUtcNow(), cts.Token);

        await SendSignalRAsync(ws1, new { type = 1, invocationId = "a1", target = "Subscribe", arguments = new object[] { new SubscribeRequest(false) } }, cts.Token);
        _ = await ReceiveSignalRMessageAsync(ws1, cts.Token);
        await SendSignalRAsync(ws2, new { type = 1, invocationId = "b1", target = "Subscribe", arguments = new object[] { new SubscribeRequest(false) } }, cts.Token);
        _ = await ReceiveSignalRMessageAsync(ws2, cts.Token);

        // Revoke Phone A only
        Assert.True(host.Security.RevokeDevice(device1));
        using var closeWait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await WaitForServerCloseAsync(ws1, closeWait.Token);
        Assert.NotEqual(WebSocketState.Open, ws1.State);

        // Phone B remains live and receives metrics
        Assert.Equal(WebSocketState.Open, ws2.State);
        ((DeterministicFixtureProvider)host.DataProvider).PublishNextMetrics();
        string msgB = await ReceiveSignalRMessageAsync(ws2, cts.Token);
        Assert.Contains("MetricsUpdated", msgB);
    }

    [Fact]
    public async Task HostIdentityResetInvalidatesAllGrantsTicketsAndConnections()
    {
        (PulsarServerHost host, TlsCertificateBundle cert, ManualTimeProvider clock) = await StartTestHostAsync();
        await using var hostDispose = host;
        using var certDispose = cert;
        using var cts = new CancellationTokenSource(TestTimeout);
        using var http = CreatePinnedHttpClient(host.BaseUri!, cert.Sha256Base64Url, clock.GetUtcNow());

        string oldHostId = host.Security.HostId;
        var (deviceId, deviceSecret, token) = await PairAndIssueTokenAsync(host, http, "Phone Reset", cts.Token);
        using ClientWebSocket ws = await ConnectPinnedSignalRAsync(host.BaseUri!, cert.Sha256Base64Url, token, clock.GetUtcNow(), cts.Token);
        await SendSignalRAsync(ws, new { type = 1, invocationId = "r1", target = "Subscribe", arguments = new object[] { new SubscribeRequest(false) } }, cts.Token);
        _ = await ReceiveSignalRMessageAsync(ws, cts.Token);

        string newHostId = host.Security.ResetHostIdentity();
        Assert.NotEqual(oldHostId, newHostId);

        using var closeWait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await WaitForServerCloseAsync(ws, closeWait.Token);
        Assert.NotEqual(WebSocketState.Open, ws.State);

        using var sessReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions");
        sessReq.Headers.Authorization = new AuthenticationHeaderValue("Device", $"{deviceId}.{deviceSecret}");
        using HttpResponseMessage sessRes = await http.SendAsync(sessReq, cts.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, sessRes.StatusCode);
    }
}
