using NATS.Client.KeyValueStore;

namespace K4os.Orleans.Clustering.NATS.Configuration;

/// <summary>Options of NATS based Orleans membership table.</summary>
public class NatsClusteringOptions
{
    /// <summary>NATS server URL, used when <see cref="Connector"/> is not set. Default URL is used when null.</summary>
    public Uri? NatsUrl { get; set; }
    /// <summary>KV bucket name. Derived from service id when blank.</summary>
    public string? BucketName { get; set; }
    /// <summary>Factory of KV context. Takes precedence over <see cref="NatsUrl"/>.</summary>
    public Func<INatsKVContext>? Connector { get; set; }
    /// <summary>Time after which silo entry which is not refreshed expires.</summary>
    public TimeSpan SiloEntryTtl { get; set; } = TimeSpan.FromDays(7);
    /// <summary>How often live silo refreshes its entry. Must be less than <see cref="SiloEntryTtl"/>.</summary>
    public TimeSpan SiloEntryRefreshInterval { get; set; } = TimeSpan.FromHours(1);
    /// <summary>Time to live of silo "I am alive" key.</summary>
    public TimeSpan AliveKeyTtl { get; set; } = TimeSpan.FromHours(2);
}
