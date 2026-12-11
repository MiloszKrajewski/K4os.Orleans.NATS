namespace K4os.Orleans.Clustering.NATS.Configuration;

/// <summary>Validates <see cref="NatsClusteringOptions"/>.</summary>
public class NatsClusteringOptionsValidator : IConfigurationValidator
{
    private readonly NatsClusteringOptions _options;
    private readonly string _name;

    /// <summary>Creates validator.</summary>
    /// <param name="options">Options to validate.</param>
    /// <param name="name">Provider name used in error messages.</param>
    public NatsClusteringOptionsValidator(NatsClusteringOptions options, string name)
    {
        ArgumentNullException.ThrowIfNull(options);
        _name = name;
        _options = options;
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Thrown when any interval is not positive or refresh interval is not less than entry TTL.</exception>
    public void ValidateConfiguration()
    {
        if (_options.SiloEntryTtl <= TimeSpan.Zero)
            throw new InvalidOperationException($"[{_name}] SiloEntryTtl must be positive");
        if (_options.SiloEntryRefreshInterval <= TimeSpan.Zero)
            throw new InvalidOperationException($"[{_name}] SiloEntryRefreshInterval must be positive");
        if (_options.AliveKeyTtl <= TimeSpan.Zero)
            throw new InvalidOperationException($"[{_name}] AliveKeyTtl must be positive");
        if (_options.SiloEntryRefreshInterval >= _options.SiloEntryTtl)
            throw new InvalidOperationException(
                $"[{_name}] SiloEntryRefreshInterval must be less than SiloEntryTtl");
    }
}
