using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.GrainDirectory.NATS.Configuration;
using K4os.Orleans.Persistence.NATS.Configuration;
using K4os.Orleans.Streaming.NATS.Configuration;
using Microsoft.Extensions.Options;
using Calc.Contracts;
using Demo.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Configuration;
using Orleans.Hosting;

namespace Calc.Silo;

public static class CalcSiloExtensions
{
    /// <summary>Wires NATS clustering, grain directory, storage and streams into the silo from <paramref name="config"/>.</summary>
    public static ISiloBuilder ConfigureCalcSilo(this ISiloBuilder silo, SiloConfig config) => silo
        .Configure<ClusterOptions>(o => o.Apply(config.Cluster))
        .Configure<ClusterMembershipOptions>(o => o.Apply(config))
        .Configure<EndpointOptions>(o => o.Apply(config))
        .AddNatsClustering("Default", (NatsClusteringOptions o) => o.Apply(config))
        .AddNatsGrainDirectoryAsDefault((NatsGrainDirectoryOptions o) => o.Apply(config))
        .AddNatsGrainStorage(CalcConstants.GrainStorage,StorageOptions(config))
        .AddNatsGrainStorage("PubSubStore", StorageOptions(config))
        .AddNatsStreams(CalcConstants.StreamProvider, (NatsStreamingOptions o) => o.Apply(config));

    private static Action<OptionsBuilder<NatsStorageOptions>> StorageOptions(SiloConfig config) =>
        builder => builder.Configure<IServiceProvider>((o, services) => o.Apply(config, services));
}
