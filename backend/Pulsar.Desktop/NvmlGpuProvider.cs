using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Pulsar.Desktop;

public sealed record NvmlGpuReading(
    int Index,
    string Name,
    double? UsagePct,
    double? TempC);

public sealed class NvmlGpuProvider : IDisposable
{
    private const int NvmlSuccess = 0;
    private const uint NvmlTemperatureGpu = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlShutdownDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetCountDelegate(out uint deviceCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexDelegate(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetNameDelegate(IntPtr device, byte[] name, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetUtilizationRatesDelegate(IntPtr device, out NvmlUtilization utilization);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetTemperatureDelegate(IntPtr device, uint sensorType, out uint temp);

    private IntPtr _libraryHandle;
    private bool _initialized;
    private NvmlShutdownDelegate? _shutdown;
    private NvmlDeviceGetCountDelegate? _getCount;
    private NvmlDeviceGetHandleByIndexDelegate? _getHandle;
    private NvmlDeviceGetNameDelegate? _getName;
    private NvmlDeviceGetUtilizationRatesDelegate? _getUtilization;
    private NvmlDeviceGetTemperatureDelegate? _getTemperature;

    public NvmlGpuProvider()
    {
        TryInitialize();
    }

    public bool IsAvailable => _initialized;

    public IReadOnlyList<NvmlGpuReading> ReadAll()
    {
        if (!_initialized || _getCount is null || _getHandle is null || _getName is null)
            return Array.Empty<NvmlGpuReading>();

        if (_getCount(out uint count) != NvmlSuccess || count == 0)
            return Array.Empty<NvmlGpuReading>();

        var results = new List<NvmlGpuReading>((int)count);
        byte[] nameBuffer = new byte[128];

        for (uint i = 0; i < count; i++)
        {
            if (_getHandle(i, out IntPtr handle) != NvmlSuccess || handle == IntPtr.Zero)
                continue;

            Array.Clear(nameBuffer);
            string name = _getName(handle, nameBuffer, (uint)nameBuffer.Length) == NvmlSuccess
                ? ReadNullTerminatedUtf8(nameBuffer)
                : $"NVIDIA GPU #{i}";

            double? usage = null;
            if (_getUtilization is not null && _getUtilization(handle, out NvmlUtilization util) == NvmlSuccess)
                usage = util.Gpu;

            double? temp = null;
            if (_getTemperature is not null && _getTemperature(handle, NvmlTemperatureGpu, out uint tempC) == NvmlSuccess)
                temp = tempC;

            results.Add(new NvmlGpuReading((int)i, name, usage, temp));
        }

        return results;
    }

    private void TryInitialize()
    {
        string[] candidatePaths =
        [
            "nvml.dll",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll")
        ];

        foreach (string path in candidatePaths)
        {
            if (NativeLibrary.TryLoad(path, out IntPtr handle))
            {
                _libraryHandle = handle;
                break;
            }
        }

        if (_libraryHandle == IntPtr.Zero)
            return;

        try
        {
            var init = GetExport<NvmlInitDelegate>("nvmlInit_v2") ?? GetExport<NvmlInitDelegate>("nvmlInit");
            _shutdown = GetExport<NvmlShutdownDelegate>("nvmlShutdown");
            _getCount = GetExport<NvmlDeviceGetCountDelegate>("nvmlDeviceGetCount_v2")
                ?? GetExport<NvmlDeviceGetCountDelegate>("nvmlDeviceGetCount");
            _getHandle = GetExport<NvmlDeviceGetHandleByIndexDelegate>("nvmlDeviceGetHandleByIndex_v2")
                ?? GetExport<NvmlDeviceGetHandleByIndexDelegate>("nvmlDeviceGetHandleByIndex");
            _getName = GetExport<NvmlDeviceGetNameDelegate>("nvmlDeviceGetName");
            _getUtilization = GetExport<NvmlDeviceGetUtilizationRatesDelegate>("nvmlDeviceGetUtilizationRates");
            _getTemperature = GetExport<NvmlDeviceGetTemperatureDelegate>("nvmlDeviceGetTemperature");

            if (init is not null && _getCount is not null && _getHandle is not null && _getName is not null)
            {
                _initialized = init() == NvmlSuccess;
            }
        }
        catch
        {
            _initialized = false;
        }
    }

    private T? GetExport<T>(string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(_libraryHandle, name, out IntPtr proc))
            return null;

        return Marshal.GetDelegateForFunctionPointer<T>(proc);
    }

    private static string ReadNullTerminatedUtf8(byte[] buffer)
    {
        int length = Array.IndexOf(buffer, (byte)0);
        if (length < 0) length = buffer.Length;
        return Encoding.UTF8.GetString(buffer, 0, length).Trim();
    }

    public void Dispose()
    {
        if (_initialized)
        {
            _initialized = false;
            try { _shutdown?.Invoke(); }
            catch { }
        }

        if (_libraryHandle != IntPtr.Zero)
        {
            NativeLibrary.Free(_libraryHandle);
            _libraryHandle = IntPtr.Zero;
        }
    }
}
