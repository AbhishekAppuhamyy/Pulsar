using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pulsar.Core;

namespace Pulsar.Server;

public static class ServerServices
{
    public static IServiceCollection AddPulsarServer(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IDeviceGrantStore, InMemoryDeviceGrantStore>();
        services.TryAddSingleton<IHostIdentityStore, InMemoryHostIdentityStore>();
        services.TryAddSingleton<IPulsarDataProvider>(sp =>
            new DeterministicFixtureProvider(sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<ConnectionRegistry>();
        services.TryAddSingleton<PulsarRateLimiter>();
        services.TryAddSingleton<DeviceSecurityService>();
        services.TryAddSingleton<MediaCommandCoordinator>();

        services.AddSignalR(options =>
        {
            options.EnableDetailedErrors = false;
            options.MaximumReceiveMessageSize = ProtocolConstants.MaxRequestBodyBytes;
        }).AddJsonProtocol(options =>
        {
            options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.PayloadSerializerOptions.Converters.Add(new UtcMillisecondDateTimeOffsetConverter());
        });

        services.AddHostedService<StreamBroadcaster>();
        return services;
    }
}
