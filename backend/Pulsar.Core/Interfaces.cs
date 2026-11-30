namespace Pulsar.Core;

public interface IPulsarDataProvider
{
    string Epoch { get; }
    string ComputerName { get; }

    StreamEnvelope<MetricsData>? LatestMetrics { get; }
    StreamEnvelope<MediaData>? LatestMedia { get; }
    StreamEnvelope<SpectrumFrameData> LatestSpectrum { get; }

    event Action<StreamEnvelope<MetricsData>>? MetricsPublished;
    event Action<StreamEnvelope<MediaData>>? MediaPublished;
    event Action<StreamEnvelope<SpectrumFrameData>>? SpectrumPublished;

    Snapshot GetSnapshot();
    void SetSpectrumInterest(bool hasSubscribers);
    Task<string> ExecuteMediaCommandAsync(ControlMediaRequest request, CancellationToken cancellationToken);
}

public interface IDeviceGrantStore
{
    IReadOnlyList<DeviceGrant> LoadAll();
    void SaveAll(IReadOnlyList<DeviceGrant> grants);
}

public interface IHostIdentityStore
{
    string GetOrCreateHostId();
    string ResetHostId();
}
