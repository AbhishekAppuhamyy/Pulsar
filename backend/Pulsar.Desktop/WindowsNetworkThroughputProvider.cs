using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed record NetworkThroughputSample(
    string? AdapterId,
    string? AdapterName,
    double? RxBytesPerSec,
    double? TxBytesPerSec,
    string? UnavailableReasonCode,
    IReadOnlyList<NetworkAdapterInfo> AvailableAdapters);

public sealed class WindowsNetworkThroughputProvider
{
    private readonly Lock _gate = new();
    private string? _preferredAdapterId;
    private string? _lastAdapterId;
    private long? _prevRxBytes;
    private long? _prevTxBytes;
    private long _prevTimestamp;

    public void SelectAdapter(string? adapterId)
    {
        lock (_gate)
        {
            if (!string.Equals(_preferredAdapterId, adapterId, StringComparison.Ordinal))
            {
                _preferredAdapterId = string.IsNullOrWhiteSpace(adapterId) ? null : adapterId;
                ResetBaselineLocked();
            }
        }
    }

    public void ResetBaseline()
    {
        lock (_gate)
        {
            ResetBaselineLocked();
        }
    }

    public NetworkThroughputSample Sample()
    {
        var physicalAdapters = new List<(NetworkInterface Nic, NetworkAdapterInfo Info, bool HasRfc1918)>();

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            if (LanInterfacePolicy.IsExcludedAdapter(nic.Name, nic.Description, nic.NetworkInterfaceType))
                continue;

            bool hasIpv4 = false;
            bool hasRfc1918 = false;
            try
            {
                foreach (UnicastIPAddressInformation unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        hasIpv4 = true;
                        if (CryptoHelpers.IsPrivateRfc1918IPv4(unicast.Address))
                            hasRfc1918 = true;
                    }
                }
            }
            catch
            {
                continue;
            }

            if (!hasIpv4)
                continue;

            physicalAdapters.Add((nic, new NetworkAdapterInfo(nic.Id, nic.Name), hasRfc1918));
        }

        IReadOnlyList<NetworkAdapterInfo> available = physicalAdapters
            .OrderByDescending(x => x.HasRfc1918)
            .ThenBy(x => x.Info.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Info)
            .ToList();

        if (physicalAdapters.Count == 0)
        {
            lock (_gate) ResetBaselineLocked();
            return new NetworkThroughputSample(null, null, null, null, UnavailableReason.NoReading, available);
        }

        string? preferredId;
        lock (_gate) preferredId = _preferredAdapterId;

        var chosen = !string.IsNullOrWhiteSpace(preferredId)
            ? physicalAdapters.FirstOrDefault(x => string.Equals(x.Info.Id, preferredId, StringComparison.Ordinal))
            : default;

        if (chosen.Nic is null)
        {
            chosen = physicalAdapters
                .OrderByDescending(x => x.HasRfc1918)
                .ThenBy(x => x.Info.Name, StringComparer.OrdinalIgnoreCase)
                .First();
        }

        long rxBytes;
        long txBytes;
        try
        {
            IPInterfaceStatistics stats = chosen.Nic.GetIPStatistics();
            rxBytes = stats.BytesReceived;
            txBytes = stats.BytesSent;
        }
        catch
        {
            lock (_gate) ResetBaselineLocked();
            return new NetworkThroughputSample(
                chosen.Info.Id, chosen.Info.Name, null, null, UnavailableReason.ProviderError, available);
        }

        long nowTimestamp = Stopwatch.GetTimestamp();

        lock (_gate)
        {
            if (!string.Equals(_lastAdapterId, chosen.Info.Id, StringComparison.Ordinal)
                || _prevRxBytes is null
                || _prevTxBytes is null
                || _prevTimestamp == 0)
            {
                _lastAdapterId = chosen.Info.Id;
                _prevRxBytes = rxBytes;
                _prevTxBytes = txBytes;
                _prevTimestamp = nowTimestamp;
                return new NetworkThroughputSample(
                    chosen.Info.Id, chosen.Info.Name, null, null, UnavailableReason.WarmingUp, available);
            }

            TimeSpan elapsed = Stopwatch.GetElapsedTime(_prevTimestamp, nowTimestamp);
            double? rxRate = NetworkRate.BytesPerSecond(_prevRxBytes, rxBytes, elapsed);
            double? txRate = NetworkRate.BytesPerSecond(_prevTxBytes, txBytes, elapsed);

            _prevRxBytes = rxBytes;
            _prevTxBytes = txBytes;
            _prevTimestamp = nowTimestamp;

            string? reason = (rxRate is null || txRate is null) ? UnavailableReason.WarmingUp : null;
            return new NetworkThroughputSample(
                chosen.Info.Id, chosen.Info.Name, rxRate, txRate, reason, available);
        }
    }

    private void ResetBaselineLocked()
    {
        _lastAdapterId = null;
        _prevRxBytes = null;
        _prevTxBytes = null;
        _prevTimestamp = 0;
    }
}
