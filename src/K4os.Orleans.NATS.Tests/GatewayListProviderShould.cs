using K4os.Orleans.Clustering.NATS;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Clustering.NATS.Internal;
using K4os.Orleans.NATS.Tests.Internal;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using NATS.Net;
using Orleans;
using Orleans.Configuration;
using Orleans.Runtime;
using System.Net;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class GatewayListProviderShould : IClassFixture<NatsConnectionFixture>
{
    private readonly NatsConnectionFixture _fixture;
    private readonly INatsKVContext _kvContext;

    public GatewayListProviderShould(NatsConnectionFixture fixture)
    {
        _fixture = fixture;
        _kvContext = fixture.Connection.CreateJetStreamContext().CreateKeyValueStoreContext();
    }

    private static string NewServiceId() => Guid.NewGuid().ToString("N");

    private async Task<NatsMembershipTable> CreateTable(
        SiloAddress localSilo, string serviceId, string clusterId = "test", string? bucketName = null)
    {
        var clusterOptions = Options.Create(new ClusterOptions { ServiceId = serviceId, ClusterId = clusterId });
        var options = new NatsClusteringOptions { BucketName = bucketName };
        var table = new NatsMembershipTable(
            clusterOptions, options, new TestLocalSiloDetails(localSilo), _kvContext);
        await table.InitializeMembershipTable(true);
        return table;
    }

    private NatsGatewayListProvider CreateProvider(
        string serviceId, string clusterId = "test", string? bucketName = null, INatsKVContext? kvContext = null)
    {
        var clusterOptions = Options.Create(new ClusterOptions { ServiceId = serviceId, ClusterId = clusterId });
        var options = new NatsClusteringOptions { BucketName = bucketName };
        var gatewayOptions = Options.Create(new GatewayOptions());
        return new NatsGatewayListProvider(clusterOptions, options, gatewayOptions, kvContext ?? _kvContext);
    }

    private static SiloAddress MakeSilo(int port, int generation = 0) =>
        SiloAddress.New(new IPEndPoint(IPAddress.Loopback, port), generation);

    private static async Task Register(
        NatsMembershipTable table, SiloAddress silo, SiloStatus status, int proxyPort)
    {
        var version = (await table.ReadAll()).Version;
        var entry = MakeEntry(silo, status, proxyPort);
        Assert.True(await table.InsertRow(entry, version));
    }

    private static async Task SetStatus(NatsMembershipTable table, SiloAddress silo, SiloStatus status)
    {
        var data = await table.ReadAll();
        var (entry, etag) = data.Members.Single(m => m.Item1.SiloAddress.Equals(silo));
        entry.Status = status;
        Assert.True(await table.UpdateRow(entry, etag, data.Version));
    }

    private static MembershipEntry MakeEntry(SiloAddress address, SiloStatus status, int proxyPort) =>
        new() {
            SiloAddress = address,
            HostName = "localhost",
            SiloName = address.ToString(),
            Status = status,
            ProxyPort = proxyPort,
            StartTime = DateTime.UtcNow,
            IAmAliveTime = DateTime.UtcNow,
        };

    [Fact]
    public async Task ListActiveSiloWithGateway()
    {
        var serviceId = NewServiceId();
        var silo = MakeSilo(11111);
        var table = await CreateTable(silo, serviceId);
        await Register(table, silo, SiloStatus.Active, 30000);

        var gateways = await CreateProvider(serviceId).GetGatewaysAsync();

        Assert.Single(gateways);
    }

    [Fact]
    public async Task ListAllActiveSilos()
    {
        var serviceId = NewServiceId();
        var table = await CreateTable(MakeSilo(11111), serviceId);
        foreach (var port in new[] { 11111, 11112, 11113 })
            await Register(table, MakeSilo(port), SiloStatus.Active, port + 10000);

        var gateways = await CreateProvider(serviceId).GetGatewaysAsync();

        Assert.Equal(3, gateways.Count);
    }

    [Fact]
    public async Task SkipSilosThatAreNotServing()
    {
        var serviceId = NewServiceId();
        var table = await CreateTable(MakeSilo(11111), serviceId);
        var statuses = new[] {
            SiloStatus.Joining, SiloStatus.ShuttingDown, SiloStatus.Stopping, SiloStatus.Dead
        };
        for (var i = 0; i < statuses.Length; i++)
            await Register(table, MakeSilo(11111 + i), statuses[i], 30000 + i);

        var gateways = await CreateProvider(serviceId).GetGatewaysAsync();

        Assert.Empty(gateways);
    }

    [Fact]
    public async Task SkipSiloWithoutGateway()
    {
        var serviceId = NewServiceId();
        var silo = MakeSilo(11111);
        var table = await CreateTable(silo, serviceId);
        await Register(table, silo, SiloStatus.Active, 0);

        var gateways = await CreateProvider(serviceId).GetGatewaysAsync();

        Assert.Empty(gateways);
    }

    [Fact]
    public async Task ReturnEmptyListWhenNoSilos()
    {
        var serviceId = NewServiceId();
        await CreateTable(MakeSilo(11111), serviceId);

        var gateways = await CreateProvider(serviceId).GetGatewaysAsync();

        Assert.Empty(gateways);
    }

    [Fact]
    public async Task UseGatewayPortAndGenerationOfSilo()
    {
        var serviceId = NewServiceId();
        var silo = MakeSilo(11111, generation: 12345);
        var table = await CreateTable(silo, serviceId);
        await Register(table, silo, SiloStatus.Active, 30000);

        var gateways = await CreateProvider(serviceId).GetGatewaysAsync();

        var expected = SiloAddress.New(new IPEndPoint(IPAddress.Loopback, 30000), 12345).ToGatewayUri();
        Assert.Equal(expected, Assert.Single(gateways));
    }

    [Fact]
    public async Task SeeSiloJoining()
    {
        var serviceId = NewServiceId();
        var silo1 = MakeSilo(11111);
        var silo2 = MakeSilo(11112);
        var table = await CreateTable(silo1, serviceId);
        var provider = CreateProvider(serviceId);
        await Register(table, silo1, SiloStatus.Active, 30001);
        Assert.Single(await provider.GetGatewaysAsync());

        await Register(table, silo2, SiloStatus.Active, 30002);

        Assert.Equal(2, (await provider.GetGatewaysAsync()).Count);
    }

    [Fact]
    public async Task SeeSiloLeaving()
    {
        var serviceId = NewServiceId();
        var silo1 = MakeSilo(11111);
        var silo2 = MakeSilo(11112);
        var table = await CreateTable(silo1, serviceId);
        var provider = CreateProvider(serviceId);
        await Register(table, silo1, SiloStatus.Active, 30001);
        await Register(table, silo2, SiloStatus.Active, 30002);
        Assert.Equal(2, (await provider.GetGatewaysAsync()).Count);

        await SetStatus(table, silo2, SiloStatus.Dead);

        var gateways = await provider.GetGatewaysAsync();
        var expected = SiloAddress.New(new IPEndPoint(IPAddress.Loopback, 30001), 0).ToGatewayUri();
        Assert.Equal(expected, Assert.Single(gateways));
    }

    [Fact]
    public async Task ListOnlySilosOfOwnCluster()
    {
        var serviceId = NewServiceId();
        var silo = MakeSilo(11111);
        var tableA = await CreateTable(silo, serviceId, "A");
        var tableB = await CreateTable(silo, serviceId, "B");
        await Register(tableA, MakeSilo(11111), SiloStatus.Active, 30001);
        await Register(tableB, MakeSilo(11112), SiloStatus.Active, 30002);
        await Register(tableB, MakeSilo(11113), SiloStatus.Active, 30003);

        var gateways = await CreateProvider(serviceId, "A").GetGatewaysAsync();

        Assert.Single(gateways);
    }

    [Fact]
    public async Task UseExplicitBucketName()
    {
        var serviceId = NewServiceId();
        var bucket = "custom-" + NewServiceId();
        var silo = MakeSilo(11111);
        var table = await CreateTable(silo, serviceId, bucketName: bucket);
        await Register(table, silo, SiloStatus.Active, 30000);

        var gateways = await CreateProvider(NewServiceId(), bucketName: bucket).GetGatewaysAsync();

        Assert.Single(gateways);
    }

    [Fact]
    public async Task FailWhenBucketIsMissingAndNotCreateIt()
    {
        var serviceId = NewServiceId();
        var bucketName = MembershipKeys.BucketName(serviceId);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateProvider(serviceId).GetGatewaysAsync());

        Assert.Contains(bucketName, error.Message);
        await Assert.ThrowsAnyAsync<NatsJSApiException>(
            async () => await _kvContext.GetStoreAsync(bucketName));
    }

    [Fact]
    public async Task FailWhenNatsIsUnreachable()
    {
        var opts = new NatsOpts { Url = "nats://127.0.0.1:1", ConnectTimeout = TimeSpan.FromSeconds(1) };
        var connection = new NatsConnection(opts);
        var kvContext = connection.CreateJetStreamContext().CreateKeyValueStoreContext();
        var provider = CreateProvider(NewServiceId(), kvContext: kvContext);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        await Assert.ThrowsAnyAsync<Exception>(() => provider.GetGatewaysAsync(cts.Token));
    }

    [Fact]
    public async Task StopWhenCancelled()
    {
        var serviceId = NewServiceId();
        var silo = MakeSilo(11111);
        var table = await CreateTable(silo, serviceId);
        await Register(table, silo, SiloStatus.Active, 30000);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateProvider(serviceId).GetGatewaysAsync(cts.Token));
    }

    [Fact]
    public void ReportRefreshPeriodAsMaxStaleness()
    {
        var provider = CreateProvider(NewServiceId());

        Assert.True(provider.IsUpdatable);
        Assert.Equal(new GatewayOptions().GatewayListRefreshPeriod, provider.MaxStaleness);
    }
}
