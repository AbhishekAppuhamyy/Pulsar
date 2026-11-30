using System.Runtime.InteropServices;
using Pulsar.Core;

namespace Pulsar.Desktop;

/// <summary>
/// Strictly read-only CPU temperature provider querying the OEM-installed ASUS System Control Interface
/// via Win32 GENERIC_READ access to \\.\ATKACPI and the read-only DSTS thermal status query (0x00120094).
/// Never invokes DEVS or modifies ASUS performance modes, fans or firmware settings.
/// </summary>
public sealed class AsusAcpiCpuTemperatureProvider : ICpuTemperatureProvider, IDisposable
{
    private const string DevicePath = @"\\.\ATKACPI";
    private const uint GenericRead = 0x80000000u;
    private const uint FileShareReadWrite = 0x00000003u;
    private const uint OpenExisting = 3u;
    private const uint IoctlAtkAcpiControl = 0x0022240Cu;
    private const uint MethodDstsReadOnly = 0x53545344u; // ASCII "DSTS" (status query only)
    private const uint CpuTemperatureDeviceId = 0x00120094u;

    private static readonly IntPtr InvalidHandle = new(-1);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        byte[] lpInBuffer,
        int nInBufferSize,
        byte[] lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private readonly Lock _gate = new();
    private readonly byte[] _requestBuffer;
    private IntPtr _handle = InvalidHandle;
    private bool _probeAttempted;
    private bool _disposed;

    public AsusAcpiCpuTemperatureProvider()
    {
        _requestBuffer = new byte[12];
        BitConverter.GetBytes(MethodDstsReadOnly).CopyTo(_requestBuffer, 0);
        BitConverter.GetBytes(4u).CopyTo(_requestBuffer, 4);
        BitConverter.GetBytes(CpuTemperatureDeviceId).CopyTo(_requestBuffer, 8);
    }

    public string SourceName => "ASUS System Control Interface (ATKACPI Read-Only)";

    public CpuTemperatureReading TryRead()
    {
        lock (_gate)
        {
            if (_disposed)
                return new CpuTemperatureReading(null, SourceName, UnavailableReason.ProviderError);

            if (!_probeAttempted)
            {
                _probeAttempted = true;
                _handle = CreateFile(
                    DevicePath,
                    GenericRead,
                    FileShareReadWrite,
                    IntPtr.Zero,
                    OpenExisting,
                    0u,
                    IntPtr.Zero);
            }

            if (_handle == InvalidHandle || _handle == IntPtr.Zero)
                return new CpuTemperatureReading(null, SourceName, UnavailableReason.NoReading);

            byte[] response = new byte[16];
            bool ok = DeviceIoControl(
                _handle,
                IoctlAtkAcpiControl,
                _requestBuffer,
                _requestBuffer.Length,
                response,
                response.Length,
                out int bytesReturned,
                IntPtr.Zero);

            if (!ok || bytesReturned < 4)
                return new CpuTemperatureReading(null, SourceName, UnavailableReason.NoReading);

            int rawValue = BitConverter.ToInt32(response, 0);
            if (!CpuTemperatureValidator.TryDecodeAsusDstsTemperature(rawValue, out double tempC))
                return new CpuTemperatureReading(null, SourceName, UnavailableReason.NoReading);

            return new CpuTemperatureReading(tempC, SourceName, UnavailableReasonCode: null);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_handle != InvalidHandle && _handle != IntPtr.Zero)
            {
                CloseHandle(_handle);
                _handle = InvalidHandle;
            }
        }
    }
}
