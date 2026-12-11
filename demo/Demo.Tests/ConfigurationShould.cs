using Demo.Configuration;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Persistence.NATS.Configuration;
using K4os.Orleans.Streaming.NATS.Configuration;
using Microsoft.Extensions.Configuration;
using Orleans.Configuration;
using Xunit;

namespace Demo.Tests;

public class ConfigurationShould
{
    private static SiloConfig Bind(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build()
            .GetSection("Silo").Get<SiloConfig>()!;

    [Fact]
    public void UseSharedNatsUrlForAllFeatures()
    {
        var config = Bind(new() { ["Silo:Nats:Url"] = "nats://shared:4222" });

        Assert.Equal("nats://shared:4222", new NatsClusteringOptions().Apply(config).NatsUrl!.OriginalString);
        Assert.Equal("nats://shared:4222", new NatsStreamingOptions().Apply(config).NatsUrl!.OriginalString);
        Assert.Equal(
            "nats://shared:4222",
            new NatsStorageOptions().Apply(config, null!).NatsUrl!.OriginalString);
    }

    [Fact]
    public void PreferPerFeatureOverrides()
    {
        var config = Bind(new() {
            ["Silo:Nats:Url"] = "nats://shared:4222",
            ["Silo:Streaming:Url"] = "nats://streams:4222",
        });

        Assert.Equal("nats://streams:4222", new NatsStreamingOptions().Apply(config).NatsUrl!.OriginalString);
        Assert.Equal("nats://shared:4222", new NatsClusteringOptions().Apply(config).NatsUrl!.OriginalString);
    }

    [Fact]
    public void FallBackToDefaultUrl()
    {
        var options = new NatsClusteringOptions().Apply(new SiloConfig());
        Assert.Equal(ConfigDefaults.NatsUrl, options.NatsUrl);
    }

    [Fact]
    public void MapClusterIdentity()
    {
        var config = Bind(new() { ["Silo:Cluster:ClusterId"] = "c1", ["Silo:Cluster:ServiceId"] = "s1" });
        var options = new ClusterOptions().Apply(config.Cluster);
        Assert.Equal("c1", options.ClusterId);
        Assert.Equal("c1/s1", options.ServiceId);
    }

    [Fact]
    public void DeriveMembershipLimitsFromKeepAlive()
    {
        var config = Bind(new() {
            ["Silo:Cluster:KeepAliveInterval"] = "00:00:05",
            ["Silo:Cluster:KeepAliveTimeout"] = "00:00:20",
        });
        var options = new ClusterMembershipOptions().Apply(config);
        Assert.Equal(TimeSpan.FromSeconds(5), options.IAmAliveTablePublishTimeout);
        Assert.Equal(3, options.NumMissedTableIAmAliveLimit);
    }

    [Fact]
    public void MapEndpoints()
    {
        var config = Bind(new() {
            ["Silo:Advertise:Address"] = "10.1.2.3",
            ["Silo:Advertise:SiloPort"] = "5000",
            ["Silo:Advertise:GatewayPort"] = "5001",
            ["Silo:Listen:Interface"] = "127.0.0.1",
        });
        var options = new EndpointOptions().Apply(config);
        Assert.Equal("10.1.2.3", options.AdvertisedIPAddress.ToString());
        Assert.Equal(5000, options.SiloListeningEndpoint!.Port);
        Assert.Equal(5001, options.GatewayListeningEndpoint!.Port);
        Assert.Equal("127.0.0.1", options.SiloListeningEndpoint.Address.ToString());
    }

    [Fact]
    public void ApplyGatewayRefreshPeriodForClient()
    {
        var config = new ClientConfig { GatewayListRefreshPeriod = TimeSpan.FromSeconds(3) };
        Assert.Equal(TimeSpan.FromSeconds(3), new GatewayOptions().Apply(config).GatewayListRefreshPeriod);
    }
}
