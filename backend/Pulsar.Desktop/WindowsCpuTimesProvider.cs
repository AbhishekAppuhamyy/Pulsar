using System.Runtime.InteropServices;
using Pulsar.Core;

namespace Pulsar.Desktop;

public sealed class WindowsCpuTimesProvider
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;

        public ulong ToUInt64() => ((ulong)HighDateTime << 32) | LowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FileTime idleTime,
        out FileTime kernelTime,
        out FileTime userTime);

    private readonly Lock _gate = new();
    private bool _hasBaseline;
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;

    public void ResetBaseline()
    {
        lock (_gate)
        {
            _hasBaseline = false;
        }
    }

    public double? SampleUsagePercent()
    {
        if (!GetSystemTimes(out FileTime idleFt, out FileTime kernelFt, out FileTime userFt))
            return null;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        lock (_gate)
        {
            if (!_hasBaseline)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasBaseline = true;
                return null;
            }

            double? usage = TelemetryCalculations.CpuUsageFromSystemTimes(
                _prevIdle, _prevKernel, _prevUser,
                idle, kernel, user);

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            return usage;
        }
    }
}
