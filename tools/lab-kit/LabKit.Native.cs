// What the lab kit asks Windows for that PowerShell cannot. Compiled by Add-Type at each start: C# 5 and nothing newer, for Windows
// PowerShell 5.1's compiler.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace LabKit
{
    /// <summary>A Windows job object: every program the kit starts goes into one, with whatever that program starts. Stop ends those and
    /// nothing else, whatever their process ids are by then, and Windows does the same if the kit's own window is closed.</summary>
    public sealed class Job : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public ulong ReadOperations;
            public ulong WriteOperations;
            public ulong OtherOperations;
            public ulong ReadBytes;
            public ulong WriteBytes;
            public ulong OtherBytes;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        private const int ExtendedLimitInformation = 9;
        private const uint KillOnClose = 0x2000;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr security, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(IntPtr job, uint exitCode);

        [StructLayout(LayoutKind.Sequential)]
        private struct Counts
        {
            public long UserTime;
            public long KernelTime;
            public long PeriodUserTime;
            public long PeriodKernelTime;
            public uint PageFaults;
            public uint Processes;
            public uint Active;
            public uint Terminated;
        }

        private const int BasicAccountingInformation = 1;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int kind, out Counts counts, int size, IntPtr written);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool inside);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private IntPtr _handle;

        public Job()
        {
            _handle = CreateJobObjectW(IntPtr.Zero, null);
            if (_handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            ExtendedLimits limits = new ExtendedLimits();
            limits.Basic.LimitFlags = KillOnClose;
            if (!SetInformationJobObject(_handle, ExtendedLimitInformation, ref limits, Marshal.SizeOf(typeof(ExtendedLimits))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public void Add(IntPtr process)
        {
            if (!AssignProcessToJobObject(_handle, process))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        /// <summary>Whether a program is one of this job's: one the kit started, or one that such a program started.</summary>
        public bool Holds(IntPtr process)
        {
            bool inside;
            if (!IsProcessInJob(process, _handle, out inside))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return inside;
        }

        /// <summary>Ends every program of the job and waits for the last to be gone, ten seconds at most: Windows only begins to end a
        /// program when it is told to, and one that is still ending holds its files and refuses to be ended again.</summary>
        public void Stop()
        {
            if (!TerminateJobObject(_handle, 1))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Stopwatch clock = Stopwatch.StartNew();
            Counts counts;
            while (QueryInformationJobObject(_handle, BasicAccountingInformation, out counts, Marshal.SizeOf(typeof(Counts)), IntPtr.Zero)
                && counts.Active > 0 && clock.ElapsedMilliseconds < 10000)
                Thread.Sleep(20);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
                CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
