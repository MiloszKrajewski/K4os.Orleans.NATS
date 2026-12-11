using System.Net;
using System.Net.Sockets;

namespace Demo.Configuration;

/// <summary>Finds the address a silo should advertise (inside a container: the container IP).</summary>
public static class IpAddressResolver
{
    private static readonly IPAddress Ip1111 = IPAddress.Parse("1.1.1.1");
    private static readonly IPAddress Ip8888 = IPAddress.Parse("8.8.8.8");

    private static IPAddress? _localAddress;

    // connecting a UDP socket sends nothing, it only selects the outgoing interface
    private static IPAddress? GetMyAddress(IPAddress knownHost)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(knownHost, 0);
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static IPAddress GetMyAddress() =>
        _localAddress ??=
            GetMyAddress(Ip1111) ??
            GetMyAddress(Ip8888) ??
            GetAnyAddress(Dns.GetHostName()) ??
            GetAnyAddress("localhost") ??
            IPAddress.Loopback;

    private static IPAddress? GetAnyAddress(string address) =>
        IPAddress.TryParse(address, out var parsed)
            ? parsed
            : Dns.GetHostAddresses(address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .FirstOrDefault(a => !IPAddress.IsLoopback(a));

    public static IPAddress Advertise(string? address) =>
        (address is null ? GetMyAddress() : GetAnyAddress(address)) ?? IPAddress.Loopback;

    public static IPAddress Listen(string? address) =>
        (address is null ? null : GetAnyAddress(address)) ?? IPAddress.Any;
}
