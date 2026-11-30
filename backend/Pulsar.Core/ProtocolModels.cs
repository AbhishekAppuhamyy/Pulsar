namespace Pulsar.Core;

public sealed record StreamEnvelope<T>(
    string Epoch,
    long Seq,
    DateTimeOffset SampledAt,
    T Data);

public sealed record Snapshot(
    int ProtocolVersion,
    string Epoch,
    string ComputerName,
    StreamEnvelope<MetricsData>? Metrics,
    StreamEnvelope<MediaData>? Media);

public sealed record CpuMetrics(double? UsagePct, double? TempC);

public sealed record GpuMetrics(string? Name, double? UsagePct, double? TempC);

public sealed record RamMetrics(long? UsedBytes, long? TotalBytes);

public sealed record NetworkMetrics(string? AdapterName, double? RxBytesPerSec, double? TxBytesPerSec);

public sealed record MetricsData(
    CpuMetrics Cpu,
    GpuMetrics Gpu,
    RamMetrics Ram,
    NetworkMetrics Network,
    IReadOnlyDictionary<string, string> Unavailable);

public sealed record MediaData(
    string Availability,
    string? SessionId,
    string? Title,
    string? Artist,
    string? SourceApp,
    string Playback,
    long? PositionMs,
    long? DurationMs,
    double? Rate,
    bool CanPrevious,
    bool CanPlay,
    bool CanPause,
    bool CanNext,
    string? Album = null);

public sealed record StereoMeterData(
    string ChannelLayout,
    double? LeftRmsDbfs,
    double? RightRmsDbfs,
    double? LeftPeakDbfs,
    double? RightPeakDbfs,
    double LeftLevel,
    double RightLevel,
    int IntegrationWindowMs,
    double SilenceFloorDbfs);

public sealed record SpectrumFrameData(
    string State,
    int[] Bands,
    StereoMeterData? Stereo = null);

public sealed record SubscribeRequest(bool Spectrum);

public sealed record ControlMediaRequest(
    string RequestId,
    string Epoch,
    string SessionId,
    string Action);

public sealed record ControlMediaResult(string RequestId, string Status);

public sealed record PairingClaimRequest(
    string? DeviceId,
    string? DeviceSecret,
    string? DeviceName);

public sealed record PairingPendingResponse(
    string State,
    DateTimeOffset ExpiresAt,
    int RetryAfterMs);

public sealed record SessionTokenResponse(
    string TokenType,
    string AccessToken,
    DateTimeOffset ExpiresAt,
    string DeviceId);

public sealed record PairingQrPayload(
    int V,
    string HostId,
    string Address,
    int Port,
    string CertSha256,
    string InviteSecret,
    DateTimeOffset ExpiresAt);

public sealed record ApiProblemDetails(
    int Status,
    string Title,
    string Code);

public sealed record DeviceGrant(
    string DeviceId,
    string DeviceName,
    string SecretHashBase64Url,
    DateTimeOffset PairedAt,
    DateTimeOffset? LastSeenAt,
    bool Revoked,
    DateTimeOffset? RevokedAt);

public sealed record PendingPairingClaim(
    string DeviceId,
    string DeviceName,
    string ConfirmationCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

public sealed record ActiveInviteView(
    string HostId,
    string Address,
    int Port,
    string CertSha256,
    string QrPayloadJson,
    DateTimeOffset ExpiresAt);

public sealed record ConnectedDeviceSummary(
    string DeviceId,
    string DeviceName,
    DateTimeOffset PairedAt,
    DateTimeOffset? LastSeenAt,
    int ActiveConnections,
    bool Revoked);
