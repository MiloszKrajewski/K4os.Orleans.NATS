using System.Buffers;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Clustering.NATS.Internal;
using Orleans.Runtime;
using System.Net;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class MembershipInternalsShould
{
    [Fact]
    public void RoundTripDirectoryThroughSerializer()
    {
        var created = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var dir = new MembershipDirectory(5, [
            new DirectoryEntry("10.0.0.1:11111@12345", "guid-1", created),
            new DirectoryEntry("10.0.0.2:11111@67890", "guid-2", created.AddDays(1)),
        ]);

        var buffer = new ArrayBufferWriter<byte>();
        MembershipSerializers.Directory.Serialize(buffer, dir);
        var copy = MembershipSerializers.Directory.Deserialize(new ReadOnlySequence<byte>(buffer.WrittenMemory))!;

        Assert.Equal(dir.Version, copy.Version);
        Assert.Equal(dir.Silos, copy.Silos);
    }

    [Fact]
    public void WriteDirectoryWithPascalCaseProperties()
    {
        var dir = new MembershipDirectory(1, [new DirectoryEntry("a", "b", DateTime.UtcNow)]);
        var buffer = new ArrayBufferWriter<byte>();
        MembershipSerializers.Directory.Serialize(buffer, dir);
        var json = System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
        Assert.Contains("\"Version\"", json);
        Assert.Contains("\"SiloAddress\"", json);
        Assert.Contains("\"EntryKey\"", json);
        Assert.Contains("\"CreatedAt\"", json);
    }

    [Theory]
    [InlineData("127.0.0.1", 11111, 0)]
    [InlineData("10.20.30.40", 1, 123456789)]
    [InlineData("::1", 30000, 42)]
    public void EncodeSiloAddressWithoutDotsAndReversibly(string ip, int port, int generation)
    {
        var address = SiloAddress.New(new IPEndPoint(IPAddress.Parse(ip), port), generation);

        var encoded = MembershipKeys.EncodeAddr(address);

        Assert.DoesNotContain('.', encoded);
        Assert.Equal(address, MembershipKeys.DecodeAddr(encoded));
    }

    [Fact]
    public void HaveDocumentedOptionDefaults()
    {
        var options = new NatsClusteringOptions();
        Assert.Equal(TimeSpan.FromDays(7), options.SiloEntryTtl);
        Assert.Equal(TimeSpan.FromHours(1), options.SiloEntryRefreshInterval);
        Assert.Equal(TimeSpan.FromHours(2), options.AliveKeyTtl);
        Assert.Null(options.NatsUrl);
        Assert.Null(options.Connector);
    }

    [Fact]
    public void AcceptDefaultOptions() =>
        new NatsClusteringOptionsValidator(new NatsClusteringOptions(), "test").ValidateConfiguration();

    [Fact]
    public void RejectRefreshIntervalNotLessThanEntryTtl()
    {
        var options = new NatsClusteringOptions {
            SiloEntryTtl = TimeSpan.FromHours(1),
            SiloEntryRefreshInterval = TimeSpan.FromHours(1),
        };
        Assert.Throws<InvalidOperationException>(
            () => new NatsClusteringOptionsValidator(options, "test").ValidateConfiguration());
    }

    [Fact]
    public void RejectNonPositiveAliveKeyTtl()
    {
        var options = new NatsClusteringOptions { AliveKeyTtl = TimeSpan.Zero };
        Assert.Throws<InvalidOperationException>(
            () => new NatsClusteringOptionsValidator(options, "test").ValidateConfiguration());
    }
}
