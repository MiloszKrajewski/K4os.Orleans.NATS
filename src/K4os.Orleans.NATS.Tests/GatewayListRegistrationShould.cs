using K4os.Orleans.Clustering.NATS;
using K4os.Orleans.Clustering.NATS.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NATS.Client.KeyValueStore;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Messaging;
using Orleans.Providers;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class GatewayListRegistrationShould
{
    private static readonly Uri Url = new("nats://localhost:4222");

    private static void ConfigureCluster(IServiceCollection services) =>
        services.Configure<ClusterOptions>(o => { o.ServiceId = "svc"; o.ClusterId = "test"; });

    private static IGatewayListProvider ResolveFromServices(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        ConfigureCluster(services);
        services.AddOptions<GatewayOptions>();
        register(services);
        return services.BuildServiceProvider().GetRequiredService<IGatewayListProvider>();
    }

    private static IGatewayListProvider ResolveFromClient(Action<IClientBuilder> register)
    {
        using var host = Host.CreateDefaultBuilder()
            .UseOrleansClient(client => {
                client.ConfigureServices(ConfigureCluster);
                register(client);
            })
            .Build();
        return host.Services.GetRequiredService<IGatewayListProvider>();
    }

    [Fact]
    public void RegisterProviderOnServiceCollection() =>
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromServices(s => s.AddNatsGatewayList("nats", ob => ob.Configure(o => o.NatsUrl = Url))));

    [Fact]
    public void RegisterProviderWithOptionsAction() =>
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromServices(s => s.AddNatsGatewayList("nats", o => o.NatsUrl = Url)));

    [Fact]
    public void RegisterProviderAsDefaultOnServiceCollection()
    {
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromServices(s => s.AddNatsGatewayListAsDefault(ob => ob.Configure(o => o.NatsUrl = Url))));
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromServices(s => s.AddNatsGatewayListAsDefault(o => o.NatsUrl = Url)));
    }

    [Fact]
    public void RegisterProviderOnClientBuilder()
    {
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromClient(c => c.AddNatsGatewayList("nats", ob => ob.Configure(o => o.NatsUrl = Url))));
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromClient(c => c.AddNatsGatewayList("nats", o => o.NatsUrl = Url)));
    }

    [Fact]
    public void RegisterProviderAsDefaultOnClientBuilder()
    {
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromClient(c => c.AddNatsGatewayListAsDefault(ob => ob.Configure(o => o.NatsUrl = Url))));
        Assert.IsType<NatsGatewayListProvider>(
            ResolveFromClient(c => c.AddNatsGatewayListAsDefault(o => o.NatsUrl = Url)));
    }

    [Fact]
    public void UseConnectorFromOptions()
    {
        var called = false;
        INatsKVContext Connector() { called = true; return null!; }
        ResolveFromServices(s => s.AddNatsGatewayList("nats", o => o.Connector = Connector));
        Assert.True(called);
    }

    [Fact]
    public void AcceptClientOnlyConfigurationInValidator()
    {
        var options = new NatsClusteringOptions { NatsUrl = Url, BucketName = "bucket" };
        new NatsClusteringOptionsValidator(options, "nats").ValidateConfiguration();
    }
}
