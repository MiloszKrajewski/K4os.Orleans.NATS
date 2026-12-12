using K4os.Orleans.GrainDirectory.NATS.Configuration;
using K4os.Orleans.GrainDirectory.NATS.Internal;
using K4os.Orleans.NATS;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using Orleans.Configuration;
using Orleans.GrainDirectory;

namespace K4os.Orleans.GrainDirectory.NATS;

/// <summary>Orleans grain directory stored in NATS KV bucket.</summary>
/// <remarks>
/// Requires NATS Server 2.11+ (per-key TTL used by leases). Grain entries never expire:
/// entries of dead silos are removed by a background janitor.
/// </remarks>
public class NatsGrainDirectory: IGrainDirectory, ILifecycleParticipant<ISiloLifecycle>, IDisposable
{
    private readonly string _name;
    private readonly string _serviceId;
    private readonly NatsGrainDirectoryOptions _options;
    private readonly IClusterMembershipService _membership;
    private readonly ILogger _logger;
    private readonly INatsKVContext _kvContext;
    private readonly string _bucketName;
    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationTokenSource _janitorCts = new();
    private readonly SemaphoreSlim _init = new(1, 1);

    private DirectoryStore? _store;
    private DirectoryOperations? _operations;
    private Task? _janitorLoop;

    /// <summary>Creates grain directory.</summary>
    /// <param name="name">Provider name.</param>
    /// <param name="clusterOptions">Cluster options.</param>
    /// <param name="options">Directory options.</param>
    /// <param name="membership">Cluster membership, used to tell dead silos from live ones.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="kvContext">Optional KV context, used when options do not provide a connector.</param>
    public NatsGrainDirectory(
        string name,
        IOptions<ClusterOptions> clusterOptions,
        NatsGrainDirectoryOptions options,
        IClusterMembershipService membership,
        ILogger<NatsGrainDirectory> logger,
        INatsKVContext? kvContext = null)
    {
        _name = name;
        _options = options;
        _membership = membership;
        _logger = logger;
        _serviceId = clusterOptions.Value.ServiceId;
        _kvContext = options.Connector?.Invoke() ?? kvContext ?? CreateKvContext(options.NatsUrl);
        _bucketName = options.BucketName.NullIfBlank() ?? $"directory-{_serviceId.ToNatsId()}-{name.ToNatsId()}";
    }

    private static INatsKVContext CreateKvContext(Uri? url)
    {
        var connection = new NatsConnection(new NatsOpts { Url = (url ?? NatsDefaults.Url).ToString() });
        return new NatsKVContext(new NatsJSContext(connection));
    }

    private async ValueTask<DirectoryOperations> Operations()
    {
        if (_operations is { } ready) return ready;
        await _init.WaitAsync(_cts.Token);
        try { return _operations ??= await OpenOperations(); }
        finally { _init.Release(); }
    }

    private async Task<DirectoryOperations> OpenOperations()
    {
        var description = $"Orleans Grain Directory '{_name}' for service '{_serviceId}'";
        _store = await DirectoryStore.Open(_kvContext, _bucketName, description, _cts.Token);
        return new DirectoryOperations(_store, _options.RegistryRefreshInterval);
    }

    /// <inheritdoc />
    public async Task<GrainAddress?> Register(GrainAddress address) =>
        await (await Operations()).Register(address, _cts.Token);

    /// <inheritdoc />
    public async Task<GrainAddress?> Register(GrainAddress address, GrainAddress? previousAddress) =>
        await (await Operations()).Register(address, previousAddress, _cts.Token);

    /// <inheritdoc />
    public async Task Unregister(GrainAddress address) =>
        await (await Operations()).Unregister(address, _cts.Token);

    /// <inheritdoc />
    public async Task<GrainAddress?> Lookup(GrainId grainId) =>
        await (await Operations()).Lookup(grainId, _cts.Token);

    /// <inheritdoc />
    public async Task UnregisterSilos(List<SiloAddress> siloAddresses) =>
        await (await Operations()).UnregisterSilos(siloAddresses, _cts.Token);

    /// <inheritdoc />
    public void Participate(ISiloLifecycle lifecycle) =>
        lifecycle.Subscribe(
            OptionFormattingUtilities.Name<NatsGrainDirectory>(_name),
            ServiceLifecycleStage.Active, StartJanitor, StopJanitor);

    private async Task StartJanitor(CancellationToken token)
    {
        await Operations();
        if (_options.DisableJanitor) return;
        var janitor = new DirectoryJanitor(_store!, _options, GetSiloStatus, _logger);
        _janitorLoop = Task.Run(() => JanitorLoop(janitor));
    }

    private SiloStatus GetSiloStatus(SiloAddress silo) =>
        _membership.CurrentSnapshot.GetSiloStatus(silo);

    private async Task JanitorLoop(DirectoryJanitor janitor)
    {
        var token = _janitorCts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(Jittered(_options.JanitorInterval), token);
                await janitor.Tick(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static TimeSpan Jittered(TimeSpan interval) =>
        interval * (0.8 + Random.Shared.NextDouble() * 0.4);

    private async Task StopJanitor(CancellationToken token)
    {
        await _janitorCts.CancelAsync();
        if (_janitorLoop is { } loop) await loop.WaitAsync(token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _janitorCts.Cancel();
        _cts.Cancel();
    }
}
