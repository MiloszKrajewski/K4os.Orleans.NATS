using K4os.Orleans.Clustering.NATS;
using K4os.Orleans.Clustering.NATS.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Messaging;

// ReSharper disable once CheckNamespace
namespace Orleans.Hosting;

/// <summary>Registration of NATS membership table.</summary>
public static partial class NatsClusteringHostingExtensions
{
    /// <summary>Registers NATS membership table.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsClustering(
        this IServiceCollection services,
        string name,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null)
    {
        configurationBuilder?.Invoke(services.AddOptions<NatsClusteringOptions>(name));
        services.AddTransient<IConfigurationValidator>(sp => CreateValidator(sp, name));
        services.ConfigureNamedOptionForLogging<NatsClusteringOptions>(name);
        services.AddSingleton<NatsMembershipTable>(sp =>
            ActivatorUtilities.CreateInstance<NatsMembershipTable>(
                sp,
                sp.GetRequiredService<IOptionsMonitor<NatsClusteringOptions>>().Get(name)));
        services.AddSingleton<IMembershipTable>(sp => sp.GetRequiredService<NatsMembershipTable>());
        services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>>(
            sp => sp.GetRequiredService<NatsMembershipTable>());
        return services;
    }

    /// <summary>Registers NATS gateway list provider for Orleans client.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGatewayList(
        this IServiceCollection services,
        string name,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null)
    {
        configurationBuilder?.Invoke(services.AddOptions<NatsClusteringOptions>(name));
        services.AddTransient<IConfigurationValidator>(sp => CreateValidator(sp, name));
        services.ConfigureNamedOptionForLogging<NatsClusteringOptions>(name);
        services.AddSingleton<IGatewayListProvider>(sp =>
            ActivatorUtilities.CreateInstance<NatsGatewayListProvider>(
                sp,
                sp.GetRequiredService<IOptionsMonitor<NatsClusteringOptions>>().Get(name)));
        return services;
    }

    private static NatsClusteringOptionsValidator CreateValidator(IServiceProvider sp, string name) =>
        new(sp.GetRequiredService<IOptionsMonitor<NatsClusteringOptions>>().Get(name), name);
}
