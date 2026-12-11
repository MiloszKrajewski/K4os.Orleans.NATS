using K4os.Orleans.GrainDirectory.NATS;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.GrainDirectory;
using Orleans.Hosting;
using Xunit;

namespace K4os.Orleans.NATS.Tests.Directory;

public class GrainDirectoryHostingShould: DirectoryTestBase
{
    private readonly string _url;

    public GrainDirectoryHostingShould(NatsConnectionFixture fixture): base(fixture) =>
        _url = fixture.Connection.Opts.Url;

    [Fact]
    public async Task BeUsedAsDefaultGrainDirectory()
    {
        using var host = Host.CreateDefaultBuilder()
            .UseOrleans(silo => silo
                .UseLocalhostClustering(siloPort: 21111, gatewayPort: 40000)
                .AddNatsGrainDirectoryAsDefault(o => o.NatsUrl = new Uri(_url)))
            .Build();
        await host.StartAsync();
        try
        {
            var directory = host.Services.GetRequiredKeyedService<IGrainDirectory>(
                GrainDirectoryAttribute.DEFAULT_GRAIN_DIRECTORY);
            Assert.IsType<NatsGrainDirectory>(directory);
            var address = Address("hosted", Silo(1));
            Assert.Equal(address, await directory.Register(address));
            Assert.Equal(address, await directory.Lookup(address.GrainId));
        }
        finally { await host.StopAsync(); }
    }
}
