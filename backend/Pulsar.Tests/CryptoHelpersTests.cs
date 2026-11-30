using System.Net;
using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public sealed class CryptoHelpersTests
{
    [Fact]
    public void Base64UrlRoundTripsWithoutPadding()
    {
        string token = CryptoHelpers.GenerateRandomBase64Url(32);
        Assert.DoesNotContain('=', token);
        Assert.DoesNotContain('+', token);
        Assert.DoesNotContain('/', token);
        Assert.True(CryptoHelpers.TryFromBase64Url(token, out byte[] raw));
        Assert.Equal(32, raw.Length);
    }

    [Fact]
    public void ConfirmationCodeUsesFirstEightHexCharsGroupedFourAndFour()
    {
        byte[] digest = CryptoHelpers.Sha256Utf8("pulsar-test-secret");
        string code = CryptoHelpers.ComputeConfirmationCode(digest);
        Assert.Equal(9, code.Length);
        Assert.Equal('-', code[4]);
        Assert.Equal(Convert.ToHexString(digest[..2]) + "-" + Convert.ToHexString(digest[2..4]), code);
    }

    [Theory]
    [InlineData("10.0.0.15", true)]
    [InlineData("172.16.4.2", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("192.168.1.50", true)]
    [InlineData("172.15.0.1", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("127.0.0.1", false)]
    public void PrivateRfc1918DetectionMatchesSpecification(string ip, bool expected)
    {
        Assert.Equal(expected, CryptoHelpers.IsPrivateRfc1918IPv4(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("192.168.1.42", "192.168.1.10", 24, true)]
    [InlineData("192.168.2.42", "192.168.1.10", 24, false)]
    [InlineData("10.1.5.8", "10.1.0.1", 16, true)]
    [InlineData("10.2.5.8", "10.1.0.1", 16, false)]
    public void SubnetCheckEnforcesOnLinkPrefix(string remote, string local, int prefix, bool expected)
    {
        Assert.Equal(expected, CryptoHelpers.IsInSameIPv4Subnet(
            IPAddress.Parse(remote),
            IPAddress.Parse(local),
            prefix));
    }

    [Fact]
    public void DeviceNameValidationRejectsControlCharsAndOversizeNames()
    {
        Assert.True(CryptoHelpers.TryNormalizeDeviceName("  Pixel 9 Pro  ", out string normalized));
        Assert.Equal("Pixel 9 Pro", normalized);
        Assert.False(CryptoHelpers.TryNormalizeDeviceName("   ", out _));
        Assert.False(CryptoHelpers.TryNormalizeDeviceName("Bad\nName", out _));
        Assert.False(CryptoHelpers.TryNormalizeDeviceName(new string('A', 65), out _));
    }
}
