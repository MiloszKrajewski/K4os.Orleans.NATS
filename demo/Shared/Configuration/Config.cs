namespace Demo.Configuration;

/// <summary>Serializer of grain state in NATS storage.</summary>
public enum StateSerializer
{
    /// <summary>Orleans native (binary) serializer.</summary>
    Native,
    /// <summary>System.Text.Json (human readable, no type annotations, handy for inspecting the bucket).</summary>
    Json,
}

/// <summary>Default NATS connection, shared by all features unless overridden.</summary>
public class NatsConfig
{
    public Uri? Url { get; set; }
}

/// <summary>Per-feature override of <see cref="NatsConfig"/>. Unset values fall back to the shared section.</summary>
public class FeatureConfig
{
    public Uri? Url { get; set; }
}

public class PersistenceConfig: FeatureConfig
{
    public StateSerializer Serializer { get; set; } = StateSerializer.Native;
}

public class ClusterConfig
{
    public string? ClusterId { get; set; }
    public string? ServiceId { get; set; }
    public TimeSpan? KeepAliveInterval { get; set; }
    public TimeSpan? KeepAliveTimeout { get; set; }
}

public class ListenConfig
{
    /// <summary>Host name or address of the interface to listen on, all interfaces when null.</summary>
    public string? Interface { get; set; }
    public int? SiloPort { get; set; }
    public int? GatewayPort { get; set; }
}

public class AdvertiseConfig
{
    /// <summary>Host name or address to advertise, local address (container IP) when null.</summary>
    public string? Address { get; set; }
    public int? SiloPort { get; set; }
    public int? GatewayPort { get; set; }
}

/// <summary>Configuration of a silo, bound from section <c>Silo</c>.</summary>
public class SiloConfig
{
    public NatsConfig? Nats { get; set; }
    public ClusterConfig? Cluster { get; set; }
    public ListenConfig? Listen { get; set; }
    public AdvertiseConfig? Advertise { get; set; }
    public FeatureConfig? Clustering { get; set; }
    public PersistenceConfig? Persistence { get; set; }
    public FeatureConfig? Streaming { get; set; }
}

/// <summary>Configuration of an Orleans client, bound from section <c>Client</c>.</summary>
public class ClientConfig
{
    public NatsConfig? Nats { get; set; }
    public ClusterConfig? Cluster { get; set; }
    public FeatureConfig? Clustering { get; set; }
    public FeatureConfig? Streaming { get; set; }
    public TimeSpan? GatewayListRefreshPeriod { get; set; }
}

public static class ConfigDefaults
{
    public const string ClusterId = "demo";
    public const string ServiceId = "calc";
    public const int SiloPort = 11111;
    public const int GatewayPort = 30000;
    public static readonly Uri NatsUrl = new("nats://localhost:4222");
    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan KeepAliveTimeout = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan MinimumKeepAliveInterval = TimeSpan.FromSeconds(1);
}
