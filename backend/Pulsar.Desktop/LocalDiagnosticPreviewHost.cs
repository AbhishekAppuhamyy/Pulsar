using System.Buffers;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed class LocalDiagnosticPreviewHost : IAsyncDisposable
{
    public const int DefaultPort = 48722;
    public const string TokenHeaderName = "X-Pulsar-Preview-Token";

    private sealed record SelectGpuBody(string? GpuId);
    private sealed record SelectNetworkBody(string? AdapterId);
    private sealed record SelectMediaSessionBody(string? SessionId);

    private readonly Lock _gate = new();
    private readonly WindowsTelemetryProvider _telemetry;
    private readonly string _sessionToken;
    private WebApplication? _app;
    private Uri? _baseUri;

    public LocalDiagnosticPreviewHost(WindowsTelemetryProvider telemetry)
    {
        _telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
        _sessionToken = CryptoHelpers.GenerateRandomBase64Url(32);
    }

    public bool IsRunning
    {
        get { lock (_gate) return _app is not null; }
    }

    public Uri? BaseUri
    {
        get { lock (_gate) return _baseUri; }
    }

    public string? PreviewLaunchUrl
    {
        get
        {
            lock (_gate)
            {
                return _baseUri is null
                    ? null
                    : $"{_baseUri}#live-preview={_sessionToken}";
            }
        }
    }

    public static FrontendAssetResolution? ResolveFrontendAssets()
    {
        string? devDist = typeof(LocalDiagnosticPreviewHost).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "DiagnosticFrontendDist")?.Value;
        return FrontendAssetLocator.Resolve(AppContext.BaseDirectory, devDist);
    }

    public static string? LocateFrontendDistDirectory() =>
        ResolveFrontendAssets()?.DirectoryPath;

    public async Task<string> StartAsync(int preferredPort = DefaultPort, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_app is not null && _baseUri is not null)
                return $"{_baseUri}#live-preview={_sessionToken}";
        }

        string? distDir = LocateFrontendDistDirectory();
        if (distDir is null)
        {
            throw new DirectoryNotFoundException(
                "Could not locate frontend/dist/index.html. Run 'npm --prefix frontend run build' first.");
        }

        WebApplication app = await StartOnLoopbackAsync(distDir, preferredPort, cancellationToken).ConfigureAwait(false);
        Uri bound = new(app.Urls.Single());

        lock (_gate)
        {
            _app = app;
            _baseUri = bound;
        }

        return $"{bound}#live-preview={_sessionToken}";
    }

    private async Task<WebApplication> StartOnLoopbackAsync(
        string distDir,
        int preferredPort,
        CancellationToken cancellationToken)
    {
        try
        {
            return await BuildAndStartAsync(distDir, preferredPort, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException) when (preferredPort != 0)
        {
            return await BuildAndStartAsync(distDir, 0, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<WebApplication> BuildAndStartAsync(
        string distDir,
        int port,
        CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = ProtocolConstants.MaxRequestBodyBytes;
            // Strictly loopback-only: never reachable from LAN or external networks.
            kestrel.Listen(IPAddress.Loopback, port);
        });

        WebApplication app = builder.Build();

        app.Use(async (context, next) =>
        {
            IPAddress? remote = context.Connection.RemoteIpAddress;
            if (remote is null || !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (context.Request.Path.StartsWithSegments("/api/diagnostic", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers.CacheControl = "no-store";
                string? presented = context.Request.Headers[TokenHeaderName].FirstOrDefault();
                if (!CryptoHelpers.FixedTimeEqualsUtf8(presented, _sessionToken))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
            }

            await next(context).ConfigureAwait(false);
        });

        string? processorName = null;
        try
        {
            processorName = (Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null) as string)?.Trim();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Processor identification is optional on restricted hosts.
        }

        app.MapGet("/api/diagnostic/telemetry", async context =>
        {
            HardwareTelemetrySample? hw = _telemetry.LatestHardwareSample;
            MediaStateSnapshot mediaState = _telemetry.LatestMediaState;
            Snapshot snapshot = _telemetry.GetSnapshot();
            var payload = new
            {
                mode = "live",
                processorName,
                computerName = _telemetry.ComputerName,
                snapshot,
                availableGpus = hw?.AvailableGpus ?? Array.Empty<GpuAdapterInfo>(),
                selectedGpuId = hw?.SelectedGpuId,
                availableNetworkAdapters = hw?.AvailableNetworkAdapters ?? Array.Empty<NetworkAdapterInfo>(),
                selectedNetworkAdapterId = hw?.SelectedNetworkAdapterId,
                availableRamBytes = hw?.AvailableRamBytes,
                ramUsagePct = hw?.RamUsagePct,
                cpuTemperatureSource = hw?.CpuTemperatureSource ?? "Unavailable",
                availableMediaSessions = mediaState.AvailableSessions,
                selectedMediaSessionId = mediaState.SelectedSessionId
            };

            context.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(context.Response.Body, payload, PulsarJson.Options, context.RequestAborted)
                .ConfigureAwait(false);
        });

        app.MapPost("/api/diagnostic/media/session", async context =>
        {
            SelectMediaSessionBody? body = await JsonSerializer.DeserializeAsync<SelectMediaSessionBody>(
                context.Request.Body, PulsarJson.Options, context.RequestAborted).ConfigureAwait(false);
            _telemetry.SelectMediaSession(body?.SessionId);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        });

        app.MapPost("/api/diagnostic/media/control", async context =>
        {
            ControlMediaRequest? request = await JsonSerializer.DeserializeAsync<ControlMediaRequest>(
                context.Request.Body, PulsarJson.Options, context.RequestAborted).ConfigureAwait(false);
            if (request is null
                || string.IsNullOrWhiteSpace(request.RequestId)
                || string.IsNullOrWhiteSpace(request.Epoch)
                || string.IsNullOrWhiteSpace(request.SessionId)
                || !MediaAction.IsValid(request.Action))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await JsonSerializer.SerializeAsync(
                    context.Response.Body,
                    new ControlMediaResult(request?.RequestId ?? string.Empty, MediaCommandStatus.InvalidRequest),
                    PulsarJson.Options,
                    context.RequestAborted).ConfigureAwait(false);
                return;
            }

            string status = await _telemetry.ExecuteMediaCommandAsync(request, context.RequestAborted).ConfigureAwait(false);
            context.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(
                context.Response.Body,
                new ControlMediaResult(request.RequestId, status),
                PulsarJson.Options,
                context.RequestAborted).ConfigureAwait(false);
        });

        // Bounded latest-frame 25 Hz SSE audio stream for the loopback live preview (token-protected).
        app.MapGet("/api/diagnostic/audio", async context =>
        {
            context.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.Connection = "keep-alive";

            var channel = Channel.CreateBounded<StreamEnvelope<SpectrumFrameData>>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

            void OnFrame(StreamEnvelope<SpectrumFrameData> frame) => channel.Writer.TryWrite(frame);

            _telemetry.SpectrumPublished += OnFrame;
            _telemetry.AddDiagnosticAudioSubscriber();
            try
            {
                // Push latest frame immediately so UI initializes without waiting.
                channel.Writer.TryWrite(_telemetry.LatestSpectrum);

                var buffer = new ArrayBufferWriter<byte>(512);

                await foreach (StreamEnvelope<SpectrumFrameData> frame in channel.Reader.ReadAllAsync(context.RequestAborted).ConfigureAwait(false))
                {
                    buffer.Clear();
                    buffer.Write("data: "u8);
                    using (var writer = new Utf8JsonWriter(buffer))
                    {
                        JsonSerializer.Serialize(writer, frame, PulsarJson.Options);
                    }
                    buffer.Write("\n\n"u8);

                    await context.Response.Body.WriteAsync(buffer.WrittenMemory, context.RequestAborted).ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _telemetry.SpectrumPublished -= OnFrame;
                _telemetry.RemoveDiagnosticAudioSubscriber();
                channel.Writer.TryComplete();
            }
        });

        app.MapPost("/api/diagnostic/gpu", async context =>
        {
            SelectGpuBody? body = await JsonSerializer.DeserializeAsync<SelectGpuBody>(
                context.Request.Body, PulsarJson.Options, context.RequestAborted).ConfigureAwait(false);
            if (body is null || string.IsNullOrWhiteSpace(body.GpuId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            _telemetry.SelectGpu(body.GpuId);
            _telemetry.PublishHardwareSample();
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        });

        app.MapPost("/api/diagnostic/network", async context =>
        {
            SelectNetworkBody? body = await JsonSerializer.DeserializeAsync<SelectNetworkBody>(
                context.Request.Body, PulsarJson.Options, context.RequestAborted).ConfigureAwait(false);
            if (body is null || string.IsNullOrWhiteSpace(body.AdapterId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            _telemetry.SelectNetworkAdapter(body.AdapterId);
            _telemetry.PublishHardwareSample();
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        });

        var fileProvider = new PhysicalFileProvider(distDir);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = fileProvider,
            OnPrepareResponse = file =>
            {
                file.Context.Response.Headers.CacheControl = file.Context.Request.Path.StartsWithSegments("/assets")
                    ? "public, max-age=31536000, immutable"
                    : "no-store";
            }
        });

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        return app;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        WebApplication? app;
        lock (_gate)
        {
            app = _app;
            _app = null;
            _baseUri = null;
        }

        if (app is not null)
        {
            await app.StopAsync(cancellationToken).ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }
}
