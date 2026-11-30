using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Pulsar.Core;

namespace Pulsar.Server;

public sealed class StreamBroadcaster : IHostedService, IDisposable
{
    private readonly IPulsarDataProvider _provider;
    private readonly ConnectionRegistry _connections;
    private readonly DeviceSecurityService _security;
    private readonly IHubContext<DashboardHub> _hubContext;
    private readonly Channel<StreamEnvelope<SpectrumFrameData>> _spectrumChannel =
        Channel.CreateBounded<StreamEnvelope<SpectrumFrameData>>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

    private CancellationTokenSource? _cts;
    private Task? _spectrumTask;
    private Task? _expirySweepTask;

    public StreamBroadcaster(
        IPulsarDataProvider provider,
        ConnectionRegistry connections,
        DeviceSecurityService security,
        IHubContext<DashboardHub> hubContext)
    {
        _provider = provider;
        _connections = connections;
        _security = security;
        _hubContext = hubContext;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = new CancellationTokenSource();
        _provider.MetricsPublished += OnMetricsPublished;
        _provider.MediaPublished += OnMediaPublished;
        _provider.SpectrumPublished += OnSpectrumPublished;

        _spectrumTask = Task.Run(() => RunSpectrumPumpAsync(_cts.Token), CancellationToken.None);
        _expirySweepTask = Task.Run(() => RunExpirySweepAsync(_cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _provider.MetricsPublished -= OnMetricsPublished;
        _provider.MediaPublished -= OnMediaPublished;
        _provider.SpectrumPublished -= OnSpectrumPublished;

        _spectrumChannel.Writer.TryComplete();
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        if (_spectrumTask is not null)
        {
            try { await _spectrumTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        if (_expirySweepTask is not null)
        {
            try { await _expirySweepTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    private void OnMetricsPublished(StreamEnvelope<MetricsData> envelope)
    {
        IReadOnlyList<string> ids = _connections.GetSubscribedConnectionIds(spectrumOnly: false);
        if (ids.Count == 0)
            return;

        _ = SendToConnectionsAsync(ids, "MetricsUpdated", envelope);
    }

    private void OnMediaPublished(StreamEnvelope<MediaData> envelope)
    {
        IReadOnlyList<string> ids = _connections.GetSubscribedConnectionIds(spectrumOnly: false);
        if (ids.Count == 0)
            return;

        _ = SendToConnectionsAsync(ids, "MediaUpdated", envelope);
    }

    private void OnSpectrumPublished(StreamEnvelope<SpectrumFrameData> envelope)
    {
        _spectrumChannel.Writer.TryWrite(envelope);
    }

    private async Task RunSpectrumPumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (StreamEnvelope<SpectrumFrameData> frame in _spectrumChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                IReadOnlyList<string> ids = _connections.GetSubscribedConnectionIds(spectrumOnly: true);
                if (ids.Count == 0)
                    continue;

                await SendToConnectionsAsync(ids, "SpectrumFrame", frame).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunExpirySweepAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                _security.SweepExpiredSessions(hasSpectrum => _provider.SetSpectrumInterest(hasSpectrum));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SendToConnectionsAsync<T>(IReadOnlyList<string> connectionIds, string method, T payload)
    {
        try
        {
            await _hubContext.Clients.Clients(connectionIds)
                .SendAsync(method, payload, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch
        {
            // Disconnected clients are cleaned up by SignalR OnDisconnectedAsync.
        }
    }

    public void Dispose()
    {
        _cts?.Dispose();
    }
}
