using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PlayMap.Core.Fleet;

namespace PlayMap.Core.Machine;

/// <summary>What the engine's render thread says of itself at the end of a frame: its process, the system counter as it wrote, the frames
/// it has drawn, the pictures its open outputs' displays have taken in all with the counter when that sum or the open count last changed,
/// how many outputs are open (a window the platform says is covered or whose display is off is not), and the GPU's phase and epoch.
/// <see cref="Stamp"/> and <see cref="ShownChanged"/> are <see cref="Stopwatch.GetTimestamp"/>'s, one counter for every process of the
/// machine.</summary>
public readonly record struct EngineBeatRecord(int Pid, long Stamp, long Frames, long ShownFrames, long ShownChanged, int OpenOutputs, GpuPhase Phase, long Epoch);

/// <summary>The heartbeat's layout: one 64-byte record of eight words, a sequence word first. One thread writes it and any may read it,
/// neither waiting for the other: the writer makes the sequence odd, writes the seven words and makes it even; a reader keeps what it read
/// only when the sequence was even and the same before and after, in at most <see cref="ReadTries"/> tries, and otherwise saw nothing. A
/// record no one has written (all zeroes), or of another layout, reads as nothing.</summary>
public static class EngineBeat
{
    public const int Words = 8;
    public const int Bytes = Words * sizeof(long);

    /// <summary>The tries a read makes: the writer is inside a record for well under a microsecond a frame, so a second try meets another
    /// write only when the reader was itself held between its two looks.</summary>
    public const int ReadTries = 4;

    /// <summary>The layout's own number, beside the phase: a record that carries another is not read.</summary>
    public const int Layout = 1;

    /// <summary>Writes a record: the one writer's thread, no allocation, no wait.</summary>
    public static void Write(Span<long> words, in EngineBeatRecord record)
    {
        ref var sequence = ref words[0];
        // The writer is the word's only one, so what it reads is what it wrote; a record a writer left half written is made whole by this.
        var odd = unchecked(sequence | 1);
        Volatile.Write(ref sequence, odd);
        // The odd sequence is seen before any of the words that follow it.
        Interlocked.MemoryBarrier();
        words[1] = Pack(record.OpenOutputs, record.Pid);
        words[2] = record.Stamp;
        words[3] = record.Frames;
        words[4] = record.ShownFrames;
        words[5] = record.ShownChanged;
        words[6] = Pack(Layout, (int)record.Phase);
        words[7] = record.Epoch;
        // Every word is seen before the even sequence.
        Volatile.Write(ref sequence, unchecked(odd + 1));
    }

    /// <summary>The record there now, or false: none written yet, another layout, or a write met in every try.</summary>
    public static bool TryRead(ReadOnlySpan<long> words, out EngineBeatRecord record)
    {
        for (var tries = 0; tries < ReadTries; tries++)
        {
            var before = Volatile.Read(in words[0]);
            if ((before & 1) != 0)
                continue;
            var (open, pid) = Unpack(words[1]);
            var (stamp, frames, shown, changed) = (words[2], words[3], words[4], words[5]);
            var (layout, phase) = Unpack(words[6]);
            var epoch = words[7];
            // Every word is read before the sequence is looked at again.
            Interlocked.MemoryBarrier();
            if (Volatile.Read(in words[0]) != before)
                continue;
            record = new EngineBeatRecord(pid, stamp, frames, shown, changed, open, (GpuPhase)phase, epoch);
            return layout == Layout;
        }
        record = default;
        return false;
    }

    private static long Pack(int high, int low) => ((long)high << 32) | (uint)low;

    private static (int High, int Low) Unpack(long word) => ((int)(word >> 32), unchecked((int)word));
}

/// <summary>The render thread's pen for the heartbeat: made for one process and one thread, it stamps each record from the system counter
/// and keeps when the shown sum or the open count last changed. <see cref="Frame"/> allocates nothing and waits on nothing.</summary>
public sealed class EngineBeatWriter
{
    private readonly EngineBeatMemory _memory;
    private readonly int _pid;
    private readonly Func<long> _counter;
    private long _shown = -1;
    private int _open = -1;
    private long _changed;

    public EngineBeatWriter(EngineBeatMemory memory, int pid, Func<long>? counter = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        _memory = memory;
        _pid = pid;
        _counter = counter ?? Stopwatch.GetTimestamp;
    }

    public void Frame(long frames, long shownFrames, int openOutputs, GpuPhase phase, long epoch)
    {
        var now = _counter();
        if (shownFrames != _shown || openOutputs != _open)
        {
            _shown = shownFrames;
            _open = openOutputs;
            _changed = now;
        }
        EngineBeat.Write(_memory.Words, new EngineBeatRecord(_pid, now, frames, shownFrames, _changed, openOutputs, phase, epoch));
    }
}

/// <summary>The heartbeat's 64 bytes, mapped: a named section a supervisor made (<see cref="Open"/>), or memory of this process alone
/// (<see cref="InProcess"/>). Whoever holds it lets go of it only once the thread that writes or reads it is done.</summary>
public sealed unsafe class EngineBeatMemory : IDisposable
{
    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly long* _words;
    private bool _disposed;

    private EngineBeatMemory(MemoryMappedFile file, MemoryMappedFileAccess access)
    {
        _file = file;
        _view = file.CreateViewAccessor(0, EngineBeat.Bytes, access);
        byte* at = null;
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref at);
        _words = (long*)(at + _view.PointerOffset);
    }

    /// <summary>The record's words.</summary>
    public Span<long> Words
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new Span<long>(_words, EngineBeat.Words);
        }
    }

    /// <summary>Memory no other process sees.</summary>
    public static EngineBeatMemory InProcess() => Map(MemoryMappedFile.CreateNew(null, EngineBeat.Bytes), MemoryMappedFileAccess.ReadWrite);

    /// <summary>The section <paramref name="name"/> (<see cref="SupervisorNames.BeatOf"/>), to write or only to read, kept only when SYSTEM
    /// or administrators made it; or null with why.</summary>
    [SupportedOSPlatform("windows")]
    public static EngineBeatMemory? Open(string name, bool write, out string why)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var rights = MemoryMappedFileRights.ReadPermissions | (write ? MemoryMappedFileRights.ReadWrite : MemoryMappedFileRights.Read);
        MemoryMappedFile? file = null;
        try
        {
            file = MemoryMappedFile.OpenExisting(name, rights);
            var owner = new SectionOwner(file.SafeMemoryMappedFileHandle).Sid;
            if (!SupervisorNames.StopEventOwnerTrusted(owner))
            {
                why = $"{name} was made by {(owner.Length > 0 ? owner : "an owner Windows does not name")}, not by SYSTEM or administrators";
                return null;
            }
            var memory = Map(file, write ? MemoryMappedFileAccess.ReadWrite : MemoryMappedFileAccess.Read);
            file = null;
            why = "";
            return memory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ExternalException)
        {
            why = $"{name} could not be opened: {ex.Message}";
            return null;
        }
        finally
        {
            file?.Dispose();
        }
    }

    private static EngineBeatMemory Map(MemoryMappedFile file, MemoryMappedFileAccess access)
    {
        try
        {
            return new EngineBeatMemory(file, access);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _view.SafeMemoryMappedViewHandle.ReleasePointer();
        _view.Dispose();
        // The name lives while a handle to the section is open, so the file is held for as long as its view.
        _file.Dispose();
    }

    /// <summary>A section's owner, read through its handle.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class SectionOwner(SafeHandle section) : NativeObjectSecurity(false, ResourceType.KernelObject, section, AccessControlSections.Owner)
    {
        public string Sid => (GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier)?.Value ?? "";

        public override Type AccessRightType => typeof(MemoryMappedFileRights);

        public override Type AccessRuleType => typeof(AccessRule);

        public override Type AuditRuleType => typeof(AuditRule);

        public override AccessRule AccessRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited,
            InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type) =>
            throw new NotSupportedException("only the owner is read");

        public override AuditRule AuditRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited,
            InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags) =>
            throw new NotSupportedException("only the owner is read");
    }
}
