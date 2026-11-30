using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Pulsar.Core;
using Pulsar.Server;

namespace Pulsar.Desktop;

public sealed class WindowsCertificateStore
{
    private readonly string _certsDir;
    private readonly TimeProvider _timeProvider;

    public WindowsCertificateStore(string? certsDirOverride = null, TimeProvider? timeProvider = null)
    {
        _certsDir = certsDirOverride ?? PerUserStoragePaths.EnsureSubdirectory("certs");
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public TlsCertificateBundle LoadOrCreate(IPAddress bindAddress)
    {
        ArgumentNullException.ThrowIfNull(bindAddress);

        string keyName = GetKeyName(bindAddress);
        string certPath = GetCertPath(bindAddress);

        if (File.Exists(certPath) && CngKey.Exists(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider))
        {
            try
            {
                using X509Certificate2 publicCert = X509CertificateLoader.LoadCertificateFromFile(certPath);
                DateTimeOffset now = _timeProvider.GetUtcNow();
                bool stillValid = now >= publicCert.NotBefore.ToUniversalTime()
                    && now.AddDays(7) <= publicCert.NotAfter.ToUniversalTime()
                    && TlsCertificateManager.HasIpSan(publicCert, bindAddress)
                    && TlsCertificateManager.HasServerAuthenticationEku(publicCert);

                if (stillValid)
                {
                    using CngKey existingKey = CngKey.Open(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider);
                    using var rsa = new RSACng(existingKey);
                    X509Certificate2 withKey = publicCert.CopyWithPrivateKey(rsa);
                    return new TlsCertificateBundle(withKey, bindAddress);
                }
            }
            catch
            {
                // Fall through and regenerate cleanly.
            }
        }

        return Rotate(bindAddress);
    }

    public TlsCertificateBundle Rotate(IPAddress bindAddress)
    {
        ArgumentNullException.ThrowIfNull(bindAddress);

        string keyName = GetKeyName(bindAddress);
        string certPath = GetCertPath(bindAddress);

        DeleteExistingKey(keyName);
        if (File.Exists(certPath))
        {
            try { File.Delete(certPath); }
            catch { }
        }

        var creationParams = new CngKeyCreationParameters
        {
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing | CngKeyUsages.Decryption,
            KeyCreationOptions = CngKeyCreationOptions.OverwriteExistingKey
        };
        creationParams.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));

        using CngKey cngKey = CngKey.Create(CngAlgorithm.Rsa, keyName, creationParams);
        using var rsa = new RSACng(cngKey);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        CertificateRequest request = TlsCertificateManager.BuildCertificateRequest(rsa, bindAddress);
        using X509Certificate2 selfSigned = request.CreateSelfSigned(
            now.AddMinutes(-5),
            now.Add(ProtocolConstants.CertificateValidity));

        PerUserStoragePaths.WriteAllBytesAtomic(certPath, selfSigned.RawData);

        using X509Certificate2 reloadedPublic = X509CertificateLoader.LoadCertificate(selfSigned.RawData);
        X509Certificate2 boundCert = reloadedPublic.CopyWithPrivateKey(rsa);
        return new TlsCertificateBundle(boundCert, bindAddress);
    }

    private static void DeleteExistingKey(string keyName)
    {
        if (!CngKey.Exists(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider))
            return;

        try
        {
            using CngKey oldKey = CngKey.Open(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider);
            oldKey.Delete();
        }
        catch
        {
        }
    }

    private static string GetKeyName(IPAddress bindAddress)
    {
        string sanitized = bindAddress.ToString().Replace('.', '_').Replace(':', '_');
        return $"Pulsar.LocalServer.V1.{sanitized}";
    }

    private string GetCertPath(IPAddress bindAddress)
    {
        string sanitized = bindAddress.ToString().Replace('.', '_').Replace(':', '_');
        return Path.Combine(_certsDir, $"server-{sanitized}.cer");
    }
}
