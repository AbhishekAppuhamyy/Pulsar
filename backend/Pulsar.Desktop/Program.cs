using System.IO;
using System.Windows;
using Pulsar.Core;
using Pulsar.Server;

namespace Pulsar.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--probe", var output])
        {
            using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(Task.Run(ProviderProbe.ReadAsync).GetAwaiter().GetResult());
            return 0;
        }

        if (args is ["--check-interfaces", var ifaceOutput])
        {
            using var stream = new FileStream(ifaceOutput, FileMode.Create, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            foreach (LanInterfaceCandidate candidate in WindowsNetworkInterfaceService.GetInterfaces())
            {
                writer.WriteLine(candidate.DisplayLabel);
            }

            return 0;
        }

        var grantStore = new DpapiDeviceGrantStore();
        var identityStore = new FileHostIdentityStore();
        var dataProvider = new DeterministicFixtureProvider();
        using var host = new PulsarServerHostWrapper(grantStore, identityStore, dataProvider);
        var certStore = new WindowsCertificateStore();

        var window = new ConnectionWindow(host.Host, certStore);
        return new Application().Run(window);
    }

    private sealed class PulsarServerHostWrapper : IDisposable
    {
        public PulsarServerHostWrapper(
            IDeviceGrantStore grantStore,
            IHostIdentityStore identityStore,
            IPulsarDataProvider dataProvider)
        {
            Host = new PulsarServerHost(grantStore, identityStore, dataProvider);
        }

        public PulsarServerHost Host { get; }

        public void Dispose()
        {
            Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
