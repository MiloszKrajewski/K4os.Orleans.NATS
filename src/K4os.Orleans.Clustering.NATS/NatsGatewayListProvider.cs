using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Clustering.NATS.Internal;
using K4os.Orleans.NATS;
using Microsoft.Extensions.Options;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using Orleans.Configuration;
using Orleans.Messaging;
using System.Net;

namespace K4os.Orleans.Clustering.NATS;

/// <summary>Orleans client gateway list provider backed by membership data stored in NATS KV bucket.</summary>
/// <remarks>Read-only: it never creates or modifies the bucket, which is owned by silos.</remarks>
public class NatsGatewayListProvider : IGatewayListProvider
{
    private readonly INatsKVContext _kvContext;
    private readonly string _bucketName;
    private readonly string _cId;

    private volatile MembershipReader? _reader;

    /// <summary>Creates gateway list provider.</summary>
    /// <param name="clusterOptions">Cluster options.</param>
    /// <param name="options">Clustering options.</param>
    /// <param name="gatewayOptions">Orleans gateway options.</param>
    /// <param name="kvContext">Optional KV context, used when options do not provide a connector.</param>
    public NatsGatewayListProvider(
        IOptions<ClusterOptions> clusterOptions,
        NatsClusteringOptions options,
        IOptions<GatewayOptions> gatewayOptions,
        INatsKVContext? kvContext = null)
    {
        _kvContext = options.Connector?.Invoke() ??
            kvContext ??
            NatsMembershipTable.CreateKvContext(options.NatsUrl);
        _bucketName = options.BucketName.NullIfBlank() ??
            MembershipKeys.BucketName(clusterOptions.Value.ServiceId);
        _cId = MembershipKeys.ClusterPrefix(clusterOptions.Value.ClusterId);
        MaxStaleness = gatewayOptions.Value.GatewayListRefreshPeriod;
    }

    /// <inheritdoc/>
    public TimeSpan MaxStaleness { get; }

    /// <inheritdoc/>
    public bool IsUpdatable => true;

    /// <inheritdoc/>
    public Task InitializeGatewayListProvider() =>
        InitializeGatewayListProviderAsync(CancellationToken.None);

    /// <inheritdoc/>
    public async Task InitializeGatewayListProviderAsync(CancellationToken cancellationToken = default) =>
        await EnsureReader(cancellationToken);

    /// <inheritdoc/>
    public Task<IList<Uri>> GetGateways() =>
        GetGatewaysAsync(CancellationToken.None);

    /// <inheritdoc/>
    public async Task<IList<Uri>> GetGatewaysAsync(CancellationToken cancellationToken = default)
    {
        var reader = await EnsureReader(cancellationToken);
        var data = await reader.ReadAll(cancellationToken);
        return data.Members
            .Select(m => m.Item1)
            .Where(IsGateway)
            .Select(ToGatewayUri)
            .ToList();
    }

    private static bool IsGateway(MembershipEntry entry) =>
        entry.Status == SiloStatus.Active && entry.ProxyPort > 0;

    private static Uri ToGatewayUri(MembershipEntry entry)
    {
        var endpoint = new IPEndPoint(entry.SiloAddress.Endpoint.Address, entry.ProxyPort);
        return SiloAddress.New(endpoint, entry.SiloAddress.Generation).ToGatewayUri();
    }

    private async Task<MembershipReader> EnsureReader(CancellationToken token)
    {
        if (_reader is { } reader) return reader;
        var store = await OpenStore(token);
        return _reader = new MembershipReader(store, _cId);
    }

    private async Task<INatsKVStore> OpenStore(CancellationToken token)
    {
        try
        {
            return await _kvContext.GetStoreAsync(_bucketName, token);
        }
        catch (NatsJSApiException e) when (e.Error.Code == 404)
        {
            throw new InvalidOperationException(
                $"Membership bucket '{_bucketName}' does not exist", e);
        }
    }
}
