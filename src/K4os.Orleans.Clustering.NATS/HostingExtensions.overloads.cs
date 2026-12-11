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

    /// <summary>Registers NATS gateway list provider for Orleans client.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGatewayList(
        this IServiceCollection services,
        string name,
        Action<NatsClusteringOptions> configurationAction) =>
        services.AddNatsGatewayList(name, ob => ob.Configure(configurationAction));

    /// <summary>Registers NATS gateway list provider under default provider name.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGatewayListAsDefault(
        this IServiceCollection services,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null) =>
        services.AddNatsGatewayList(ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME, configurationBuilder);

    /// <summary>Registers NATS gateway list provider under default provider name.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGatewayListAsDefault(
        this IServiceCollection services,
        Action<NatsClusteringOptions> configurationAction) =>
        services.AddNatsGatewayList(
            ProviderConstants.DEFAULT_STORAGE_PROVIDER_NAME,
            ob => ob.Configure(configurationAction));

    /// <summary>Registers NATS gateway list provider for Orleans client.</summary>
    /// <param name="builder">Client builder.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Client builder.</returns>
    public static IClientBuilder AddNatsGatewayList(
        this IClientBuilder builder,
        string name,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null) =>
        builder.ConfigureServices(services =>
            services.AddNatsGatewayList(name, configurationBuilder));

    /// <summary>Registers NATS gateway list provider for Orleans client.</summary>
    /// <param name="builder">Client builder.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Client builder.</returns>
    public static IClientBuilder AddNatsGatewayList(
        this IClientBuilder builder,
        string name,
        Action<NatsClusteringOptions> configurationAction) =>
        builder.ConfigureServices(services =>
            services.AddNatsGatewayList(name, ob => ob.Configure(configurationAction)));

    /// <summary>Registers NATS gateway list provider under default provider name.</summary>
    /// <param name="builder">Client builder.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Client builder.</returns>
    public static IClientBuilder AddNatsGatewayListAsDefault(
        this IClientBuilder builder,
        Action<OptionsBuilder<NatsClusteringOptions>>? configurationBuilder = null) =>
        builder.ConfigureServices(services =>
            services.AddNatsGatewayListAsDefault(configurationBuilder));

    /// <summary>Registers NATS gateway list provider under default provider name.</summary>
    /// <param name="builder">Client builder.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Client builder.</returns>
    public static IClientBuilder AddNatsGatewayListAsDefault(
        this IClientBuilder builder,
        Action<NatsClusteringOptions> configurationAction) =>
        builder.ConfigureServices(services =>
            services.AddNatsGatewayListAsDefault(configurationAction));
}
