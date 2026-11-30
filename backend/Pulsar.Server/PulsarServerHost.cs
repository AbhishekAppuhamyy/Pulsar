using System.Net;
using System.Security.Authentication;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pulsar.Core;

namespace Pulsar.Server;

public sealed record PulsarHostOptions(
    IPAddress BindAddress,
    int Port,
    int SubnetPrefixLength,
    TlsCertificateBundle Certificate,
    bool EnableFixtureTicker = false,
    bool ClearDefaultLogging = false);

public sealed class PulsarServerHost : IAsyncDisposable
{
    private readonly Lock _lifecycleGate = new();
    private readonly IDeviceGrantStore _grantStore;
    private readonly IHostIdentityStore _hostIdentityStore;
    private readonly IPulsarDataProvider _dataProvider;
    private readonly TimeProvider _timeProvider;

    private WebApplication? _app;
    private TlsCertificateBundle? _certificate;
    private CancellationTokenSource? _fixtureTickerCts;
    private Task? _fixtureMetricsTask;
    private Task? _fixtureSpectrumTask;
    private IPAddress? _boundAddress;
    private int _boundPort;

    public PulsarServerHost(
        IDeviceGrantStore? grantStore = null,
        IHostIdentityStore? hostIdentityStore = null,
        IPulsarDataProvider? dataProvider = null,
        TimeProvider? timeProvider = null)
    {
        _grantStore = grantStore ?? new InMemoryDeviceGrantStore();
        _hostIdentityStore = hostIdentityStore ?? new InMemoryHostIdentityStore();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _dataProvider = dataProvider ?? new DeterministicFixtureProvider(_timeProvider);
        Connections = new ConnectionRegistry();
        RateLimiter = new PulsarRateLimiter(_timeProvider);
        Security = new DeviceSecurityService(_grantStore, _hostIdentityStore, Connections, _timeProvider);
        CommandCoordinator = new MediaCommandCoordinator(_dataProvider, RateLimiter, _timeProvider);
    }

    public ConnectionRegistry Connections { get; }
    public PulsarRateLimiter RateLimiter { get; }
    public DeviceSecurityService Security { get; }
    public MediaCommandCoordinator CommandCoordinator { get; }
    public IPulsarDataProvider DataProvider => _dataProvider;

    public bool IsRunning
    {
        get { lock (_lifecycleGate) return _app is not null; }
    }

    public IPAddress? BoundAddress
    {
        get { lock (_lifecycleGate) return _boundAddress; }
    }

    public int BoundPort
    {
        get { lock (_lifecycleGate) return _boundPort; }
    }

    public Uri? BaseUri
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _boundAddress is not null && _boundPort > 0
                    ? new Uri($"https://{_boundAddress}:{_boundPort}")
                    : null;
            }
        }
    }

    public string? CertificateSha256Base64Url
    {
        get { lock (_lifecycleGate) return _certificate?.Sha256Base64Url; }
    }

    public DateTimeOffset? CertificateExpiresAt
    {
        get { lock (_lifecycleGate) return _certificate?.ExpiresAt; }
    }

    public async Task StartAsync(PulsarHostOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.BindAddress);
        ArgumentNullException.ThrowIfNull(options.Certificate);

        if (!IPAddress.IsLoopback(options.BindAddress) && !CryptoHelpers.IsPrivateRfc1918IPv4(options.BindAddress))
        {
            throw new InvalidOperationException("Pulsar may bind only to a private RFC 1918 IPv4 address or loopback.");
        }

        lock (_lifecycleGate)
        {
            if (_app is not null)
                throw new InvalidOperationException("Pulsar server is already running.");
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        if (options.ClearDefaultLogging)
        {
            builder.Logging.ClearProviders();
        }
        else
        {
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
        }

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = ProtocolConstants.MaxRequestBodyBytes;
            kestrel.Listen(options.BindAddress, options.Port, listen =>
            {
                listen.UseHttps(options.Certificate.Certificate, https =>
                {
                    https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                });
            });
        });

        builder.Services.AddSingleton(_timeProvider);
        builder.Services.AddSingleton(_grantStore);
        builder.Services.AddSingleton(_hostIdentityStore);
        builder.Services.AddSingleton(_dataProvider);
        builder.Services.AddSingleton(Connections);
        builder.Services.AddSingleton(RateLimiter);
        builder.Services.AddSingleton(Security);
        builder.Services.AddSingleton(CommandCoordinator);
        builder.Services.AddPulsarServer();

        WebApplication app = builder.Build();
        ConfigurePipeline(app, options);

        await app.StartAsync(cancellationToken).ConfigureAwait(false);

        Uri bound = new(app.Urls.Single());
        lock (_lifecycleGate)
        {
            _app = app;
            _certificate = options.Certificate;
            _boundAddress = options.BindAddress;
            _boundPort = bound.Port;
        }

        if (options.EnableFixtureTicker && _dataProvider is DeterministicFixtureProvider fixtureProvider)
        {
            StartFixtureTickers(fixtureProvider);
        }
    }

    public ActiveInviteView CreatePairingInvitation()
    {
        IPAddress? address;
        int port;
        string? certSha256;
        lock (_lifecycleGate)
        {
            if (_app is null || _boundAddress is null || _certificate is null)
                throw new InvalidOperationException("Server must be running to create a pairing invitation.");

            address = _boundAddress;
            port = _boundPort;
            certSha256 = _certificate.Sha256Base64Url;
        }

        return Security.CreateInvitation(address.ToString(), port, certSha256);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        WebApplication? app;
        CancellationTokenSource? tickerCts;
        Task? metricsTask;
        Task? spectrumTask;

        lock (_lifecycleGate)
        {
            app = _app;
            _app = null;
            _boundAddress = null;
            _boundPort = 0;
            tickerCts = _fixtureTickerCts;
            _fixtureTickerCts = null;
            metricsTask = _fixtureMetricsTask;
            _fixtureMetricsTask = null;
            spectrumTask = _fixtureSpectrumTask;
            _fixtureSpectrumTask = null;
        }

        if (tickerCts is not null)
        {
            await tickerCts.CancelAsync().ConfigureAwait(false);
            if (metricsTask is not null)
            {
                try { await metricsTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            if (spectrumTask is not null)
            {
                try { await spectrumTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }

            tickerCts.Dispose();
        }

        foreach (Action abort in Connections.RemoveAllConnections())
        {
            try { abort(); }
            catch { }
        }

        _dataProvider.SetSpectrumInterest(false);

        if (app is not null)
        {
            await app.StopAsync(cancellationToken).ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        CommandCoordinator.Dispose();
    }

    private void StartFixtureTickers(DeterministicFixtureProvider fixtureProvider)
    {
        var cts = new CancellationTokenSource();
        _fixtureTickerCts = cts;
        _fixtureMetricsTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    fixtureProvider.PublishNextMetrics();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);

        _fixtureSpectrumTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(40));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    if (fixtureProvider.HasSpectrumSubscribers)
                    {
                        fixtureProvider.PublishNextSpectrum();
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private void ConfigurePipeline(WebApplication app, PulsarHostOptions options)
    {
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";

            if (!IsAllowedRemoteAddress(context.Connection.RemoteIpAddress, options))
            {
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden, "Forbidden", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
                return;
            }

            // Reject browser-origin requests and upgrades (no wildcard CORS, native client only).
            if (context.Request.Headers.ContainsKey("Origin"))
            {
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden, "Origin Not Allowed", ApiErrorCode.InvalidRequest).ConfigureAwait(false);
                return;
            }

            if (context.Request.ContentLength > ProtocolConstants.MaxRequestBodyBytes)
            {
                await WriteProblemAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ApiErrorCode.TooLarge).ConfigureAwait(false);
                return;
            }

            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                if (!context.Response.HasStarted)
                {
                    await WriteProblemAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ApiErrorCode.TooLarge).ConfigureAwait(false);
                }
            }
        });

        // Authenticate every request targeting /hubs/v1/dashboard (including negotiate and WS upgrade).
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/hubs/v1/dashboard", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryExtractBearerToken(context.Request.Headers.Authorization, out string token)
                    || !Security.TryValidateAccessToken(token, out AuthenticatedSession? session)
                    || session is null)
                {
                    await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
                    return;
                }

                context.Items[DashboardHub.SessionContextKey] = session;
            }

            await next(context).ConfigureAwait(false);
        });

        app.MapPost("/api/v1/pairings", HandlePairingAsync);
        app.MapPost("/api/v1/sessions", HandleSessionAsync);
        app.MapGet("/api/v1/snapshot", HandleSnapshotAsync);

        app.MapHub<DashboardHub>("/hubs/v1/dashboard", hubOptions =>
        {
            hubOptions.Transports = HttpTransportType.WebSockets;
        });
    }

    private async Task HandlePairingAsync(HttpContext context)
    {
        string sourceKey = GetSourceKey(context);
        if (RateLimiter.IsAuthRateLimited(sourceKey, out int retryAfter))
        {
            context.Response.Headers.RetryAfter = retryAfter.ToString();
            await WriteProblemAsync(context, StatusCodes.Status429TooManyRequests, "Too Many Requests", ApiErrorCode.RateLimited).ConfigureAwait(false);
            return;
        }

        if (!TryExtractSchemeValue(context.Request.Headers.Authorization, "Pairing", out string inviteSecret))
        {
            RateLimiter.RecordAuthFailure(sourceKey);
            await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
            return;
        }

        (bool readOk, bool tooLarge, byte[] body) = await ReadBoundedBodyAsync(context.Request, context.RequestAborted).ConfigureAwait(false);
        if (tooLarge)
        {
            await WriteProblemAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ApiErrorCode.TooLarge).ConfigureAwait(false);
            return;
        }

        if (!readOk || body.Length == 0)
        {
            await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "Invalid Request", ApiErrorCode.InvalidRequest).ConfigureAwait(false);
            return;
        }

        PairingClaimRequest? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PairingClaimRequest>(body, PulsarJson.Options);
        }
        catch (JsonException)
        {
            await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "Invalid Request", ApiErrorCode.InvalidRequest).ConfigureAwait(false);
            return;
        }

        PairingClaimOutcome outcome = Security.ClaimPairing(inviteSecret, payload);
        switch (outcome.Kind)
        {
            case PairingClaimOutcomeKind.Pending:
                await WriteJsonAsync(context, StatusCodes.Status202Accepted, outcome.Response!).ConfigureAwait(false);
                return;
            case PairingClaimOutcomeKind.InvalidCredential:
                RateLimiter.RecordAuthFailure(sourceKey);
                await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
                return;
            case PairingClaimOutcomeKind.DeviceIdInUse:
                await WriteProblemAsync(context, StatusCodes.Status409Conflict, "Device ID In Use", ApiErrorCode.DeviceIdInUse).ConfigureAwait(false);
                return;
            default:
                await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "Invalid Request", ApiErrorCode.InvalidRequest).ConfigureAwait(false);
                return;
        }
    }

    private async Task HandleSessionAsync(HttpContext context)
    {
        string sourceKey = GetSourceKey(context);
        if (RateLimiter.IsAuthRateLimited(sourceKey, out int retryAfter))
        {
            context.Response.Headers.RetryAfter = retryAfter.ToString();
            await WriteProblemAsync(context, StatusCodes.Status429TooManyRequests, "Too Many Requests", ApiErrorCode.RateLimited).ConfigureAwait(false);
            return;
        }

        (bool readOk, bool tooLarge, byte[] body) = await ReadBoundedBodyAsync(context.Request, context.RequestAborted).ConfigureAwait(false);
        if (tooLarge)
        {
            await WriteProblemAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ApiErrorCode.TooLarge).ConfigureAwait(false);
            return;
        }

        if (!readOk || body.Length > 0)
        {
            await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "Invalid Request", ApiErrorCode.InvalidRequest).ConfigureAwait(false);
            return;
        }

        if (!TryExtractSchemeValue(context.Request.Headers.Authorization, "Device", out string deviceCredential))
        {
            RateLimiter.RecordAuthFailure(sourceKey);
            await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
            return;
        }

        int dotIndex = deviceCredential.IndexOf('.');
        if (dotIndex <= 0 || dotIndex == deviceCredential.Length - 1 || deviceCredential.IndexOf('.', dotIndex + 1) >= 0)
        {
            RateLimiter.RecordAuthFailure(sourceKey);
            await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
            return;
        }

        string deviceId = deviceCredential[..dotIndex];
        string deviceSecret = deviceCredential[(dotIndex + 1)..];

        SessionIssueOutcome outcome = Security.IssueSession(deviceId, deviceSecret);
        switch (outcome.Kind)
        {
            case SessionIssueOutcomeKind.Issued:
                await WriteJsonAsync(context, StatusCodes.Status200OK, outcome.TokenResponse!).ConfigureAwait(false);
                return;
            case SessionIssueOutcomeKind.Pending:
                await WriteJsonAsync(context, StatusCodes.Status202Accepted, outcome.PendingResponse!).ConfigureAwait(false);
                return;
            default:
                RateLimiter.RecordAuthFailure(sourceKey);
                await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
                return;
        }
    }

    private async Task HandleSnapshotAsync(HttpContext context)
    {
        if (!TryExtractBearerToken(context.Request.Headers.Authorization, out string token)
            || !Security.TryValidateAccessToken(token, out _))
        {
            await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized", ApiErrorCode.InvalidCredential).ConfigureAwait(false);
            return;
        }

        Snapshot snapshot = _dataProvider.GetSnapshot();
        await WriteJsonAsync(context, StatusCodes.Status200OK, snapshot).ConfigureAwait(false);
    }

    private static bool IsAllowedRemoteAddress(IPAddress? remoteAddress, PulsarHostOptions options)
    {
        if (remoteAddress is null)
            return false;

        if (remoteAddress.IsIPv4MappedToIPv6)
            remoteAddress = remoteAddress.MapToIPv4();

        if (IPAddress.IsLoopback(options.BindAddress))
            return IPAddress.IsLoopback(remoteAddress);

        return CryptoHelpers.IsInSameIPv4Subnet(remoteAddress, options.BindAddress, options.SubnetPrefixLength);
    }

    private static string GetSourceKey(HttpContext context)
    {
        IPAddress? remote = context.Connection.RemoteIpAddress;
        if (remote is null)
            return "unknown";
        if (remote.IsIPv4MappedToIPv6)
            remote = remote.MapToIPv4();
        return remote.ToString();
    }

    private static bool TryExtractBearerToken(Microsoft.Extensions.Primitives.StringValues headerValues, out string token)
    {
        return TryExtractSchemeValue(headerValues, "Bearer", out token);
    }

    private static bool TryExtractSchemeValue(
        Microsoft.Extensions.Primitives.StringValues headerValues,
        string scheme,
        out string value)
    {
        value = string.Empty;
        if (headerValues.Count != 1)
            return false;

        string? header = headerValues[0];
        if (string.IsNullOrWhiteSpace(header))
            return false;

        string prefix = scheme + " ";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        string token = header[prefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(token))
            return false;

        value = token;
        return true;
    }

    private static async Task<(bool Ok, bool TooLarge, byte[] Body)> ReadBoundedBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength > ProtocolConstants.MaxRequestBodyBytes)
            return (false, true, Array.Empty<byte>());

        using var ms = new MemoryStream();
        byte[] buffer = new byte[1024];
        int total = 0;

        while (true)
        {
            int read = await request.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;

            total += read;
            if (total > ProtocolConstants.MaxRequestBodyBytes)
                return (false, true, Array.Empty<byte>());

            ms.Write(buffer, 0, read);
        }

        return (true, false, ms.ToArray());
    }

    private static Task WriteJsonAsync<T>(HttpContext context, int statusCode, T payload)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        return JsonSerializer.SerializeAsync(context.Response.Body, payload, PulsarJson.Options, context.RequestAborted);
    }

    private static Task WriteProblemAsync(HttpContext context, int statusCode, string title, string code)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json; charset=utf-8";
        var problem = new ApiProblemDetails(statusCode, title, code);
        return JsonSerializer.SerializeAsync(context.Response.Body, problem, PulsarJson.Options, context.RequestAborted);
    }
}
