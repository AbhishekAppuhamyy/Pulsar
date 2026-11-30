using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Pulsar.Core;

namespace Pulsar.Desktop;

public static class WindowsNetworkInterfaceService
{
    public static IReadOnlyList<LanInterfaceCandidate> GetInterfaces()
    {
        IReadOnlyDictionary<Guid, WindowsNetworkCategory> profilesByAdapter = QueryNetworkProfilesByAdapterId();
        var snapshots = new List<NetworkAdapterSnapshot>();

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            IPInterfaceProperties props = nic.GetIPProperties();
            foreach (UnicastIPAddressInformation unicast in props.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;

                snapshots.Add(new NetworkAdapterSnapshot(
                    nic.Id,
                    nic.Name,
                    nic.Description,
                    nic.NetworkInterfaceType,
                    nic.OperationalStatus,
                    unicast.Address,
                    unicast.PrefixLength));
            }
        }

        return LanInterfacePolicy.Evaluate(snapshots, profilesByAdapter);
    }

    public static IReadOnlyDictionary<Guid, WindowsNetworkCategory> QueryNetworkProfilesByAdapterId()
    {
        var result = new Dictionary<Guid, WindowsNetworkCategory>();
        object? instance = null;
        try
        {
            Type? nlmType = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if (nlmType is null)
                return result;

            instance = Activator.CreateInstance(nlmType);
            if (instance is not INetworkListManager manager)
                return result;

            IEnumNetworkConnections connections = manager.GetNetworkConnections();
            try
            {
                var batch = new INetworkConnection[1];
                while (true)
                {
                    int hr = connections.Next(1, batch, out uint fetched);
                    if (hr < 0 || fetched == 0 || batch[0] is null)
                        break;

                    INetworkConnection conn = batch[0];
                    batch[0] = null!;
                    try
                    {
                        Guid adapterId = conn.GetAdapterId();
                        INetwork network = conn.GetNetwork();
                        try
                        {
                            NlmNetworkCategory rawCategory = network.GetCategory();
                            WindowsNetworkCategory category = rawCategory switch
                            {
                                NlmNetworkCategory.Private => WindowsNetworkCategory.Private,
                                NlmNetworkCategory.Public => WindowsNetworkCategory.Public,
                                NlmNetworkCategory.DomainAuthenticated => WindowsNetworkCategory.DomainAuthenticated,
                                _ => WindowsNetworkCategory.Unknown
                            };

                            // If multiple connections exist for one adapter, fail closed (never upgrade Unknown/Public to Private unless explicitly Private and no Public/Unknown conflict).
                            if (!result.TryGetValue(adapterId, out WindowsNetworkCategory existing))
                            {
                                result[adapterId] = category;
                            }
                            else if (existing != category)
                            {
                                result[adapterId] = WindowsNetworkCategory.Unknown;
                            }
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
                Marshal.FinalReleaseComObject(connections);
            }
        }
        catch
        {
            // Fail closed: return empty map so adapters remain Unknown and ineligible.
            result.Clear();
        }
        finally
        {
            if (instance is not null && Marshal.IsComObject(instance))
            {
                Marshal.FinalReleaseComObject(instance);
            }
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
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object GetNetworks(int flags);

        [return: MarshalAs(UnmanagedType.Interface)]
        INetwork GetNetwork(Guid gdNetworkId);

        [return: MarshalAs(UnmanagedType.Interface)]
        IEnumNetworkConnections GetNetworkConnections();
    }

    [ComImport]
    [Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworkConnections
    {
        [DispId(-4)]
        object _NewEnum { [return: MarshalAs(UnmanagedType.IUnknown)] get; }

        [PreserveSig]
        int Next(
            uint celt,
            [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Interface, SizeParamIndex = 0)]
            INetworkConnection[] rgelt,
            out uint pceltFetched);

        void Skip(uint celt);
        void Reset();

        [return: MarshalAs(UnmanagedType.Interface)]
        IEnumNetworkConnections Clone();
    }

    [ComImport]
    [Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        INetwork GetNetwork();
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
        int GetDomainType();
    }

    [ComImport]
    [Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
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
        IEnumNetworkConnections GetNetworkConnections();
        void GetTimeCreatedAndConnected(
            out uint pdwLowDateTimeCreated,
            out uint pdwHighDateTimeCreated,
            out uint pdwLowDateTimeConnected,
            out uint pdwHighDateTimeConnected);
        bool IsConnectedToInternet { get; }
        bool IsConnected { get; }
        int GetConnectivity();
        NlmNetworkCategory GetCategory();
        void SetCategory(NlmNetworkCategory newCategory);
    }
}
