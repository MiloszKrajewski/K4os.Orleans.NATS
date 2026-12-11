using K4os.Orleans.Clustering.NATS.Internal;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;
using NATS.Net;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class TtlSafetyShould: IClassFixture<NatsConnectionFixture>
{
    private static readonly NatsUtf8PrimitivesSerializer<string> Serializer =
        NatsUtf8PrimitivesSerializer<string>.Default;

    private readonly INatsKVContext _kvContext;

    public TtlSafetyShould(NatsConnectionFixture fixture) =>
        _kvContext = fixture.Connection.CreateJetStreamContext().CreateKeyValueStoreContext();

    private static string NewName() => Guid.NewGuid().ToString("N");

    private Task<INatsKVStore> CreateStore(int history = 1, TimeSpan? limitMarkerTtl = null) =>
        _kvContext.CreateOrUpdateStoreAsync(
            new NatsKVConfig(NewName()) {
                History = history,
                LimitMarkerTTL = limitMarkerTtl ?? TimeSpan.FromMinutes(5)
            }).AsTask();

    [Fact]
    public async Task NotResurrectPreviousValueAfterRenewalWithShorterTtl()
    {
        var store = await CreateStore();
        var revision = await store.CreateAsync("k", "old", TimeSpan.FromSeconds(60), Serializer);
        var renewed = await store.TryUpdateAsync(
            "k", "new", revision, TimeSpan.FromSeconds(1), Serializer, CancellationToken.None);
        Assert.True(renewed.Success);

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var entry = await store.TryGetEntryAsync("k", 0, Serializer);
            if (!entry.Success) break;
            Assert.Equal("new", entry.Value.Value);
            Assert.True(DateTime.UtcNow < deadline, "Entry did not expire");
            await Task.Delay(250);
        }
    }

    [Fact]
    public async Task RenewWithCorrectRevision()
    {
        var store = await CreateStore();
        var revision = await store.CreateAsync("k", "v1", TimeSpan.FromSeconds(60), Serializer);
        var renewed = await store.TryUpdateAsync(
            "k", "v2", revision, TimeSpan.FromSeconds(60), Serializer, CancellationToken.None);
        Assert.True(renewed.Success);
        Assert.True(renewed.Value > revision);
    }

    [Fact]
    public async Task FailRenewalWithStaleRevision()
    {
        var store = await CreateStore();
        var revision = await store.CreateAsync("k", "v1", TimeSpan.FromSeconds(60), Serializer);
        await store.UpdateAsync("k", "hijacked", revision, serializer: Serializer);

        var renewed = await store.TryUpdateAsync(
            "k", "v2", revision, TimeSpan.FromSeconds(60), Serializer, CancellationToken.None);
        Assert.False(renewed.Success);
        Assert.IsType<NatsKVWrongLastRevisionException>(renewed.Error);
    }

    [Fact]
    public async Task AcceptBucketWithSingleRevisionAndTtl()
    {
        var store = await CreateStore();
        await KvTtlValidation.EnsureTtlSupportAsync(store);
    }

    [Fact]
    public async Task RejectBucketWithHistoryGreaterThanOne()
    {
        var store = await CreateStore(history: 3);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => KvTtlValidation.EnsureTtlSupportAsync(store));
        Assert.Contains(store.Bucket, error.Message);
        Assert.Contains("History == 1", error.Message);
    }

    [Fact]
    public async Task RejectBucketWithoutTtlSupport()
    {
        var store = await _kvContext.CreateStoreAsync(new NatsKVConfig(NewName()));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => KvTtlValidation.EnsureTtlSupportAsync(store));
        Assert.Contains(store.Bucket, error.Message);
        Assert.Contains("2.11", error.Message);
    }
}
