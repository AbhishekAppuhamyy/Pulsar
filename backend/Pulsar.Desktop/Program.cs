using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulsar.Core;
using Pulsar.Desktop.Services;
using Pulsar.Desktop.UI;
using Pulsar.Server;

namespace Pulsar.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--probe", var output])
        {
            using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(Task.Run(ProviderProbe.ReadAsync).GetAwaiter().GetResult());
            return 0;
        }

        if (args is ["--check-interfaces", var ifaceOutput])
        {
            using var stream = new FileStream(ifaceOutput, FileMode.Create, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            foreach (LanInterfaceCandidate candidate in WindowsNetworkInterfaceService.GetInterfaces())
            {
                writer.WriteLine(candidate.DisplayLabel);
            }

            return 0;
        }

        if (args is ["--audio-check", var audioSecArg, var audioOutput]
            && int.TryParse(audioSecArg, out int audioSeconds)
            && audioSeconds is >= 1 and <= 30)
        {
            string report = Task.Run(() => RunAudioCheckAsync(audioSeconds)).GetAwaiter().GetResult();
            File.WriteAllText(audioOutput, report, Encoding.UTF8);
            return 0;
        }

        if (args is ["--media-check", var mediaOutput])
        {
            string report = Task.Run(RunMediaCheckAsync).GetAwaiter().GetResult();
            File.WriteAllText(mediaOutput, report, Encoding.UTF8);
            return 0;
        }

        if (args is ["--live-preview"])
        {
            return Task.Run(RunLivePreviewCliAsync).GetAwaiter().GetResult();
        }

        if (args is ["--telemetry-check", var secondsArg, var telemetryOutput]
            && int.TryParse(secondsArg, out int seconds)
            && seconds is >= 1 and <= 60)
        {
            string report = Task.Run(() => RunTelemetryCheckAsync(seconds)).GetAwaiter().GetResult();
            File.WriteAllText(telemetryOutput, report, Encoding.UTF8);
            return 0;
        }

        if (args is ["--screenshot-ui", var shotDir])
        {
            return CaptureDesktopScreenshots(shotDir);
        }

        // Standard-user single-instance guard for the interactive GUI application.
        // CLI diagnostic modes above intentionally bypass this so developers can run checks independently.
        using SingleInstanceCoordinator singleInstance = SingleInstanceCoordinator.Acquire();
        if (!singleInstance.IsPrimaryInstance)
        {
            singleInstance.SignalExistingInstance();
            return 0;
        }

        bool startMinimizedArg = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        var grantStore = new DpapiDeviceGrantStore();
        var identityStore = new FileHostIdentityStore();
        var telemetryProvider = new WindowsTelemetryProvider();
        telemetryProvider.Start();

        var host = new PulsarServerHostWrapper(grantStore, identityStore, telemetryProvider);
        var certStore = new WindowsCertificateStore();
        var controller = new DesktopController(host.Host, certStore, telemetryProvider);

        try
        {
            bool startMinimized = startMinimizedArg || controller.Settings.StartMinimized;
            var app = new System.Windows.Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };
            var window = new MainShellWindow(controller, startMinimized);
            singleInstance.StartListening(() => window.Dispatcher.BeginInvoke(window.RestoreFromTray));
            return app.Run(window);
        }
        finally
        {
            controller.DisposeAsync().AsTask().GetAwaiter().GetResult();
            host.Dispose();
            telemetryProvider.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static int CaptureDesktopScreenshots(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var grantStore = new DpapiDeviceGrantStore();
        var identityStore = new FileHostIdentityStore();
        var telemetryProvider = new WindowsTelemetryProvider();
        telemetryProvider.Start();

        var host = new PulsarServerHostWrapper(grantStore, identityStore, telemetryProvider);
        var certStore = new WindowsCertificateStore();
        var controller = new DesktopController(host.Host, certStore, telemetryProvider);

        try
        {
            var app = new System.Windows.Application();
            var window = new MainShellWindow(controller, startMinimized: false);
            window.Loaded += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
                {
                    foreach (DesktopSection section in Enum.GetValues<DesktopSection>())
                    {
                        window.NavigateTo(section);
                        window.UpdateLayout();
                        var rtb = new RenderTargetBitmap(
                            (int)Math.Ceiling(window.ActualWidth),
                            (int)Math.Ceiling(window.ActualHeight),
                            96,
                            96,
                            PixelFormats.Pbgra32);
                        rtb.Render(window);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(rtb));
                        string file = Path.Combine(outputDir, $"desktop-{section.ToString().ToLowerInvariant()}.png");
                        using var fs = File.Create(file);
                        encoder.Save(fs);
                    }
                    window.ExplicitExit();
                });
            };
            return app.Run(window);
        }
        finally
        {
            controller.DisposeAsync().AsTask().GetAwaiter().GetResult();
            host.Dispose();
            telemetryProvider.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static async Task<string> RunAudioCheckAsync(int seconds)
    {
        var sb = new StringBuilder();
        using Process proc = Process.GetCurrentProcess();
        TimeSpan cpuStart = proc.TotalProcessorTime;
        var sw = Stopwatch.StartNew();

        await using var provider = new WindowsTelemetryProvider();
        int framesReceived = 0;
        int activeFrames = 0;
        int maxBandSeen = 0;
        StreamEnvelope<SpectrumFrameData>? lastEnvelope = null;

        provider.SpectrumPublished += env =>
        {
            Interlocked.Increment(ref framesReceived);
            if (env.Data.State == SpectrumState.Active)
                Interlocked.Increment(ref activeFrames);
            foreach (int b in env.Data.Bands)
            {
                if (b > maxBandSeen) maxBandSeen = b;
            }

            lastEnvelope = env;
        };

        provider.AddDiagnosticAudioSubscriber();
        await Task.Delay(TimeSpan.FromSeconds(seconds)).ConfigureAwait(false);
        AudioEndpointStatus status = provider.GetAudioStatus();
        provider.RemoveDiagnosticAudioSubscriber();

        proc.Refresh();
        double elapsedSec = sw.Elapsed.TotalSeconds;
        double cpuDeltaSec = (proc.TotalProcessorTime - cpuStart).TotalSeconds;
        double meanHostCpuPct = elapsedSec > 0 ? (cpuDeltaSec / (elapsedSec * Environment.ProcessorCount)) * 100.0 : 0.0;
        double privateMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
        double workingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);

        sb.AppendLine($"Endpoint: {status.EndpointName ?? "Unavailable"}");
        sb.AppendLine($"Format: {status.FormatDescription ?? "Unavailable"} ({status.SampleRate} Hz, {status.Channels} ch)");
        sb.AppendLine($"IsCapturing: {status.IsCapturing}");
        sb.AppendLine($"CallbacksReceived: {status.CallbacksReceived}");
        sb.AppendLine($"FramesIn{seconds}s: {framesReceived} ({framesReceived / Math.Max(0.1, elapsedSec):F1} Hz) | ActiveFrames: {activeFrames} | MaxBand: {maxBandSeen}");
        if (lastEnvelope is not null)
            sb.AppendLine($"LatestSpectrumEnvelope: {JsonSerializer.Serialize(lastEnvelope, PulsarJson.Options)}");
        sb.AppendLine($"ResourceFootprint: MeanHostCpu={meanHostCpuPct:F2}% PrivateMem={privateMb:F1} MiB WorkingSet={workingSetMb:F1} MiB");
        return sb.ToString();
    }

    private static async Task<string> RunMediaCheckAsync()
    {
        await using var provider = new WindowsTelemetryProvider();
        await provider.InitializeMediaAsync().ConfigureAwait(false);
        MediaStateSnapshot state = await provider.RefreshMediaAsync().ConfigureAwait(false);
        var sb = new StringBuilder();
        sb.AppendLine($"Availability: {state.Media.Availability}");
        sb.AppendLine($"SelectedSessionId: {state.SelectedSessionId ?? "none"}");
        sb.AppendLine($"SourceApp: {state.Media.SourceApp ?? "none"}");
        sb.AppendLine($"Title: {state.Media.Title ?? "none"}");
        sb.AppendLine($"Artist: {state.Media.Artist ?? "none"}");
        sb.AppendLine($"Album: {state.Media.Album ?? "none"}");
        sb.AppendLine($"Playback: {state.Media.Playback}");
        sb.AppendLine($"PositionMs: {state.Media.PositionMs?.ToString() ?? "null"} / DurationMs: {state.Media.DurationMs?.ToString() ?? "null"}");
        sb.AppendLine($"Capabilities: prev={state.Media.CanPrevious} play={state.Media.CanPlay} pause={state.Media.CanPause} next={state.Media.CanNext}");
        sb.AppendLine($"AvailableSessions ({state.AvailableSessions.Count}):");
        foreach (MediaSessionSummary s in state.AvailableSessions)
            sb.AppendLine($"  - [{s.SessionId}] {s.DisplayLabel}");
        sb.AppendLine($"LatestMediaEnvelope: {JsonSerializer.Serialize(provider.LatestMedia, PulsarJson.Options)}");
        return sb.ToString();
    }

    private static async Task<int> RunLivePreviewCliAsync()
    {
        await using var telemetry = new WindowsTelemetryProvider();
        telemetry.Start();
        await using var preview = new LocalDiagnosticPreviewHost(telemetry);
        string url = await preview.StartAsync().ConfigureAwait(false);

        Console.WriteLine($"Pulsar Live Graphical Preview (loopback-only): {url}");
        Console.WriteLine("Press Ctrl+C to stop.");

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
        }

        using var stopSignal = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopSignal.Set();
        };

        stopSignal.Wait();
        return 0;
    }

    private static async Task<string> RunTelemetryCheckAsync(int seconds)
    {
        var sb = new StringBuilder();
        using Process proc = Process.GetCurrentProcess();
        TimeSpan cpuStart = proc.TotalProcessorTime;
        var sw = Stopwatch.StartNew();

        await using var provider = new WindowsTelemetryProvider();
        sb.AppendLine($"ComputerName: {provider.ComputerName}");
        sb.AppendLine($"NvmlAvailable: {provider.IsNvmlAvailable}");

        HardwareTelemetrySample? last = null;
        for (int i = 0; i < seconds; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            last = provider.PublishHardwareSample();
            MetricsData m = last.Metrics;
            sb.AppendLine(
                $"Sample {i + 1}: CPU={Fmt(m.Cpu.UsagePct, "%")} Temp={Fmt(m.Cpu.TempC, "C")} | " +
                $"GPU={m.Gpu.Name ?? "none"} Load={Fmt(m.Gpu.UsagePct, "%")} Temp={Fmt(m.Gpu.TempC, "C")} | " +
                $"RAM={FmtBytes(m.Ram.UsedBytes)}/{FmtBytes(m.Ram.TotalBytes)} ({Fmt(last.RamUsagePct, "%")}, avail {FmtBytes(last.AvailableRamBytes)}) | " +
                $"NET={m.Network.AdapterName ?? "none"} RX={FmtRate(m.Network.RxBytesPerSec)} TX={FmtRate(m.Network.TxBytesPerSec)}");
        }

        if (last is not null)
        {
            sb.AppendLine($"DetectedGpus ({last.AvailableGpus.Count}):");
            foreach (GpuAdapterInfo gpu in last.AvailableGpus)
                sb.AppendLine($"  - [{gpu.Id}] {gpu.DisplayLabel}");

            sb.AppendLine($"DetectedNetworkAdapters ({last.AvailableNetworkAdapters.Count}):");
            foreach (NetworkAdapterInfo nic in last.AvailableNetworkAdapters)
                sb.AppendLine($"  - [{nic.Id}] {nic.Name}");

            sb.AppendLine($"CpuTemperatureSource: {last.CpuTemperatureSource}");
            sb.AppendLine($"Unavailable: {JsonSerializer.Serialize(last.Metrics.Unavailable, PulsarJson.Options)}");
            sb.AppendLine($"LatestEnvelope: {JsonSerializer.Serialize(provider.LatestMetrics, PulsarJson.Options)}");
        }

        proc.Refresh();
        double elapsedSec = sw.Elapsed.TotalSeconds;
        double cpuDeltaSec = (proc.TotalProcessorTime - cpuStart).TotalSeconds;
        double meanHostCpuPct = elapsedSec > 0 ? (cpuDeltaSec / (elapsedSec * Environment.ProcessorCount)) * 100.0 : 0.0;
        double privateMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
        double workingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);
        sb.AppendLine($"ResourceFootprint: MeanHostCpu={meanHostCpuPct:F2}% PrivateMem={privateMb:F1} MiB WorkingSet={workingSetMb:F1} MiB");

        return sb.ToString();
    }

    private static string Fmt(double? value, string unit) =>
        value.HasValue ? $"{value.Value:F1}{unit}" : "N/A";

    private static string FmtBytes(long? bytes) =>
        bytes.HasValue ? $"{bytes.Value / (1024.0 * 1024.0 * 1024.0):F2} GiB" : "N/A";

    private static string FmtRate(double? bytesPerSec)
    {
        if (!bytesPerSec.HasValue) return "N/A";
        double v = bytesPerSec.Value;
        if (v >= 1024 * 1024) return $"{v / (1024 * 1024):F2} MB/s";
        if (v >= 1024) return $"{v / 1024:F1} KB/s";
        return $"{v:F0} B/s";
    }

    private sealed class PulsarServerHostWrapper : IDisposable
    {
        public PulsarServerHostWrapper(
            IDeviceGrantStore grantStore,
            IHostIdentityStore identityStore,
            IPulsarDataProvider dataProvider)
        {
            Host = new PulsarServerHost(grantStore, identityStore, dataProvider);
        }

        public PulsarServerHost Host { get; }

        public void Dispose()
        {
            Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
