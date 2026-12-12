namespace K4os.Orleans.GrainDirectory.NATS.Configuration;

/// <summary>Validates <see cref="NatsGrainDirectoryOptions"/>.</summary>
public class NatsGrainDirectoryOptionsValidator: IConfigurationValidator
{
    private readonly NatsGrainDirectoryOptions _options;
    private readonly string _name;

    /// <summary>Creates validator.</summary>
    /// <param name="options">Options to validate.</param>
    /// <param name="name">Provider name.</param>
    public NatsGrainDirectoryOptionsValidator(NatsGrainDirectoryOptions options, string name)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _name = name;
    }

    /// <inheritdoc />
    public void ValidateConfiguration()
    {
        Positive(_options.JanitorInterval, nameof(_options.JanitorInterval));
        Positive(_options.SweepLeaseTtl, nameof(_options.SweepLeaseTtl));
        Positive(_options.DiscoveryLeaseTtl, nameof(_options.DiscoveryLeaseTtl));
        Positive(_options.RegistryRefreshInterval, nameof(_options.RegistryRefreshInterval));
        Positive(_options.DiscoveryCooldown, nameof(_options.DiscoveryCooldown));
        Positive(_options.FullScanLeaseTtl, nameof(_options.FullScanLeaseTtl));
        Positive(_options.FullScanCooldown, nameof(_options.FullScanCooldown));
    }

    private void Positive(TimeSpan value, string option)
    {
        if (value >= TimeSpan.FromSeconds(1)) return;
        throw new OrleansConfigurationException(
            $"NATS grain directory '{_name}': {option} must be at least 1 second, but is {value}.");
    }
}
