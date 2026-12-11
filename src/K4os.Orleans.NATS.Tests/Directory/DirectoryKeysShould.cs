using K4os.Orleans.GrainDirectory.NATS.Internal;
using Orleans.Runtime;
using Xunit;

namespace K4os.Orleans.NATS.Tests.Directory;

public class DirectoryKeysShould
{
    [Theory]
    [InlineData("plain")]
    [InlineData("with.dots.and/slashes and spaces")]
    [InlineData("zażółć gęślą jaźń")]
    [InlineData("*")]
    [InlineData(">")]
    [InlineData("a.*.>")]
    public void ProduceSingleSegmentsForAnyGrainId(string key)
    {
        var grain = DirectoryKeys.EncodeGrain(GrainId.Create("type", key));
        Assert.DoesNotContain('.', grain);
        Assert.DoesNotContain('*', grain);
        Assert.DoesNotContain('>', grain);
        Assert.Equal(grain, DirectoryKeys.GrainOf(DirectoryKeys.Primary(grain)));
        Assert.Equal(grain, DirectoryKeys.GrainOf(DirectoryKeys.Index("silo", grain)));
    }

    [Fact]
    public void RoundTripSiloAddress()
    {
        var silo = SiloAddress.New(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("10.1.2.3"), 4000), 77);
        var encoded = DirectoryKeys.EncodeSilo(silo);
        Assert.DoesNotContain('.', encoded);
        Assert.Equal(silo, DirectoryKeys.DecodeSilo(encoded));
        Assert.Equal(encoded, DirectoryKeys.SiloOf(DirectoryKeys.Index(encoded, "g")));
        Assert.Equal(encoded, DirectoryKeys.SiloOf(DirectoryKeys.Registry(encoded)));
        Assert.Equal(encoded, DirectoryKeys.SiloOf(DirectoryKeys.Tombstone(encoded)));
    }

    [Fact]
    public void KeepKeyFamiliesApart()
    {
        Assert.StartsWith("g.", DirectoryKeys.Primary("x"));
        Assert.StartsWith("s.x.", DirectoryKeys.Index("x", "y"));
        Assert.Equal("s.x.>", DirectoryKeys.IndexOf("x"));
        Assert.StartsWith("l.d.", DirectoryKeys.SweepLease("x"));
    }
}
