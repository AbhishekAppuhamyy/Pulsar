using Microsoft.Extensions.DependencyInjection;

namespace Pulsar.Server;

public static class ServerServices
{
    public static void AddPulsarServer(this IServiceCollection services)
    {
        services.AddSignalR();
        // Endpoint mapping waits for the authenticated LAN transport.
    }
}
