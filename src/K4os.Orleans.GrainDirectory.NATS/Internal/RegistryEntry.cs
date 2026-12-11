namespace K4os.Orleans.GrainDirectory.NATS.Internal;

/// <summary>Value of <c>i.silo</c>: silo owns entries. Keeps first sighting of silo as unknown by membership.</summary>
/// <param name="Registered">When the silo was registered.</param>
/// <param name="UnknownSince">When discovery first saw silo unknown to membership, if it still is.</param>
internal record RegistryEntry(DateTime Registered, DateTime? UnknownSince = null);
