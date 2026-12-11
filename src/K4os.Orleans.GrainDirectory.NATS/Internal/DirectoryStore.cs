using K4os.Orleans.NATS;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;

namespace K4os.Orleans.GrainDirectory.NATS.Internal;

/// <summary>Thin, directory specific layer over NATS KV bucket. All NATS calls live here.</summary>
internal class DirectoryStore
{
    private static readonly NatsSystemJsonSerializer<GrainAddress> AddressSerializer = new();
    private static readonly NatsSystemJsonSerializer<RegistryEntry> RegistrySerializer = new();
    private static readonly NatsUtf8PrimitivesSerializer<DateTime> MarkerSerializer =
        NatsUtf8PrimitivesSerializer<DateTime>.Default;

    private static DateTime Now => DateTime.UtcNow;

    public INatsKVStore Store { get; }

    public DirectoryStore(INatsKVStore store) => Store = store;

    public static async Task<DirectoryStore> Open(
        INatsKVContext context, string bucket, string description, CancellationToken token)
    {
        var store = await CreateStore(context, bucket, description, token);
        await KvTtlValidation.EnsureTtlSupportAsync(store, token);
        return new DirectoryStore(store);
    }

    private static async Task<INatsKVStore> CreateStore(
        INatsKVContext context, string bucket, string description, CancellationToken token)
    {
        var config = new NatsKVConfig(bucket) {
            Description = description,
            Storage = NatsKVStorageType.File,
            // grain entries must never expire (MaxAge = 0), TTL is used for leases only
            History = 1,
            LimitMarkerTTL = TimeSpan.FromMinutes(5),
        };
        try { return await context.CreateOrUpdateStoreAsync(config, token); }
        catch (NatsJSApiException e) when (e.Error.Code == 500) { return await context.GetStoreAsync(bucket, token); }
    }

    // addresses (primary entries and index entries)

    public async Task<ulong?> TryCreateAddress(string key, GrainAddress address, CancellationToken token)
    {
        var result = await Store.TryCreateAsync(key, address, AddressSerializer, token);
        return result.Success ? result.Value : IgnoreExists(result.Error);
    }

    public async Task PutAddress(string key, GrainAddress address, CancellationToken token) =>
        await Store.PutAsync(key, address, AddressSerializer, token);

    public async Task<VersionedValue<GrainAddress>?> GetAddress(string key, CancellationToken token)
    {
        var result = await Store.TryGetEntryAsync(key, 0, AddressSerializer, token);
        return result is { Success: true, Value: { Value: { } value, Revision: var revision } }
            ? VersionedValue.Create(value, revision)
            : null;
    }

    // markers (tombstones) and registry

    public async Task<bool> TryCreateMarker(string key, CancellationToken token)
    {
        var result = await Store.TryCreateAsync(key, Now, MarkerSerializer, token);
        return result.Success || IgnoreExists(result.Error) is not null;
    }

    public async Task<bool> TryCreateRegistry(string key, CancellationToken token)
    {
        var result = await Store.TryCreateAsync(key, new RegistryEntry(Now), RegistrySerializer, token);
        return result.Success || IgnoreExists(result.Error) is not null;
    }

    public async Task<VersionedValue<RegistryEntry>?> GetRegistry(string key, CancellationToken token)
    {
        var result = await Store.TryGetEntryAsync(key, 0, RegistrySerializer, token);
        return result is { Success: true, Value: { Value: { } value, Revision: var revision } }
            ? VersionedValue.Create(value, revision)
            : null;
    }

    public async Task<bool> TryUpdateRegistry(
        string key, RegistryEntry entry, ulong revision, CancellationToken token)
    {
        var result = await Store.TryUpdateAsync(key, entry, revision, RegistrySerializer, token);
        return result.Success;
    }

    // generic

    public async Task<bool> Exists(string key, CancellationToken token) =>
        (await Store.TryGetEntryAsync<DateTime>(key, 0, MarkerSerializer, token)).Success;

    /// <summary>
    /// Deletes key. Missing key is not an error. Returns <c>false</c> (nothing deleted)
    /// when revision does not match, which means the entry has been replaced already.
    /// </summary>
    public async Task<bool> Delete(string key, ulong revision, CancellationToken token)
    {
        var options = new NatsKVDeleteOpts { Revision = revision };
        var result = await Store.TryDeleteAsync(key, options, token);
        return result.Success ? true : result.Error is NatsKVWrongLastRevisionException ? false : throw result.Error;
    }

    public Task<bool> Delete(string key, CancellationToken token) => Delete(key, 0, token);

    public async Task<List<string>> Keys(string filter, CancellationToken token)
    {
        var keys = new List<string>();
        var options = new NatsKVWatchOpts();
        await foreach (var key in Store.GetKeysAsync([filter], options, token)) keys.Add(key);
        return keys;
    }

    private static ulong? IgnoreExists(Exception error) =>
        error is NatsKVCreateException or NatsKVWrongLastRevisionException ? null : throw error;
}
