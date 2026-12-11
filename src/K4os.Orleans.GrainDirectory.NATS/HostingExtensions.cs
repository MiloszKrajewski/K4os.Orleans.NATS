using K4os.Orleans.GrainDirectory.NATS;
using K4os.Orleans.GrainDirectory.NATS.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Runtime.Hosting;

// ReSharper disable once CheckNamespace
namespace Orleans.Hosting;

/// <summary>Registration of NATS grain directory.</summary>
public static partial class NatsGrainDirectoryHostingExtensions
{
    /// <summary>Registers NATS grain directory.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="name">Provider name.</param>
    /// <param name="configurationBuilder">Options configuration.</param>
    /// <returns>Service collection.</returns>
    public static IServiceCollection AddNatsGrainDirectory(
        this IServiceCollection services,
        string name,
        Action<OptionsBuilder<NatsGrainDirectoryOptions>>? configurationBuilder = null)
    {
        configurationBuilder?.Invoke(services.AddOptions<NatsGrainDirectoryOptions>(name));
        services.AddTransient<IConfigurationValidator>(sp => CreateValidator(sp, name));
        services.ConfigureNamedOptionForLogging<NatsGrainDirectoryOptions>(name);
        return services.AddGrainDirectory(name, CreateDirectory);
    }

    private static NatsGrainDirectory CreateDirectory(IServiceProvider sp, string name) =>
        ActivatorUtilities.CreateInstance<NatsGrainDirectory>(
            sp, name, sp.GetRequiredService<IOptionsMonitor<NatsGrainDirectoryOptions>>().Get(name));

    private static NatsGrainDirectoryOptionsValidator CreateValidator(IServiceProvider sp, string name) =>
        new(sp.GetRequiredService<IOptionsMonitor<NatsGrainDirectoryOptions>>().Get(name), name);
}
