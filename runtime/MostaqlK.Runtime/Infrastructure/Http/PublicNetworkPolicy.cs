using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

public sealed class NonPublicDestinationException : HttpRequestException
{
    public NonPublicDestinationException() : base("The destination resolves to a non-public network address.")
    {
    }

    public NonPublicDestinationException(HttpRequestError httpRequestError, string? message = null, Exception? inner = null, HttpStatusCode? statusCode = null) : base(httpRequestError, message, inner, statusCode)
    {
    }

    public NonPublicDestinationException(string? message) : base(message)
    {
    }

    public NonPublicDestinationException(string? message, Exception? inner) : base(message, inner)
    {
    }

    public NonPublicDestinationException(string? message, Exception? inner, HttpStatusCode? statusCode) : base(message, inner, statusCode)
    {
    }
}

public static class PublicNetworkPolicy
{
    public static PlainBool IsPublicAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return IsPublicIPv4(address.GetAddressBytes());
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return PlainBool.False;
        }

        if (IPAddress.IsLoopback(address) || IPAddress.IPv6Loopback.Equals(address)
            || address.Equals(IPAddress.IPv6None) || address.Equals(IPAddress.Any)
            || address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal)
        {
            return PlainBool.False;
        }

        var bytes = address.GetAddressBytes();
        if ((bytes[0] & 0xfe) == 0xfc)
        {
            return PlainBool.False;
        }

        return PlainBool.From(!(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8));
    }

    private static PlainBool IsPublicIPv4(byte[] bytes)
    {
        var a = bytes[0];
        var b = bytes[1];
        var c = bytes[2];

        if (a is 0 or 10 or 127 || a >= 224)
        {
            return PlainBool.False;
        }

        if ((a == 169 && b == 254)
            || (a == 172 && b is >= 16 and <= 31)
            || (a == 192 && b == 168)
            || (a == 100 && b is >= 64 and <= 127)
            || (a == 192 && b == 0 && c is 0 or 2)
            || (a == 198 && (b == 18 || b == 19))
            || (a == 198 && b == 51 && c == 100)
            || (a == 203 && b == 0 && c == 113))
        {
            return PlainBool.False;
        }

        return PlainBool.True;
    }
}
