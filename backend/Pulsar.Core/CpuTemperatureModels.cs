namespace Pulsar.Core;

public sealed record CpuTemperatureReading(
    double? TemperatureC,
    string SourceName,
    string? UnavailableReasonCode);

public interface ICpuTemperatureProvider
{
    string SourceName { get; }
    CpuTemperatureReading TryRead();
}

public static class CpuTemperatureValidator
{
    public const double MinPlausibleTempC = 5.0;
    public const double MaxPlausibleTempC = 125.0;

    public static bool IsPlausible(double? tempC)
    {
        return tempC.HasValue
            && !double.IsNaN(tempC.Value)
            && !double.IsInfinity(tempC.Value)
            && tempC.Value >= MinPlausibleTempC
            && tempC.Value <= MaxPlausibleTempC;
    }

    /// <summary>
    /// Decodes a read-only ASUS ATKACPI DSTS thermal status response.
    /// Valid firmware responses set the 0x00010000 presence flag with degrees Celsius in the low 16 bits.
    /// </summary>
    public static bool TryDecodeAsusDstsTemperature(int rawValue, out double tempC)
    {
        tempC = 0;
        if ((unchecked((uint)rawValue) & 0xFFFF0000u) != 0x00010000u)
            return false;

        int celsius = rawValue & 0xFFFF;
        double candidate = celsius;
        if (!IsPlausible(candidate))
            return false;

        tempC = candidate;
        return true;
    }
}

public sealed class CompositeCpuTemperatureProvider
{
    private readonly IReadOnlyList<ICpuTemperatureProvider> _providers;

    public CompositeCpuTemperatureProvider(IReadOnlyList<ICpuTemperatureProvider> providers)
    {
        _providers = providers ?? throw new ArgumentNullException(nameof(providers));
    }

    public CpuTemperatureReading Read()
    {
        string? bestUnavailableReason = null;

        foreach (ICpuTemperatureProvider provider in _providers)
        {
            CpuTemperatureReading reading;
            try
            {
                reading = provider.TryRead();
            }
            catch
            {
                bestUnavailableReason ??= UnavailableReason.ProviderError;
                continue;
            }

            if (CpuTemperatureValidator.IsPlausible(reading.TemperatureC))
            {
                return new CpuTemperatureReading(
                    Math.Round(reading.TemperatureC!.Value, 1),
                    reading.SourceName,
                    UnavailableReasonCode: null);
            }

            if (string.Equals(reading.UnavailableReasonCode, UnavailableReason.AccessDenied, StringComparison.Ordinal))
            {
                bestUnavailableReason = UnavailableReason.AccessDenied;
            }
            else if (bestUnavailableReason is null && !string.IsNullOrWhiteSpace(reading.UnavailableReasonCode))
            {
                bestUnavailableReason = reading.UnavailableReasonCode;
            }
        }

        return new CpuTemperatureReading(
            TemperatureC: null,
            SourceName: "Unavailable",
            UnavailableReasonCode: bestUnavailableReason ?? UnavailableReason.NoReading);
    }
}
