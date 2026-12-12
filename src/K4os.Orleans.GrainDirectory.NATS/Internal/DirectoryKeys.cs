using K4os.Orleans.NATS;

namespace K4os.Orleans.GrainDirectory.NATS.Internal;

/// <summary>
/// All KV keys used by the directory. Identifiers are Url64 encoded, which never contains
/// <c>.</c>, so segments are unambiguous and NATS wildcards work per level.
/// <list type="bullet">
/// <item><c>g.grain</c> primary entry (arbiter of single activation)</item>
/// <item><c>s.silo.grain</c> per-silo index</item>
/// <item><c>i.silo</c> silo registry</item>
/// <item><c>d.silo</c> cleanup tombstone</item>
/// <item><c>l.</c> + guarded key: lease</item>
/// </list>
/// </summary>
internal static class DirectoryKeys
{
    public const string AllIndexes = "s.>";
    public const string AllRegistry = "i.>";
    public const string AllTombstones = "d.>";
    public const string DiscoveryLease = "l.i";
    public const string FullScanLease = "l.s";

    public static string EncodeSilo(SiloAddress silo) => silo.ToParsableString().ToNatsId();
    public static SiloAddress DecodeSilo(string silo) => SiloAddress.FromParsableString(silo.FromNatsId());
    public static string EncodeGrain(GrainId grain) => grain.ToString().ToNatsId();

    public static string Primary(string grain) => $"g.{grain}";
    public static string Index(string silo, string grain) => $"s.{silo}.{grain}";
    public static string IndexOf(string silo) => $"s.{silo}.>";
    public static string Registry(string silo) => $"i.{silo}";
    public static string Tombstone(string silo) => $"d.{silo}";
    public static string SweepLease(string silo) => $"l.d.{silo}";

    /// <summary>Silo segment of <c>i.silo</c>, <c>d.silo</c> or <c>s.silo.grain</c>.</summary>
    public static string SiloOf(string key) => Segment(key, 1);

    /// <summary>Grain segment of <c>g.grain</c> or <c>s.silo.grain</c>.</summary>
    public static string GrainOf(string key) => Segment(key, key.StartsWith("s.") ? 2 : 1);

    static string? TrySegment(string key, int index)
    {
        if (index < 0) return null;

        var enumerator = key.AsSpan().Split('.');
        while (enumerator.MoveNext() && index-- > 0) { }

        return index < 0 ? new string(enumerator.Source[enumerator.Current]) : null;
    }

    private static string Segment(string key, int index) =>
        TrySegment(key, index) ?? throw new ArgumentException($"Key '{key}' has no segment {index}", nameof(key));
}
