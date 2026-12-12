using NATS.Client.KeyValueStore;

namespace K4os.Orleans.GrainDirectory.NATS.Configuration;

/// <summary>Options of NATS based Orleans grain directory.</summary>
public class NatsGrainDirectoryOptions
{
    /// <summary>NATS server URL, used when <see cref="Connector"/> is not set. Default URL is used when null.</summary>
    public Uri? NatsUrl { get; set; }

    /// <summary>KV bucket name. Derived from service id and provider name when blank.</summary>
    public string? BucketName { get; set; }

    /// <summary>Factory of KV context. Takes precedence over <see cref="NatsUrl"/>.</summary>
    public Func<INatsKVContext>? Connector { get; set; }

    /// <summary>Disables background cleanup of entries of dead silos (for dedicated, external janitor).</summary>
    public bool DisableJanitor { get; set; }

    /// <summary>How often the janitor looks for work (randomized by +/-20%).</summary>
    public TimeSpan JanitorInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long a silo remembers that its registry entry exists, before it checks (and restores) it again.
    /// Rarely needs changing.
    /// </summary>
    public TimeSpan RegistryRefreshInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Time after which abandoned sweep of a single dead silo can be taken over by another silo.</summary>
    public TimeSpan SweepLeaseTtl { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Time after which abandoned discovery scan can be taken over by another silo.</summary>
    public TimeSpan DiscoveryLeaseTtl { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Minimum time between two completed discovery scans.</summary>
    public TimeSpan DiscoveryCooldown { get; set; } = TimeSpan.FromDays(1);

    /// <summary>Time after which abandoned full scan can be taken over by another silo.</summary>
    public TimeSpan FullScanLeaseTtl { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Minimum time between two completed full scans.</summary>
    public TimeSpan FullScanCooldown { get; set; } = TimeSpan.FromDays(30);
}
