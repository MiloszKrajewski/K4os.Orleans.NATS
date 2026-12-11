using K4os.Orleans.GrainDirectory.NATS.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.GrainDirectory;

// ReSharper disable once CheckNamespace
namespace Orleans.Hosting;

public static partial class NatsGrainDirectoryHostingExtensions
{
    /// <summary>Registers NATS grain directory.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGrainDirectory(
        this IServiceCollection services,
        string name,
        Action<NatsGrainDirectoryOptions> configurationAction) =>
        services.AddNatsGrainDirectory(name, ob => ob.Configure(configurationAction));

    /// <summary>Registers NATS grain directory as the default one.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGrainDirectoryAsDefault(
        this IServiceCollection services,
        Action<OptionsBuilder<NatsGrainDirectoryOptions>>? configurationBuilder = null) =>
        services.AddNatsGrainDirectory(GrainDirectoryAttribute.DEFAULT_GRAIN_DIRECTORY, configurationBuilder);

    /// <summary>Registers NATS grain directory as the default one.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGrainDirectoryAsDefault(
        this IServiceCollection services,
        Action<NatsGrainDirectoryOptions> configurationAction) =>
        services.AddNatsGrainDirectory(
            GrainDirectoryAttribute.DEFAULT_GRAIN_DIRECTORY,
            ob => ob.Configure(configurationAction));

    /// <summary>Registers NATS grain directory.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsGrainDirectory(
        this ISiloBuilder builder,
        string name,
        Action<OptionsBuilder<NatsGrainDirectoryOptions>>? configurationBuilder = null) =>
        builder.ConfigureServices(services => services.AddNatsGrainDirectory(name, configurationBuilder));

    /// <summary>Registers NATS grain directory.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsGrainDirectory(
        this ISiloBuilder builder,
        string name,
        Action<NatsGrainDirectoryOptions> configurationAction) =>
        builder.ConfigureServices(services => services.AddNatsGrainDirectory(name, configurationAction));

    /// <summary>Registers NATS grain directory as the default one.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsGrainDirectoryAsDefault(
        this ISiloBuilder builder,
        Action<OptionsBuilder<NatsGrainDirectoryOptions>>? configurationBuilder = null) =>
        builder.ConfigureServices(services => services.AddNatsGrainDirectoryAsDefault(configurationBuilder));

    /// <summary>Registers NATS grain directory as the default one.</summary>
    /// <param name="builder">Silo builder.</param>
    /// <param name="configurationAction">Options configuration.</param>
    /// <returns>Silo builder.</returns>
    public static ISiloBuilder AddNatsGrainDirectoryAsDefault(
        this ISiloBuilder builder,
        Action<NatsGrainDirectoryOptions> configurationAction) =>
        builder.ConfigureServices(services => services.AddNatsGrainDirectoryAsDefault(configurationAction));
}
