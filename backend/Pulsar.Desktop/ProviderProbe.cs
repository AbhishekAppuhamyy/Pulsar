using LibreHardwareMonitor.Hardware;
using NAudio.CoreAudioApi;
using Windows.Media.Control;

namespace Pulsar.Desktop;

internal static class ProviderProbe
{
    public static async Task<string> ReadAsync()
    {
        var lines = new List<string>();
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var sessions = manager.GetSessions();
            lines.Add($"GSMTC sessions: {sessions.Count}");
            foreach (var session in sessions)
                lines.Add($"  {session.SourceAppUserModelId} ({session.GetPlaybackInfo().PlaybackStatus})");
        }
        catch (Exception error) { lines.Add($"GSMTC unavailable: {error.Message}"); }

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            lines.Add($"Render endpoint: {device.FriendlyName}");
            using var audioClient = device.CreateAudioClient();
            lines.Add($"Mix format: {audioClient.MixFormat}");
            using var capture = new NAudio.Wave.WasapiRecorderBuilder()
                .WithDevice(device)
                .WithLoopbackCapture()
                .Build();
            int callbacks = 0;
            capture.DataAvailable += (_, _, _, _) => Interlocked.Increment(ref callbacks);
            capture.StartRecording();
            await Task.Delay(TimeSpan.FromSeconds(1));
            capture.StopRecording();
            lines.Add($"Loopback callbacks in one second: {Volatile.Read(ref callbacks)}");
        }
        catch (Exception error) { lines.Add($"Audio unavailable: {error.Message}"); }

        var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true };
        try
        {
            computer.Open();
            lines.Add($"Hardware devices: {computer.Hardware.Count}");
            foreach (var hardware in computer.Hardware)
            {
                hardware.Update();
                lines.Add(hardware.Name);
                foreach (var sensor in hardware.Sensors.Where(s => s.SensorType is SensorType.Load or SensorType.Temperature))
                    lines.Add($"  {sensor.SensorType} / {sensor.Name}: {sensor.Value?.ToString("F1") ?? "unavailable"}");
            }
        }
        catch (Exception error) { lines.Add($"Sensors unavailable: {error.Message}"); }
        finally { computer.Close(); }
        return string.Join(Environment.NewLine, lines);
    }
}
