using System.Runtime.InteropServices;

namespace Pulsar.Desktop;

public sealed record PhysicalMemoryReading(
    long TotalBytes,
    long AvailableBytes,
    long UsedBytes);

public static class WindowsMemoryProvider
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint DwLength;
        public uint DwMemoryLoad;
        public ulong UllTotalPhys;
        public ulong UllAvailPhys;
        public ulong UllTotalPageFile;
        public ulong UllAvailPageFile;
        public ulong UllTotalVirtual;
        public ulong UllAvailVirtual;
        public ulong UllAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    public static bool TryRead(out PhysicalMemoryReading? reading)
    {
        reading = null;
        var status = new MemoryStatusEx { DwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status) || status.UllTotalPhys == 0)
            return false;

        long total = (long)Math.Min(status.UllTotalPhys, (ulong)long.MaxValue);
        long avail = (long)Math.Min(status.UllAvailPhys, (ulong)total);
        long used = Math.Max(0L, total - avail);
        reading = new PhysicalMemoryReading(total, avail, used);
        return true;
    }
}
