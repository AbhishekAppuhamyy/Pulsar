namespace Pulsar.Core;

public static class NetworkRate
{
    public static double? BytesPerSecond(long? previous, long current, TimeSpan interval)
    {
        if (previous is null or < 0 || current < previous || interval <= TimeSpan.Zero)
            return null;

        return (current - previous.Value) / interval.TotalSeconds;
    }
}
