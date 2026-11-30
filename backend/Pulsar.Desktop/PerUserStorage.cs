using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Pulsar.Core;

namespace Pulsar.Desktop;

internal static class PerUserStoragePaths
{
    public static string EnsureUserDirectory()
    {
        string baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pulsar");

        Directory.CreateDirectory(baseDir);
        ApplyCurrentUserAcl(baseDir);
        return baseDir;
    }

    public static string EnsureSubdirectory(string name)
    {
        string path = Path.Combine(EnsureUserDirectory(), name);
        Directory.CreateDirectory(path);
        ApplyCurrentUserAcl(path);
        return path;
    }

    public static void WriteAllBytesAtomic(string path, byte[] data)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
            ApplyCurrentUserAcl(directory);
        }

        string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(flushToDisk: true);
            }

            ApplyCurrentUserFileAcl(tempPath);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); }
                catch { }
            }
        }
    }

    private static void ApplyCurrentUserAcl(string directoryPath)
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            if (identity.User is null)
                return;

            var dirInfo = new DirectoryInfo(directoryPath);
            DirectorySecurity security = new();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                identity.User,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            dirInfo.SetAccessControl(security);
        }
        catch
        {
            // Best-effort hardening if filesystem does not support ACLs.
        }
    }

    private static void ApplyCurrentUserFileAcl(string filePath)
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            if (identity.User is null)
                return;

            var fileInfo = new FileInfo(filePath);
            FileSecurity security = new();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                identity.User,
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            fileInfo.SetAccessControl(security);
        }
        catch
        {
        }
    }
}

internal static class WindowsDpapi
{
    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public IntPtr PbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Pulsar.V1.DeviceGrants");

    public static byte[] Protect(byte[] plaintext)
    {
        DataBlob input = ToBlob(plaintext);
        DataBlob entropy = ToBlob(Entropy);
        DataBlob output = default;

        try
        {
            if (!CryptProtectData(ref input, "Pulsar Grants", ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new InvalidOperationException($"DPAPI CryptProtectData failed with error {Marshal.GetLastWin32Error()}.");
            }

            byte[] result = new byte[output.CbData];
            Marshal.Copy(output.PbData, result, 0, output.CbData);
            return result;
        }
        finally
        {
            FreeHGlobal(input);
            FreeHGlobal(entropy);
            if (output.PbData != IntPtr.Zero)
                LocalFree(output.PbData);
        }
    }

    public static byte[] Unprotect(byte[] ciphertext)
    {
        DataBlob input = ToBlob(ciphertext);
        DataBlob entropy = ToBlob(Entropy);
        DataBlob output = default;

        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new InvalidOperationException($"DPAPI CryptUnprotectData failed with error {Marshal.GetLastWin32Error()}.");
            }

            byte[] result = new byte[output.CbData];
            Marshal.Copy(output.PbData, result, 0, output.CbData);
            return result;
        }
        finally
        {
            FreeHGlobal(input);
            FreeHGlobal(entropy);
            if (output.PbData != IntPtr.Zero)
                LocalFree(output.PbData);
        }
    }

    private static DataBlob ToBlob(byte[] bytes)
    {
        if (bytes.Length == 0)
            return new DataBlob { CbData = 0, PbData = IntPtr.Zero };

        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { CbData = bytes.Length, PbData = ptr };
    }

    private static void FreeHGlobal(DataBlob blob)
    {
        if (blob.PbData != IntPtr.Zero)
            Marshal.FreeHGlobal(blob.PbData);
    }
}

public sealed class DpapiDeviceGrantStore : IDeviceGrantStore
{
    private readonly string _filePath;

    public DpapiDeviceGrantStore(string? directoryOverride = null)
    {
        string dir = directoryOverride ?? PerUserStoragePaths.EnsureUserDirectory();
        _filePath = Path.Combine(dir, "grants.dpapi");
    }

    public IReadOnlyList<DeviceGrant> LoadAll()
    {
        if (!File.Exists(_filePath))
            return Array.Empty<DeviceGrant>();

        byte[] encrypted = File.ReadAllBytes(_filePath);
        if (encrypted.Length == 0)
            return Array.Empty<DeviceGrant>();

        byte[] plaintext = WindowsDpapi.Unprotect(encrypted);
        return JsonSerializer.Deserialize<List<DeviceGrant>>(plaintext, PulsarJson.Options)
            ?? new List<DeviceGrant>();
    }

    public void SaveAll(IReadOnlyList<DeviceGrant> grants)
    {
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(grants, PulsarJson.Options);
        byte[] encrypted = WindowsDpapi.Protect(plaintext);
        PerUserStoragePaths.WriteAllBytesAtomic(_filePath, encrypted);
    }
}

public sealed class FileHostIdentityStore : IHostIdentityStore
{
    private sealed record HostIdentityDocument(string HostId);

    private readonly Lock _gate = new();
    private readonly string _filePath;
    private string? _cachedHostId;

    public FileHostIdentityStore(string? directoryOverride = null)
    {
        string dir = directoryOverride ?? PerUserStoragePaths.EnsureUserDirectory();
        _filePath = Path.Combine(dir, "host-id.json");
    }

    public string GetOrCreateHostId()
    {
        lock (_gate)
        {
            if (_cachedHostId is not null)
                return _cachedHostId;

            if (File.Exists(_filePath))
            {
                try
                {
                    byte[] raw = File.ReadAllBytes(_filePath);
                    HostIdentityDocument? doc = JsonSerializer.Deserialize<HostIdentityDocument>(raw, PulsarJson.Options);
                    if (doc is not null && CryptoHelpers.IsValidUuid(doc.HostId))
                    {
                        _cachedHostId = doc.HostId;
                        return _cachedHostId;
                    }
                }
                catch
                {
                }
            }

            return ResetHostIdLocked();
        }
    }

    public string ResetHostId()
    {
        lock (_gate)
        {
            return ResetHostIdLocked();
        }
    }

    private string ResetHostIdLocked()
    {
        string id = Guid.NewGuid().ToString("D");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new HostIdentityDocument(id), PulsarJson.Options);
        PerUserStoragePaths.WriteAllBytesAtomic(_filePath, bytes);
        _cachedHostId = id;
        return id;
    }
}
