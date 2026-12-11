using System.Net;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.GrainDirectory.NATS.Configuration;
using K4os.Orleans.Persistence.NATS.Configuration;
using K4os.Orleans.Streaming.NATS.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Configuration;
using Orleans.Serialization;
using Orleans.Storage;

namespace Demo.Configuration;

/// <summary>Maps <see cref="SiloConfig"/> and <see cref="ClientConfig"/> onto Orleans and provider options.</summary>
public static class OptionsExtensions
{
    private static T NotLessThan<T>(this T value, T minimum) =>
        Comparer<T>.Default.Compare(value, minimum) < 0 ? minimum : value;

    // per-feature URL wins, then shared Nats section, then default
    private static Uri ResolveUrl(FeatureConfig? feature, NatsConfig? nats) =>
        feature?.Url ?? nats?.Url ?? ConfigDefaults.NatsUrl;

    // ---- cluster ----

    public static ClusterOptions Apply(this ClusterOptions options, ClusterConfig? config)
    {
        var clusterId = config?.ClusterId ?? ConfigDefaults.ClusterId;
        options.ClusterId = clusterId;
        options.ServiceId = $"{clusterId}/{config?.ServiceId ?? ConfigDefaults.ServiceId}";
        return options;
    }

    public static ClusterMembershipOptions Apply(this ClusterMembershipOptions options, SiloConfig? config)
    {
        var interval = (config?.Cluster?.KeepAliveInterval ?? ConfigDefaults.KeepAliveInterval)
            .NotLessThan(ConfigDefaults.MinimumKeepAliveInterval);
        var timeout = (config?.Cluster?.KeepAliveTimeout ?? ConfigDefaults.KeepAliveTimeout)
            .NotLessThan(interval);
        options.IAmAliveTablePublishTimeout = interval;
        options.NumMissedTableIAmAliveLimit = (int)Math.Ceiling(timeout / interval - 1.0).NotLessThan(0);
        // demo only: dead silos disappear from the table after 15 min (Orleans default is 7 days),
        // checked every minute (default is hourly) so the cleanup is easy to observe
        // Orleans removes entries older than max(DefunctSiloExpiration, DefunctSiloMinimumRetention),
        // and the minimum retention defaults to 1 hour, so it has to be lowered too
        options.DefunctSiloExpiration = TimeSpan.FromMinutes(15);
        options.DefunctSiloMinimumRetention = TimeSpan.FromMinutes(15);
        options.DefunctSiloCleanupPeriod = TimeSpan.FromMinutes(1);
        return options;
    }

    public static EndpointOptions Apply(this EndpointOptions options, SiloConfig? config)
    {
        var advertise = config?.Advertise;
        options.AdvertisedIPAddress = IpAddressResolver.Advertise(advertise?.Address);
        options.SiloPort = advertise?.SiloPort ?? ConfigDefaults.SiloPort;
        options.GatewayPort = advertise?.GatewayPort ?? ConfigDefaults.GatewayPort;

        var listen = config?.Listen;
        var @interface = IpAddressResolver.Listen(listen?.Interface);
        options.SiloListeningEndpoint = new IPEndPoint(@interface, listen?.SiloPort ?? options.SiloPort);
        options.GatewayListeningEndpoint = new IPEndPoint(@interface, listen?.GatewayPort ?? options.GatewayPort);
        return options;
    }

    public static GatewayOptions Apply(this GatewayOptions options, ClientConfig? config)
    {
        if (config?.GatewayListRefreshPeriod is { } period) options.GatewayListRefreshPeriod = period;
        return options;
    }

    // ---- NATS providers ----

    public static NatsClusteringOptions Apply(this NatsClusteringOptions options, SiloConfig? config)
    {
        options.NatsUrl = ResolveUrl(config?.Clustering, config?.Nats);
        return options;
    }

    public static NatsClusteringOptions Apply(this NatsClusteringOptions options, ClientConfig? config)
    {
        options.NatsUrl = ResolveUrl(config?.Clustering, config?.Nats);
        return options;
    }

    public static NatsGrainDirectoryOptions Apply(this NatsGrainDirectoryOptions options, SiloConfig? config)
    {
        options.NatsUrl = ResolveUrl(null, config?.Nats);
        return options;
    }

    public static NatsStreamingOptions Apply(this NatsStreamingOptions options, SiloConfig? config)
    {
        options.NatsUrl = ResolveUrl(config?.Streaming, config?.Nats);
        return options;
    }

    public static NatsStreamingOptions Apply(this NatsStreamingOptions options, ClientConfig? config)
    {
        options.NatsUrl = ResolveUrl(config?.Streaming, config?.Nats);
        return options;
    }

    /// <summary>Applies storage options. <paramref name="services"/> is needed only for the JSON serializer.</summary>
    public static NatsStorageOptions Apply(
        this NatsStorageOptions options, SiloConfig? config, IServiceProvider services)
    {
        options.NatsUrl = ResolveUrl(config?.Persistence, config?.Nats);
        options.GrainStorageSerializer = config?.Persistence?.Serializer switch {
            StateSerializer.Json => new SystemTextJsonGrainStorageSerializer(),
            // null makes the provider use the Orleans serializer
            _ => null!,
        };
        return options;
    }
}
