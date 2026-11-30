using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Pulsar.Core;

public enum WindowsNetworkCategory
{
    Unknown = -1,
    Public = 0,
    Private = 1,
    DomainAuthenticated = 2
}

public sealed record NetworkAdapterSnapshot(
    string AdapterId,
    string AdapterName,
    string Description,
    NetworkInterfaceType InterfaceType,
    OperationalStatus OperationalStatus,
    IPAddress Address,
    int PrefixLength);

public sealed record LanInterfaceCandidate(
    string AdapterId,
    string AdapterName,
    IPAddress Address,
    int PrefixLength,
    string NetworkProfile,
    bool IsEligible,
    string DiagnosticReason)
{
    public string DisplayLabel =>
        $"{AdapterName} · {Address}/{PrefixLength} ({NetworkProfile})"
        + (IsEligible ? " [Eligible]" : $" [Unavailable: {DiagnosticReason}]");
}

public static class LanInterfacePolicy
{
    private static readonly string[] ExcludedAdapterKeywords =
    [
        "virtual", "vmware", "virtualbox", "hyper-v", "vethernet", "loopback",
        "wsl", "docker", "tailscale", "zerotier", "wireguard", "openvpn",
        "nordlynx", "radmin", "vpn", "tap-", "tun", "hamachi", "wintun"
    ];

    public static bool IsExcludedAdapter(string name, string description, NetworkInterfaceType interfaceType)
    {
        if (interfaceType is NetworkInterfaceType.Loopback
            or NetworkInterfaceType.Tunnel
            or NetworkInterfaceType.Unknown)
        {
            return true;
        }

        string combined = (name + " " + description).ToLowerInvariant();
        foreach (string keyword in ExcludedAdapterKeywords)
        {
            if (combined.Contains(keyword, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static string MapCategoryName(WindowsNetworkCategory category) => category switch
    {
        WindowsNetworkCategory.Private => "Private",
        WindowsNetworkCategory.Public => "Public",
        WindowsNetworkCategory.DomainAuthenticated => "Domain",
        _ => "Unknown"
    };

    public static string ResolveProfile(string adapterId, IReadOnlyDictionary<Guid, WindowsNetworkCategory> profilesByAdapterId)
    {
        if (Guid.TryParse(adapterId, out Guid guid)
            && profilesByAdapterId.TryGetValue(guid, out WindowsNetworkCategory category))
        {
            return MapCategoryName(category);
        }

        return "Unknown";
    }

    public static IReadOnlyList<LanInterfaceCandidate> Evaluate(
        IEnumerable<NetworkAdapterSnapshot> adapters,
        IReadOnlyDictionary<Guid, WindowsNetworkCategory> profilesByAdapterId)
    {
        var results = new List<LanInterfaceCandidate>();

        foreach (NetworkAdapterSnapshot adapter in adapters)
        {
            if (adapter.OperationalStatus != OperationalStatus.Up)
                continue;

            if (IsExcludedAdapter(adapter.AdapterName, adapter.Description, adapter.InterfaceType))
                continue;

            if (adapter.Address.AddressFamily != AddressFamily.InterNetwork)
                continue;

            if (!CryptoHelpers.IsPrivateRfc1918IPv4(adapter.Address))
                continue;

            int prefix = adapter.PrefixLength is > 0 and <= 32 ? adapter.PrefixLength : 24;
            string profile = ResolveProfile(adapter.AdapterId, profilesByAdapterId);
            bool isPrivate = string.Equals(profile, "Private", StringComparison.Ordinal);

            string reason = isPrivate
                ? "Private LAN ready"
                : $"Windows network profile is {profile} (Private required)";

            results.Add(new LanInterfaceCandidate(
                adapter.AdapterId,
                adapter.AdapterName,
                adapter.Address,
                prefix,
                profile,
                IsEligible: isPrivate,
                DiagnosticReason: reason));
        }

        return results
            .OrderByDescending(c => c.IsEligible)
            .ThenBy(c => c.AdapterName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
