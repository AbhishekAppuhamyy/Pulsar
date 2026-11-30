using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Pulsar.Core;

namespace Pulsar.Desktop;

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

public static class WindowsNetworkInterfaceService
{
    private static readonly string[] VirtualKeywords =
    [
        "virtual", "vmware", "virtualbox", "hyper-v", "vethernet", "loopback",
        "wsl", "docker", "tailscale", "zerotier", "wireguard", "openvpn", "nordlynx", "tap-", "tun"
    ];

    public static IReadOnlyList<LanInterfaceCandidate> GetInterfaces()
    {
        Dictionary<Guid, string> profilesByAdapter = QueryNetworkProfilesByAdapterId();
        var results = new List<LanInterfaceCandidate>();

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback
                or NetworkInterfaceType.Tunnel
                or NetworkInterfaceType.Unknown)
            {
                continue;
            }

            if (IsLikelyVirtual(nic))
                continue;

            IPInterfaceProperties props = nic.GetIPProperties();
            foreach (UnicastIPAddressInformation unicast in props.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;

                if (!CryptoHelpers.IsPrivateRfc1918IPv4(unicast.Address))
                    continue;

                int prefix = unicast.PrefixLength is > 0 and <= 32 ? unicast.PrefixLength : 24;
                string profile = ResolveProfile(nic.Id, profilesByAdapter);
                bool isPrivate = string.Equals(profile, "Private", StringComparison.OrdinalIgnoreCase);

                string reason = isPrivate
                    ? "Private LAN ready"
                    : $"Windows network profile is {profile} (Private required)";

                results.Add(new LanInterfaceCandidate(
                    nic.Id,
                    nic.Name,
                    unicast.Address,
                    prefix,
                    profile,
                    IsEligible: isPrivate,
                    DiagnosticReason: reason));
            }
        }

        return results
            .OrderByDescending(c => c.IsEligible)
            .ThenBy(c => c.AdapterName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsLikelyVirtual(NetworkInterface nic)
    {
        string combined = (nic.Name + " " + nic.Description).ToLowerInvariant();
        foreach (string keyword in VirtualKeywords)
        {
            if (combined.Contains(keyword, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string ResolveProfile(string adapterId, Dictionary<Guid, string> map)
    {
        if (Guid.TryParse(adapterId, out Guid guid) && map.TryGetValue(guid, out string? profile))
            return profile;

        return "Unknown";
    }

    private static Dictionary<Guid, string> QueryNetworkProfilesByAdapterId()
    {
        var result = new Dictionary<Guid, string>();
        try
        {
            Type? nlmType = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if (nlmType is null)
                return result;

            object? instance = Activator.CreateInstance(nlmType);
            if (instance is not INetworkListManager manager)
                return result;

            try
            {
                System.Collections.IEnumerable connections = manager.GetNetworkConnections();
                foreach (object? item in connections)
                {
                    if (item is not INetworkConnection conn)
                        continue;

                    try
                    {
                        Guid adapterId = conn.GetAdapterId();
                        INetwork network = conn.GetNetwork();
                        try
                        {
                            NlmNetworkCategory category = network.GetCategory();
                            result[adapterId] = category switch
                            {
                                NlmNetworkCategory.Private => "Private",
                                NlmNetworkCategory.DomainAuthenticated => "Domain",
                                _ => "Public"
                            };
                        }
                        finally
                        {
                            Marshal.FinalReleaseComObject(network);
                        }
                    }
                    finally
                    {
                        Marshal.FinalReleaseComObject(conn);
                    }
                }
            }
            finally
            {
                Marshal.FinalReleaseComObject(manager);
            }
        }
        catch
        {
        }

        return result;
    }

    private enum NlmNetworkCategory
    {
        Public = 0,
        Private = 1,
        DomainAuthenticated = 2
    }

    [ComImport]
    [Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        System.Collections.IEnumerable GetNetworks(int flags);
        [return: MarshalAs(UnmanagedType.Interface)]
        INetwork GetNetwork(Guid gdNetworkId);
        [return: MarshalAs(UnmanagedType.Interface)]
        System.Collections.IEnumerable GetNetworkConnections();
    }

    [ComImport]
    [Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetworkConnection
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        INetwork GetNetwork();
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport]
    [Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)]
        string GetName();
        void SetName([MarshalAs(UnmanagedType.BStr)] string szNetworkNewName);
        [return: MarshalAs(UnmanagedType.BStr)]
        string GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string szDescription);
        Guid GetNetworkId();
        int GetDomainType();
        [return: MarshalAs(UnmanagedType.Interface)]
        System.Collections.IEnumerable GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint pdwLowDateTimeCreated, out uint pdwHighDateTimeCreated, out uint pdwLowDateTimeConnected, out uint pdwHighDateTimeConnected);
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        NlmNetworkCategory GetCategory();
    }
}
