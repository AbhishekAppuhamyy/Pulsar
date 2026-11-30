using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pulsar.Core;

public static class ProtocolConstants
{
    public const int ProtocolVersion = 1;
    public const int SpectrumBandCount = 24;
    public const int DefaultPort = 48721;
    public const int MaxRequestBodyBytes = 4096;
    public const int MaxDeviceNameLength = 64;
    public const int PendingRetryAfterMs = 2000;
    public const int SecretByteLength = 32;
    public const int MaxSecretByteLength = 64;

    public static readonly TimeSpan InviteLifetime = TimeSpan.FromSeconds(120);
    public static readonly TimeSpan PendingClaimLifetime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan AccessTicketLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan CommandReceiptRetention = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan CertificateValidity = TimeSpan.FromDays(365);

    public const int AuthFailureLimitPerSourcePerMinute = 5;
    public const int AuthFailureLimitGlobalPerMinute = 30;
    public const int MediaCommandLimitPerDevicePerSecond = 5;
}

public static class UnavailableReason
{
    public const string NoReading = "noReading";
    public const string AccessDenied = "accessDenied";
    public const string WarmingUp = "warmingUp";
    public const string ProviderError = "providerError";
}

public static class MediaAvailability
{
    public const string Available = "available";
    public const string NoSession = "noSession";
    public const string Unavailable = "unavailable";
}

public static class PlaybackState
{
    public const string Playing = "playing";
    public const string Paused = "paused";
    public const string Stopped = "stopped";
    public const string Unknown = "unknown";
}

public static class SpectrumState
{
    public const string Active = "active";
    public const string Silence = "silence";
    public const string Unavailable = "unavailable";
}

public static class MediaAction
{
    public const string Previous = "previous";
    public const string Play = "play";
    public const string Pause = "pause";
    public const string Next = "next";

    public static bool IsValid(string? action) =>
        action is Previous or Play or Pause or Next;
}

public static class MediaCommandStatus
{
    public const string Applied = "applied";
    public const string Unsupported = "unsupported";
    public const string SessionChanged = "sessionChanged";
    public const string Unavailable = "unavailable";
    public const string Conflict = "conflict";
    public const string RateLimited = "rateLimited";
    public const string InvalidRequest = "invalidRequest";
}

public static class ApiErrorCode
{
    public const string InvalidRequest = "invalidRequest";
    public const string InvalidCredential = "invalidCredential";
    public const string DeviceIdInUse = "deviceIdInUse";
    public const string TooLarge = "tooLarge";
    public const string RateLimited = "rateLimited";
}

public static class PulsarJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            WriteIndented = false
        };
        options.Converters.Add(new UtcMillisecondDateTimeOffsetConverter());
        return options;
    }
}

public sealed class UtcMillisecondDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? raw = reader.GetString();
        if (string.IsNullOrWhiteSpace(raw) || !DateTimeOffset.TryParse(
                raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            throw new JsonException("Invalid RFC 3339 timestamp.");
        }

        return parsed;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture));
    }
}
