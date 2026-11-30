using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Pulsar.Core;

public static class CryptoHelpers
{
    public static string ToBase64Url(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryFromBase64Url(string? value, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(value))
            return false;

        foreach (char c in value)
        {
            bool valid = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '_';
            if (!valid)
                return false;
        }

        int remainder = value.Length % 4;
        if (remainder == 1)
            return false;

        string padded = value.Replace('-', '+').Replace('_', '/');
        if (remainder == 2) padded += "==";
        else if (remainder == 3) padded += "=";

        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string GenerateRandomBase64Url(int byteLength = ProtocolConstants.SecretByteLength)
    {
        byte[] buffer = RandomNumberGenerator.GetBytes(byteLength);
        return ToBase64Url(buffer);
    }

    public static byte[] Sha256Utf8(string value)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(value));
    }

    public static string Sha256Base64Url(string value)
    {
        return ToBase64Url(Sha256Utf8(value));
    }

    public static string Sha256Base64Url(ReadOnlySpan<byte> data)
    {
        return ToBase64Url(SHA256.HashData(data));
    }

    public static string ComputeConfirmationCode(ReadOnlySpan<byte> secretDigestBytes)
    {
        if (secretDigestBytes.Length < 4)
            throw new ArgumentException("Secret digest must be at least 4 bytes.", nameof(secretDigestBytes));

        string hex = Convert.ToHexString(secretDigestBytes[..4]);
        return $"{hex[..4]}-{hex[4..8]}";
    }

    public static bool FixedTimeEqualsUtf8(string? left, string? right)
    {
        if (left is null || right is null)
            return false;

        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    public static bool IsValidUuid(string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
            && value.Length == 36
            && Guid.TryParseExact(value, "D", out _);
    }

    public static bool IsValidSecret(string? secret)
    {
        return TryFromBase64Url(secret, out byte[] raw)
            && raw.Length >= ProtocolConstants.SecretByteLength
            && raw.Length <= ProtocolConstants.MaxSecretByteLength;
    }

    public static bool TryNormalizeDeviceName(string? name, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        string trimmed = name.Trim();
        if (trimmed.Length == 0 || trimmed.Length > ProtocolConstants.MaxDeviceNameLength)
            return false;

        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
                return false;
        }

        normalized = trimmed;
        return true;
    }

    public static bool IsPrivateRfc1918IPv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        byte[] b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168);
    }

    public static bool IsInSameIPv4Subnet(IPAddress remoteAddress, IPAddress localAddress, int prefixLength)
    {
        if (remoteAddress.IsIPv4MappedToIPv6)
            remoteAddress = remoteAddress.MapToIPv4();
        if (localAddress.IsIPv4MappedToIPv6)
            localAddress = localAddress.MapToIPv4();

        if (remoteAddress.AddressFamily != AddressFamily.InterNetwork
            || localAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        if (prefixLength < 0 || prefixLength > 32)
            return false;

        if (prefixLength == 0)
            return true;

        uint mask = uint.MaxValue << (32 - prefixLength);
        uint remote = ToUInt32BigEndian(remoteAddress.GetAddressBytes());
        uint local = ToUInt32BigEndian(localAddress.GetAddressBytes());
        return (remote & mask) == (local & mask);
    }

    private static uint ToUInt32BigEndian(byte[] bytes)
    {
        return ((uint)bytes[0] << 24)
            | ((uint)bytes[1] << 16)
            | ((uint)bytes[2] << 8)
            | bytes[3];
    }
}
