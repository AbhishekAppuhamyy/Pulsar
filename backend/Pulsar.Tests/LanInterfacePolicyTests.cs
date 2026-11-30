using System.Net;
using System.Net.NetworkInformation;
using Pulsar.Core;
using Xunit;

namespace Pulsar.Tests;

public sealed class LanInterfacePolicyTests
{
    [Fact]
    public void PrivateProfileOnPhysicalRfc1918AdapterIsEligible()
    {
        Guid wifiGuid = Guid.Parse("AF2F5961-46DF-416A-8C9F-29A52BA24440");
        var adapters = new[]
        {
            new NetworkAdapterSnapshot(
                "{AF2F5961-46DF-416A-8C9F-29A52BA24440}",
                "Wi-Fi",
                "Intel(R) Wi-Fi 6E AX211 160MHz",
                NetworkInterfaceType.Wireless80211,
                OperationalStatus.Up,
                IPAddress.Parse("192.168.1.6"),
                24)
        };
        var profiles = new Dictionary<Guid, WindowsNetworkCategory>
        {
            [wifiGuid] = WindowsNetworkCategory.Private
        };

        IReadOnlyList<LanInterfaceCandidate> results = LanInterfacePolicy.Evaluate(adapters, profiles);

        LanInterfaceCandidate candidate = Assert.Single(results);
        Assert.Equal("Wi-Fi", candidate.AdapterName);
        Assert.Equal("Private", candidate.NetworkProfile);
        Assert.True(candidate.IsEligible);
        Assert.Contains("[Eligible]", candidate.DisplayLabel);
    }

    [Theory]
    [InlineData(WindowsNetworkCategory.Public, "Public")]
    [InlineData(WindowsNetworkCategory.DomainAuthenticated, "Domain")]
    [InlineData(WindowsNetworkCategory.Unknown, "Unknown")]
    public void NonPrivateProfilesFailClosed(WindowsNetworkCategory category, string expectedLabel)
    {
        Guid ethGuid = Guid.NewGuid();
        var adapters = new[]
        {
            new NetworkAdapterSnapshot(
                ethGuid.ToString("B").ToUpperInvariant(),
                "Ethernet",
                "Realtek PCIe GbE Family Controller",
                NetworkInterfaceType.Ethernet,
                OperationalStatus.Up,
                IPAddress.Parse("192.168.10.20"),
                24)
        };
        var profiles = new Dictionary<Guid, WindowsNetworkCategory>
        {
            [ethGuid] = category
        };

        IReadOnlyList<LanInterfaceCandidate> results = LanInterfacePolicy.Evaluate(adapters, profiles);

        LanInterfaceCandidate candidate = Assert.Single(results);
        Assert.Equal(expectedLabel, candidate.NetworkProfile);
        Assert.False(candidate.IsEligible);
        Assert.Contains("Private required", candidate.DiagnosticReason);
    }

    [Fact]
    public void MissingProfileMappingFailsClosedAsUnknown()
    {
        var adapters = new[]
        {
            new NetworkAdapterSnapshot(
                Guid.NewGuid().ToString("B"),
                "Wi-Fi",
                "Intel(R) Wi-Fi 6E AX211 160MHz",
                NetworkInterfaceType.Wireless80211,
                OperationalStatus.Up,
                IPAddress.Parse("192.168.1.6"),
                24)
        };

        IReadOnlyList<LanInterfaceCandidate> results = LanInterfacePolicy.Evaluate(
            adapters,
            new Dictionary<Guid, WindowsNetworkCategory>());

        LanInterfaceCandidate candidate = Assert.Single(results);
        Assert.Equal("Unknown", candidate.NetworkProfile);
        Assert.False(candidate.IsEligible);
    }

    [Theory]
    [InlineData("Radmin VPN", "Famatech Radmin VPN Ethernet Adapter", NetworkInterfaceType.Ethernet)]
    [InlineData("vEthernet (WSL (Hyper-V firewall))", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet)]
    [InlineData("Ethernet 4", "VirtualBox Host-Only Ethernet Adapter", NetworkInterfaceType.Ethernet)]
    [InlineData("wg0", "WireGuard Tunnel", NetworkInterfaceType.Ethernet)]
    [InlineData("Tailscale", "Tailscale Tunnel", NetworkInterfaceType.Ethernet)]
    [InlineData("Loopback", "Software Loopback Interface", NetworkInterfaceType.Loopback)]
    [InlineData("Teredo", "Microsoft Teredo Tunneling", NetworkInterfaceType.Tunnel)]
    public void VpnVirtualLoopbackAndTunnelAdaptersAreExcluded(
        string name,
        string description,
        NetworkInterfaceType interfaceType)
    {
        Guid id = Guid.NewGuid();
        var adapters = new[]
        {
            new NetworkAdapterSnapshot(
                id.ToString("B"),
                name,
                description,
                interfaceType,
                OperationalStatus.Up,
                IPAddress.Parse("10.0.0.5"),
                24)
        };
        var profiles = new Dictionary<Guid, WindowsNetworkCategory>
        {
            [id] = WindowsNetworkCategory.Private
        };

        IReadOnlyList<LanInterfaceCandidate> results = LanInterfacePolicy.Evaluate(adapters, profiles);
        Assert.Empty(results);
    }

    [Theory]
    [InlineData("169.254.12.34")]
    [InlineData("8.8.8.8")]
    [InlineData("100.64.0.10")]
    [InlineData("127.0.0.1")]
    public void NonRfc1918AddressesAreExcluded(string ipAddress)
    {
        Guid id = Guid.NewGuid();
        var adapters = new[]
        {
            new NetworkAdapterSnapshot(
                id.ToString("B"),
                "Wi-Fi",
                "Intel(R) Wi-Fi 6E AX211",
                NetworkInterfaceType.Wireless80211,
                OperationalStatus.Up,
                IPAddress.Parse(ipAddress),
                24)
        };
        var profiles = new Dictionary<Guid, WindowsNetworkCategory>
        {
            [id] = WindowsNetworkCategory.Private
        };

        IReadOnlyList<LanInterfaceCandidate> results = LanInterfacePolicy.Evaluate(adapters, profiles);
        Assert.Empty(results);
    }
}
