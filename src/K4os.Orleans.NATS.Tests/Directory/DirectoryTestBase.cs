using System.Net;
using K4os.Orleans.GrainDirectory.NATS.Configuration;
using K4os.Orleans.GrainDirectory.NATS.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.KeyValueStore;
using NATS.Net;
using Orleans.Runtime;
using Xunit;

namespace K4os.Orleans.NATS.Tests.Directory;

public abstract class DirectoryTestBase: IClassFixture<NatsConnectionFixture>
{
    protected INatsKVContext KvContext { get; }

    protected DirectoryTestBase(NatsConnectionFixture fixture) =>
        KvContext = fixture.Connection.CreateJetStreamContext().CreateKeyValueStoreContext();

    internal Task<DirectoryStore> OpenStore() =>
        DirectoryStore.Open(KvContext, Guid.NewGuid().ToString("N"), "test", CancellationToken.None);

    protected static SiloAddress Silo(int port = 11111, int generation = 1) =>
        SiloAddress.New(new IPEndPoint(IPAddress.Loopback, port), generation);

    protected static GrainAddress Address(string key, SiloAddress silo, string type = "test") => new() {
        GrainId = GrainId.Create(type, key),
        ActivationId = ActivationId.NewId(),
        SiloAddress = silo,
    };

    protected static NatsGrainDirectoryOptions FastOptions() => new() {
        SweepLeaseTtl = TimeSpan.FromSeconds(5),
        DiscoveryLeaseTtl = TimeSpan.FromSeconds(5),
        DiscoveryCooldown = TimeSpan.FromSeconds(5),
        FullScanLeaseTtl = TimeSpan.FromSeconds(5),
        FullScanCooldown = TimeSpan.FromSeconds(5),
    };

    internal static DirectoryJanitor Janitor(
        DirectoryStore store, Func<SiloAddress, SiloStatus> status) =>
        new(store, FastOptions(), status, NullLogger.Instance);

    protected static CancellationToken Token => new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token;
}
