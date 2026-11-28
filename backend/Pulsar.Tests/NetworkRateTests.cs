using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public class NetworkRateTests
{
    [Theory]
    [InlineData(null, 100, 1, null)]
    [InlineData(200L, 100, 1, null)]
    [InlineData(100L, 100, 0, null)]
    [InlineData(100L, 100, 1, 0d)]
    [InlineData(100L, 130, 2, 15d)]
    public void MeasuresOnlyValidIntervals(long? previous, long current, int seconds, double? expected)
    {
        Assert.Equal(expected, NetworkRate.BytesPerSecond(previous, current, TimeSpan.FromSeconds(seconds)));
    }
}
