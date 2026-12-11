using K4os.Orleans.Clustering.NATS.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.Providers;

// ReSharper disable once CheckNamespace
namespace Orleans.Hosting;

public static partial class NatsClusteringHostingExtensions
{
    /// <summary>Registers NATS membership table.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsClustering(
        this IServiceCollection services,
        string name,
        Action<NatsClusteringOptions> configurationAction) =>
        services.AddNatsClustering(name, ob => ob.Configure(configurationAction));

    /// <summary>Registers NATS membership table under default provider name.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsClusteringAsDefault(
        this IServiceCollection services,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null) =>
        services.AddNatsClustering(ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME, configurationBuilder);

    /// <summary>Registers NATS membership table under default provider name.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsClusteringAsDefault(
        this IServiceCollection services,
        Action<NatsClusteringOptions> configurationAction) =>
        services.AddNatsClustering(
            ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME,
            ob => ob.Configure(configurationAction));

    /// <summary>Registers NATS membership table.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsClustering(
        this ISiloBuilder builder,
        string name,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null) =>
        builder.ConfigureServices(services =>
            services.AddNatsClustering(name, configurationBuilder));

    /// <summary>Registers NATS membership table.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsClustering(
        this ISiloBuilder builder,
        string name,
        Action<NatsClusteringOptions> configurationAction) =>
        builder.ConfigureServices(services =>
            services.AddNatsClustering(name, ob => ob.Configure(configurationAction)));

    /// <summary>Registers NATS membership table under default provider name.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsClusteringAsDefault(
        this ISiloBuilder builder,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null) =>
        builder.ConfigureServices(services =>
            services.AddNatsClusteringAsDefault(configurationBuilder));

    /// <summary>Registers NATS membership table under default provider name.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsClusteringAsDefault(
        this ISiloBuilder builder,
        Action<NatsClusteringOptions> configurationAction) =>
        builder.ConfigureServices(services =>
            services.AddNatsClusteringAsDefault(configurationAction));
}
