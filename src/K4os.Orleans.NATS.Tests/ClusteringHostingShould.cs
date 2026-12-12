using K4os.Orleans.Clustering.NATS;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.NATS.Tests.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NATS.Client.KeyValueStore;
using NATS.Net;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Runtime;
using System.Net;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class ClusteringHostingShould : IClassFixture<NatsConnectionFixture>
{
    private readonly INatsKVContext _kvContext;

    public ClusteringHostingShould(NatsConnectionFixture fixture) =>
        _kvContext = fixture.Connection.CreateJetStreamContext().CreateKeyValueStoreContext();

    private static ServiceCollection NewServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Options.Create(new ClusterOptions { ServiceId = "svc", ClusterId = "cl" }));
        var silo = SiloAddress.New(new IPEndPoint(IPAddress.Loopback, 11111), 1);
        services.AddSingleton<ILocalSiloDetails>(new TestLocalSiloDetails(silo));
        return services;
    }

    [Fact]
    public void RegisterMembershipTableWithNamedOptions()
    {
        var services = NewServices();
        services.AddNatsClustering("my-cluster", b => b.Configure(o => {
            o.Connector = () => _kvContext;
            o.AliveKeyTtl = TimeSpan.FromMinutes(5);
        }));

        using var provider = services.BuildServiceProvider();
        var table = provider.GetRequiredService<IMembershipTable>();

        Assert.IsType<NatsMembershipTable>(table);
        Assert.Same(table, provider.GetRequiredService<NatsMembershipTable>());
        Assert.Equal(
            TimeSpan.FromMinutes(5),
            provider.GetRequiredService<IOptionsMonitor<NatsClusteringOptions>>().Get("my-cluster").AliveKeyTtl);
    }

    [Fact]
    public void RegisterMembershipTableWithDefaultOptionsWhenNoBuilderGiven()
    {
        var services = NewServices();
        services.AddNatsClustering("default");
        services.Configure<NatsClusteringOptions>("default", o => o.Connector = () => _kvContext);

        using var provider = services.BuildServiceProvider();

        Assert.IsType<NatsMembershipTable>(provider.GetRequiredService<IMembershipTable>());
        var options = provider.GetRequiredService<IOptionsMonitor<NatsClusteringOptions>>().Get("default");
        Assert.Equal(TimeSpan.FromDays(7), options.SiloEntryTtl);
    }

    [Fact]
    public void RegisterLifecycleParticipantAndValidator()
    {
        var services = NewServices();
        services.AddNatsClustering("x", b => b.Configure(o => o.Connector = () => _kvContext));

        using var provider = services.BuildServiceProvider();

        Assert.Contains(
            provider.GetServices<ILifecycleParticipant<ISiloLifecycle>>(), p => p is NatsMembershipTable);
        Assert.Contains(
            provider.GetServices<IConfigurationValidator>(), v => v is NatsClusteringOptionsValidator);
    }
}
