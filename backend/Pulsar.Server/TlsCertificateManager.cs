using System.Formats.Asn1;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Pulsar.Core;

namespace Pulsar.Server;

public sealed class TlsCertificateBundle : IDisposable
{
    public TlsCertificateBundle(X509Certificate2 certificate, IPAddress boundAddress)
    {
        Certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
        BoundAddress = boundAddress ?? throw new ArgumentNullException(nameof(boundAddress));
        Sha256Bytes = SHA256.HashData(certificate.RawData);
        Sha256Base64Url = CryptoHelpers.ToBase64Url(Sha256Bytes);
        ExpiresAt = new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
    }

    public X509Certificate2 Certificate { get; }
    public IPAddress BoundAddress { get; }
    public byte[] Sha256Bytes { get; }
    public string Sha256Base64Url { get; }
    public DateTimeOffset ExpiresAt { get; }

    public void Dispose()
    {
        Certificate.Dispose();
    }
}

public static class TlsCertificateManager
{
    public const string ServerAuthenticationEkuOid = "1.3.6.1.5.5.7.3.1";
    private const string SubjectAlternativeNameOid = "2.5.29.17";

    public static TlsCertificateBundle CreateEphemeralSelfSigned(
        IPAddress bindAddress,
        TimeProvider? timeProvider = null,
        TimeSpan? validity = null)
    {
        ArgumentNullException.ThrowIfNull(bindAddress);
        DateTimeOffset now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        TimeSpan lifetime = validity ?? ProtocolConstants.CertificateValidity;

        using var rsa = RSA.Create(2048);
        var request = BuildCertificateRequest(rsa, bindAddress);
        using var leaf = request.CreateSelfSigned(now.AddMinutes(-5), now.Add(lifetime));

        // Kestrel on Windows Schannel requires a persisted or UserKeySet key context.
        X509Certificate2 serverCert = OperatingSystem.IsWindows()
            ? X509CertificateLoader.LoadPkcs12(
                leaf.Export(X509ContentType.Pfx),
                password: null,
                X509KeyStorageFlags.UserKeySet)
            : X509CertificateLoader.LoadPkcs12(
                leaf.Export(X509ContentType.Pfx),
                password: null,
                X509KeyStorageFlags.EphemeralKeySet);

        return new TlsCertificateBundle(serverCert, bindAddress);
    }

    public static CertificateRequest BuildCertificateRequest(RSA key, IPAddress bindAddress)
    {
        var request = new CertificateRequest(
            "CN=Pulsar Local Host",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(
                certificateAuthority: false,
                hasPathLengthConstraint: false,
                pathLengthConstraint: 0,
                critical: true));

        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                critical: true));

        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new(ServerAuthenticationEkuOid) },
                critical: false));

        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(bindAddress);
        request.CertificateExtensions.Add(san.Build());

        return request;
    }

    public static bool ValidatePinnedCertificate(
        X509Certificate? presented,
        SslPolicyErrors sslPolicyErrors,
        string expectedSha256Base64Url,
        IPAddress expectedIpAddress,
        DateTimeOffset? utcNow = null)
    {
        if (presented is null)
            return false;

        if ((sslPolicyErrors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0)
            return false;

        if (!CryptoHelpers.TryFromBase64Url(expectedSha256Base64Url, out byte[] expectedPin)
            || expectedPin.Length != 32)
        {
            return false;
        }

        X509Certificate2 cert = presented as X509Certificate2 ?? X509CertificateLoader.LoadCertificate(presented.GetRawCertData());
        bool ownsCopy = !ReferenceEquals(cert, presented);

        try
        {
            byte[] actualPin = SHA256.HashData(cert.RawData);
            if (!CryptographicOperations.FixedTimeEquals(expectedPin, actualPin))
                return false;

            DateTimeOffset now = utcNow ?? DateTimeOffset.UtcNow;
            if (now < cert.NotBefore.ToUniversalTime() || now > cert.NotAfter.ToUniversalTime())
                return false;

            if (!HasServerAuthenticationEku(cert))
                return false;

            if (!HasIpSan(cert, expectedIpAddress))
                return false;

            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(cert);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationTime = now.UtcDateTime;
            return chain.Build(cert);
        }
        finally
        {
            if (ownsCopy)
                cert.Dispose();
        }
    }

    public static bool HasServerAuthenticationEku(X509Certificate2 cert)
    {
        foreach (X509Extension ext in cert.Extensions)
        {
            if (ext is X509EnhancedKeyUsageExtension eku)
            {
                foreach (Oid oid in eku.EnhancedKeyUsages)
                {
                    if (string.Equals(oid.Value, ServerAuthenticationEkuOid, StringComparison.Ordinal))
                        return true;
                }
            }
        }

        return false;
    }

    public static bool HasIpSan(X509Certificate2 cert, IPAddress expectedIpAddress)
    {
        byte[] expectedBytes = expectedIpAddress.IsIPv4MappedToIPv6
            ? expectedIpAddress.MapToIPv4().GetAddressBytes()
            : expectedIpAddress.GetAddressBytes();

        foreach (X509Extension ext in cert.Extensions)
        {
            if (!string.Equals(ext.Oid?.Value, SubjectAlternativeNameOid, StringComparison.Ordinal))
                continue;

            var reader = new AsnReader(ext.RawData, AsnEncodingRules.DER);
            AsnReader sequence = reader.ReadSequence();
            while (sequence.HasData)
            {
                Asn1Tag tag = sequence.PeekTag();
                if (tag.TagClass == TagClass.ContextSpecific && tag.TagValue == 7)
                {
                    byte[] ipBytes = sequence.ReadOctetString(tag);
                    if (ipBytes.AsSpan().SequenceEqual(expectedBytes))
                        return true;
                }
                else
                {
                    sequence.ReadEncodedValue();
                }
            }
        }

        return false;
    }
}
