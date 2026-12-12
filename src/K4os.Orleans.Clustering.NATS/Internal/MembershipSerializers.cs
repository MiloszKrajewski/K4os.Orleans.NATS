using K4os.Orleans.NATS;
using NATS.Client.Core;

namespace K4os.Orleans.Clustering.NATS.Internal;

/// <summary>Serializers shared by everything which reads or writes membership keys.</summary>
internal static class MembershipSerializers
{
    public static readonly NatsSystemJsonSerializer<MembershipDirectory> Directory = new();
    public static readonly NatsSystemJsonSerializer<MembershipSiloData> Silo = new();

    public static readonly NatsUtf8PrimitivesSerializer<DateTime> Timestamp =
        NatsUtf8PrimitivesSerializer<DateTime>.Default;
}
