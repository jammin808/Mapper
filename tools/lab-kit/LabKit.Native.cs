// What the lab kit asks Windows for that PowerShell cannot. Compiled by Add-Type at each start: C# 5 and nothing newer, for Windows
// PowerShell 5.1's compiler.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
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
    /// <summary>One display Windows shows a picture on: its number, its rectangle on the desktop in real pixels, its rate and its plug. Nothing
    /// that says which screen it is (a name, an EDID, a path) is read.</summary>
    public sealed class Shown
    {
        public string Name;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public double Hz;
        public uint Plug;
        public bool Mirrored;
    }

    /// <summary>The displays, the power source and the power plan, as Windows says them now.</summary>
    public static class Machine
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Luid
        {
            public uint Low;
            public int High;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Route
        {
            public Luid SourceAdapter;
            public uint SourceId;
            public uint SourceMode;
            public uint SourceStatus;
            public Luid TargetAdapter;
            public uint TargetId;
            public uint TargetMode;
            public uint Plug;
            public uint Rotation;
            public uint Scaling;
            public uint RateTop;
            public uint RateBottom;
            public uint ScanLines;
            public int TargetThere;
            public uint TargetStatus;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct Mode
        {
            [FieldOffset(0)] public uint Kind;
            [FieldOffset(16)] public uint Width;
            [FieldOffset(20)] public uint Height;
            [FieldOffset(28)] public int X;
            [FieldOffset(32)] public int Y;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SourceName
        {
            public uint Kind;
            public uint Size;
            public Luid Adapter;
            public uint Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerStatus
        {
            public byte Line;
            public byte Battery;
            public byte Percent;
            public byte Flag;
            public uint Seconds;
            public uint FullSeconds;
        }

        private const uint OnlyActive = 2;
        private const uint SourceKind = 1;
        private const int BufferTooSmall = 122;

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint routes, out uint modes);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint routeCount, [Out] Route[] routes, ref uint modeCount, [Out] Mode[] modes, IntPtr topology);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int DisplayConfigGetDeviceInfo(ref SourceName name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemPowerStatus(out PowerStatus status);

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        /// <summary>The displays in use. Two screens fed one picture are one source with two routes: each is marked mirrored.</summary>
        public static Shown[] Displays()
        {
            Route[] routes = null;
            Mode[] modes = null;
            uint routeCount = 0;
            uint modeCount = 0;
            int error = BufferTooSmall;
            // A display that comes or goes between the two calls asks for another size: a few tries, never more.
            for (int i = 0; i < 5 && error == BufferTooSmall; i++)
            {
                error = GetDisplayConfigBufferSizes(OnlyActive, out routeCount, out modeCount);
                if (error != 0)
                    break;
                routes = new Route[routeCount];
                modes = new Mode[modeCount];
                error = QueryDisplayConfig(OnlyActive, ref routeCount, routes, ref modeCount, modes, IntPtr.Zero);
            }
            if (error != 0)
                throw new Win32Exception(error);
            List<Shown> shown = new List<Shown>();
            for (int i = 0; i < routeCount; i++)
            {
                Route route = routes[i];
                if (route.SourceMode >= modeCount || modes[route.SourceMode].Kind != SourceKind)
                    throw new InvalidOperationException("a display has no rectangle");
                SourceName name = new SourceName();
                name.Kind = SourceKind;
                name.Size = (uint)Marshal.SizeOf(typeof(SourceName));
                name.Adapter = route.SourceAdapter;
                name.Id = route.SourceId;
                error = DisplayConfigGetDeviceInfo(ref name);
                if (error != 0)
                    throw new Win32Exception(error);
                Mode mode = modes[route.SourceMode];
                Shown one = new Shown();
                one.Name = name.Name.Replace("\\\\.\\", "");
                one.X = mode.X;
                one.Y = mode.Y;
                one.Width = (int)mode.Width;
                one.Height = (int)mode.Height;
                one.Hz = route.RateBottom == 0 ? 0 : (double)route.RateTop / route.RateBottom;
                one.Plug = route.Plug;
                for (int k = 0; k < routeCount; k++)
                    one.Mirrored |= k != i && routes[k].SourceId == route.SourceId
                        && routes[k].SourceAdapter.Low == route.SourceAdapter.Low && routes[k].SourceAdapter.High == route.SourceAdapter.High;
                shown.Add(one);
            }
            return shown.ToArray();
        }

        private delegate bool Look(IntPtr window, IntPtr given);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EnumWindows(Look look, IntPtr given);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int size);

        /// <summary>How many windows of a process show an OpenGL output: the visible ones of the class GLFW gives each it makes. PlayMap
        /// shows an output in a window of its own and hides every other it opens there.</summary>
        public static int Pictures(int process)
        {
            int shown = 0;
            Look look = delegate(IntPtr window, IntPtr given)
            {
                uint owner;
                StringBuilder name = new StringBuilder(64);
                if (GetWindowThreadProcessId(window, out owner) != 0 && owner == (uint)process && IsWindowVisible(window)
                    && GetClassName(window, name, name.Capacity) != 0 && name.ToString() == "GLFW30")
                    shown++;
                return true;
            };
            if (!EnumWindows(look, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return shown;
        }

        /// <summary>Windows' own numbers for the power: the line (0 battery, 1 mains, 255 unknown), then the battery's flags (128 none).</summary>
        public static int[] Power()
        {
            PowerStatus status;
            if (!GetSystemPowerStatus(out status))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return new int[] { status.Line, status.Battery };
        }

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint state);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        /// <summary>Asks Windows to leave the screen on and the machine awake while this thread lives, or lets it go again. It is a
        /// request of this program's, not a setting: it ends with the kit.</summary>
        public static void StayAwake(bool on)
        {
            const uint Continuous = 0x80000000;
            const uint System = 1;
            const uint Display = 2;
            SetThreadExecutionState(on ? Continuous | System | Display : Continuous);
        }

        /// <summary>The process whose window is in front, 0 when Windows names none (a locked screen, a question of its own).</summary>
        public static int InFront()
        {
            uint process;
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out process) == 0)
                return 0;
            return (int)process;
        }

        /// <summary>Asks Windows to bring a window to the front. Windows may refuse; what is in front is read, never assumed.</summary>
        public static void BringForward(IntPtr window)
        {
            SetForegroundWindow(window);
        }

        /// <summary>The active power plan's id. Its name is not read: a person can have typed it.</summary>
        public static string Plan()
        {
            IntPtr scheme;
            uint error = PowerGetActiveScheme(IntPtr.Zero, out scheme);
            if (error != 0)
                throw new Win32Exception((int)error);
            try
            {
                return ((Guid)Marshal.PtrToStructure(scheme, typeof(Guid))).ToString();
            }
            finally
            {
                LocalFree(scheme);
            }
        }
    }

    /// <summary>Looks ten times a second at whose window is in front, on a thread of its own: the gate's reading of the open programs can
    /// take longer than the second each look has to fall in, and must not hold them up. It never moves a window.</summary>
    public sealed class FrontWatch : IDisposable
    {
        private readonly List<long[]> _looks = new List<long[]>();
        private readonly ManualResetEvent _ended = new ManualResetEvent(false);
        private readonly Thread _thread;

        public FrontWatch()
        {
            _thread = new Thread(Look);
            _thread.IsBackground = true;
            _thread.Priority = ThreadPriority.Highest;
            _thread.Start();
        }

        /// <summary>Every look so far: the monotonic nanoseconds (Stopwatch's clock) and the process in front.</summary>
        public long[][] Looks()
        {
            lock (_looks)
                return _looks.ToArray();
        }

        public void Dispose()
        {
            _ended.Set();
            _thread.Join(5000);
        }

        private void Look()
        {
            do
            {
                long at = (long)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency));
                long process = Machine.InFront();
                lock (_looks)
                    _looks.Add(new long[] { at, process });
            }
            while (!_ended.WaitOne(100));
        }
    }
}
