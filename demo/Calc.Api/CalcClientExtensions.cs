using Calc.Contracts;
using Demo.Configuration;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Streaming.NATS.Configuration;
using Orleans.Configuration;
using Orleans.Hosting;

namespace Calc.Api;

public static class CalcClientExtensions
{
    /// <summary>Wires NATS gateway discovery and client side streams into the client from <paramref name="config"/>.</summary>
    public static IClientBuilder ConfigureCalcClient(this IClientBuilder client, ClientConfig config) => client
        .Configure<ClusterOptions>(o => o.Apply(config.Cluster))
        .Configure<GatewayOptions>(o => o.Apply(config))
        .AddNatsGatewayList("Default", (NatsClusteringOptions o) => o.Apply(config))
        .AddNatsStreams(CalcConstants.StreamProvider, (NatsStreamingOptions o) => o.Apply(config));
}
