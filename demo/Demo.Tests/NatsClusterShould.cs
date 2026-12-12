using System.Net;
using System.Net.Sockets;
using Calc.Api;
using Calc.Contracts;
using Calc.Silo;
using Demo.Configuration;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Hosting;
using Orleans.Messaging;
using Testcontainers.Nats;
using Xunit;

namespace Demo.Tests;

public class NatsClusterShould: IAsyncLifetime
{
    private readonly NatsContainer _nats = new NatsBuilder("nats:2.11").WithPortBinding(4222, true).Build();
    private readonly string _clusterId = $"t{Guid.NewGuid():N}";
    private readonly List<IHost> _hosts = [];

    private Uri NatsUrl => new($"nats://{_nats.Hostname}:{_nats.GetMappedPublicPort(4222)}");

    public Task InitializeAsync() => _nats.StartAsync();

    public async Task DisposeAsync()
    {
        foreach (var host in _hosts) { try { await host.StopAsync(); } catch { /* best effort */ } host.Dispose(); }
        await _nats.DisposeAsync();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private record SiloPorts(int Silo, int Gateway);

    private SiloConfig SiloConfigOf(SiloPorts ports) => new() {
        Nats = new NatsConfig { Url = NatsUrl },
        Cluster = new ClusterConfig {
            ClusterId = _clusterId, ServiceId = "calc",
            KeepAliveInterval = TimeSpan.FromSeconds(1), KeepAliveTimeout = TimeSpan.FromSeconds(3),
        },
        Listen = new ListenConfig { Interface = "127.0.0.1", SiloPort = ports.Silo, GatewayPort = ports.Gateway },
        Advertise = new AdvertiseConfig { Address = "127.0.0.1", SiloPort = ports.Silo, GatewayPort = ports.Gateway },
        Persistence = new PersistenceConfig { Serializer = StateSerializer.Json },
    };

    private ClientConfig ClientConfigOf() => new() {
        Nats = new NatsConfig { Url = NatsUrl },
        Cluster = new ClusterConfig { ClusterId = _clusterId, ServiceId = "calc" },
        GatewayListRefreshPeriod = TimeSpan.FromSeconds(2),
    };

    private async Task<IHost> StartSilo(SiloPorts ports)
    {
        var config = SiloConfigOf(ports);
        var host = Host.CreateDefaultBuilder()
            .ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Warning))
            .UseOrleans(silo => silo.ConfigureCalcSilo(config))
            .Build();
        await host.StartAsync();
        _hosts.Add(host);
        return host;
    }

    private async Task<IHost> StartClient()
    {
        var config = ClientConfigOf();
        var host = Host.CreateDefaultBuilder()
            .ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Warning))
            .UseOrleansClient(client => client.ConfigureCalcClient(config))
            .Build();
        await host.StartAsync();
        _hosts.Add(host);
        return host;
    }

    private static SiloPorts NewPorts() => new(FreePort(), FreePort());

    [Fact]
    public async Task ServeClientDiscoveringSilosThroughNats()
    {
        foreach (var _ in Enumerable.Range(0, 3)) await StartSilo(NewPorts());
        var client = (await StartClient()).Services.GetRequiredService<IClusterClient>();

        var response = await client.GetGrain<ICalculatorGrain>("a").Push(5);

        Assert.Equal([5m], response.Stack);
        Assert.False(string.IsNullOrEmpty(response.Silo)); // "Silo shown"
        Assert.Equal(5, (await client.GetGrain<ICalculatorGrain>("a").Peek()).Value);
    }

    [Fact]
    public async Task KeepStateWhenHostingSiloStops()
    {
        var silos = new Dictionary<string, IHost>();
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var host = await StartSilo(NewPorts());
            silos[host.Services.GetRequiredService<Orleans.Runtime.ILocalSiloDetails>().SiloAddress.ToString()] = host;
        }
        var client = (await StartClient()).Services.GetRequiredService<IClusterClient>();
        var calc = client.GetGrain<ICalculatorGrain>("persisted");
        await calc.Push(1);
        var hosting = await calc.Push(2);

        await silos[hosting.Silo].StopAsync();

        var peek = await Retry(() => calc.Peek());
        Assert.Equal(2, peek.Value);
        Assert.Equal([1m, 2m], peek.Stack);
        Assert.NotEqual(hosting.Silo, peek.Silo);
    }

    [Fact]
    public async Task FollowRestartedSilo()
    {
        var ports = NewPorts();
        await StartSilo(NewPorts());
        var restarted = await StartSilo(ports);
        var clientHost = await StartClient();
        var client = clientHost.Services.GetRequiredService<IClusterClient>();
        var provider = clientHost.Services.GetRequiredService<IGatewayListProvider>();
        await client.GetGrain<ICalculatorGrain>("x").Push(1);

        var port = $":{ports.Gateway}/";
        Task<string[]> Gateways() => provider.GetGateways().ContinueWith(t => t.Result.Select(g => g.ToString()).ToArray());
        var before = (await Gateways()).Where(g => g.Contains(port)).ToArray();
        Assert.Single(before);

        await restarted.StopAsync();
        await StartSilo(ports); // same endpoints, new generation
        await Eventually(
            async () => (await Gateways()).Any(g => g.Contains(port) && !before.Contains(g)),
            async () => "no gateway on restarted silo port: " + string.Join(", ", await Gateways()));
        Assert.Equal([1m], (await Retry(() => client.GetGrain<ICalculatorGrain>("x").Peek())).Stack);
    }

    private class ApiFactory(Uri nats, string clusterId): WebApplicationFactory<ApiMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
            .UseSetting("Client:Nats:Url", nats.ToString())
            .UseSetting("Client:Cluster:ClusterId", clusterId)
            .UseSetting("Client:Cluster:ServiceId", "calc");
    }

    [Fact]
    public async Task StreamEventsOverServerSentEvents()
    {
        await StartSilo(NewPorts());
        await using var api = new ApiFactory(NatsUrl, _clusterId);
        using var http = api.CreateClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        using var response = await http.GetAsync(
            "/calc/sse/events", HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token));

        var received = ReadEventData(reader, cts.Token);
        while (!received.IsCompleted) // push until subscription is live, there is no "ready" signal
        {
            await http.PostAsJsonAsync("/calc/sse/push", 5, cts.Token);
            await Task.WhenAny(received, Task.Delay(500, cts.Token));
        }
        Assert.Contains("\"operation\":\"push\"", await received);
    }

    private static async Task<string> ReadEventData(StreamReader reader, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token) is { } line)
            if (line.StartsWith("data:")) return line;
        throw new EndOfStreamException("no event received");
    }

    private static async Task<T> Retry<T>(Func<Task<T>> call)
    {
        for (var i = 0; ; i++)
        {
            try { return await call(); }
            catch when (i < 30) { await Task.Delay(1000); }
        }
    }

    private static async Task Eventually(Func<Task<bool>> condition, Func<Task<string>> describe)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, await describe());
            await Task.Delay(500);
        }
    }
}
