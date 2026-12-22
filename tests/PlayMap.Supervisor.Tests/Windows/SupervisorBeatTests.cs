using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PlayMap.Core.Fleet;
using PlayMap.Core.Machine;
using PlayMap.Supervisor.Policy;
using PlayMap.Supervisor.Windows;

namespace PlayMap.Supervisor.Tests.Windows;

/// <summary>The heartbeat section on Windows, with a supervisor this test runs under names of its own: who may do what to it, one made
/// beforehand or by another account never used, and the two promises held end to end through the real section — an engine whose shown
/// frames stand still is asked to stop, and a supervisor held for longer than every limit stops nothing.</summary>
[SupportedOSPlatform("windows")]
public sealed class SupervisorBeatTests
{
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>A section's owner and access list, read through its handle.</summary>
    private sealed class SectionSecurity(SafeHandle section) : NativeObjectSecurity(false, ResourceType.KernelObject, section, AccessControlSections.Access | AccessControlSections.Owner)
    {
        public sealed class Rule(IdentityReference who, int mask, AccessControlType type) : AccessRule(who, mask, false, InheritanceFlags.None, PropagationFlags.None, type)
        {
            public int Rights => AccessMask;
        }

        public string Owner => GetOwner(typeof(SecurityIdentifier))?.Value ?? "";

        public List<Rule> Rules => GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<Rule>().ToList();

        public override Type AccessRightType => typeof(MemoryMappedFileRights);

        public override Type AccessRuleType => typeof(Rule);

        public override Type AuditRuleType => typeof(AuditRule);

        public override AccessRule AccessRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags,
            PropagationFlags propagationFlags, AccessControlType type) => new Rule(identityReference, accessMask, type);

        public override AuditRule AuditRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags,
            PropagationFlags propagationFlags, AuditFlags flags) => throw new NotSupportedException();
    }

    private static string FreezeRule(EngineIdentityWindowsTests.Place place) =>
        SupervisorStatus.Parse(File.ReadAllText(Path.Combine(place.Folder, SupervisorStatus.FileName)))!.FreezeRule;

    private const int ReadOnly = (int)(MemoryMappedFileRights.Read | MemoryMappedFileRights.ReadPermissions);
    private const int ReadAndWrite = (int)(MemoryMappedFileRights.ReadWrite | MemoryMappedFileRights.ReadPermissions);

    [WindowsFact]
    public Task TheShowUserMayWriteTheSectionAdministratorsMayReadItAndNobodyMayChangeTheList() => AssertListAsync(named: true);

    [WindowsFact]
    public Task WithNoShowUserNamedAnySignedInUserMayWriteTheSection() => AssertListAsync(named: false);

    private static async Task AssertListAsync(bool named)
    {
        using var place = new EngineIdentityWindowsTests.Place();
        using var engines = new SupervisorStopTests.Helpers();
        using var host = place.Host(engines.Launch, showUser: named ? null : "");
        host.Prepare();
        await host.StepAsync(CancellationToken.None);

        var name = SupervisorNames.BeatOf(engines.StopEventName(0, place));
        using var section = MemoryMappedFile.OpenExisting(name, (MemoryMappedFileRights)ReadOnly);
        var security = new SectionSecurity(section.SafeMemoryMappedFileHandle);
        if (Elevated)
            Assert.True(SupervisorNames.StopEventOwnerTrusted(security.Owner), security.Owner);
        var rules = security.Rules;
        Assert.All(rules, r => Assert.Equal(AccessControlType.Allow, r.AccessControlType));
        var engine = named ? WindowsIdentity.GetCurrent().User!.Value : "S-1-5-4";
        Assert.Equal(
            new Dictionary<string, int>
            {
                [engine] = ReadAndWrite,
                [Administrators.Value] = ReadOnly,
                ["S-1-5-18"] = ReadOnly,
                ["S-1-3-4"] = (int)MemoryMappedFileRights.ReadPermissions,   // OWNER RIGHTS: its owner may read the list and not change it
            },
            rules.ToDictionary(r => r.IdentityReference.Value, r => r.Rights));
        // The owner this test's process is among may not open it to change the list.
        Assert.ThrowsAny<UnauthorizedAccessException>(() => MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ChangePermissions));
        Assert.ThrowsAny<UnauthorizedAccessException>(() => MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.TakeOwnership));
    }

    [WindowsFact]
    public void ASectionAnotherAccountMadeIsNotReadOrWritten()
    {
        // One of the section's name and size that this account owns under its own SID (as a standard user's would be): neither the
        // engine nor the supervisor takes it.
        var user = WindowsIdentity.GetCurrent().User!;
        var name = @"Local\PlayMap-Engine-Beat-Test-" + Guid.NewGuid().ToString("N");
        using var made = MemoryMappedFile.CreateNew(name, EngineBeat.Bytes);
        using (var owned = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.FullControl))
        {
            var security = new Reowned(owned.SafeMemoryMappedFileHandle);
            security.GiveTo(user, owned.SafeMemoryMappedFileHandle);
        }
        foreach (var write in new[] { true, false })
        {
            Assert.Null(EngineBeatMemory.Open(name, write, out var why));
            Assert.Equal($"{name} was made by {user.Value}, not by SYSTEM or administrators", why);
        }
        Assert.Null(EngineBeatMemory.Open(name + "-none", write: true, out var none));
        Assert.StartsWith(name + "-none could not be opened: ", none, StringComparison.Ordinal);
    }

    /// <summary>A section whose owner is set through its handle.</summary>
    private sealed class Reowned(SafeHandle section) : NativeObjectSecurity(false, ResourceType.KernelObject, section, AccessControlSections.Owner)
    {
        public void GiveTo(SecurityIdentifier owner, SafeHandle handle)
        {
            SetOwner(owner);
            Persist(handle, AccessControlSections.Owner);
        }

        public override Type AccessRightType => typeof(MemoryMappedFileRights);

        public override Type AccessRuleType => typeof(AccessRule);

        public override Type AuditRuleType => typeof(AuditRule);

        public override AccessRule AccessRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags,
            PropagationFlags propagationFlags, AccessControlType type) => throw new NotSupportedException();

        public override AuditRule AuditRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags,
            PropagationFlags propagationFlags, AuditFlags flags) => throw new NotSupportedException();
    }

    [WindowsFact]
    public async Task AFrozenEngineIsAskedToStopAndAHeldSupervisorStopsNothing()
    {
        // Only a section administrators own is read, and only an elevated caller's is theirs.
        if (!Elevated)
            return;
        using var place = new EngineIdentityWindowsTests.Place();
        using var engines = new SupervisorStopTests.Helpers();
        using var host = place.Host(engines.Launch);
        host.Prepare();
        await host.StepAsync(CancellationToken.None);
        var stopName = engines.StopEventName(0, place);
        using var stopEvent = engines.StopEvent(0, place);
        using var memory = EngineBeatMemory.Open(SupervisorNames.BeatOf(stopName), write: true, out var why);
        Assert.Equal("", why);
        Assert.NotNull(memory);

        // The engine's frames, drawn by a thread of this test in the engine's name; frozen, it goes on writing the same count.
        var frozen = false;
        var ended = false;
        var engine = new Thread(() =>
        {
            var pen = new EngineBeatWriter(memory, engines.Pid(0));
            long frames = 0, shown = 0;
            while (!Volatile.Read(ref ended))
            {
                if (!Volatile.Read(ref frozen))
                    shown++;
                pen.Frame(++frames, shown, 1, GpuPhase.Running, 0);
                Thread.Sleep(5);
            }
        }) { IsBackground = true };
        engine.Start();
        try
        {
            async Task StepsAsync(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    await Task.Delay(500);
                    await host.StepAsync(CancellationToken.None);
                }
            }
            await StepsAsync(4);
            Assert.Equal(SupervisorState.Running, host.State);
            Assert.StartsWith("active: ", FreezeRule(place), StringComparison.Ordinal);

            // The supervisor held for longer than the silent time, no step run in it: nothing is stopped by it or after it.
            Thread.Sleep(TimeSpan.FromSeconds(11));
            await host.StepAsync(CancellationToken.None);
            await StepsAsync(4);
            Assert.Equal(SupervisorState.Running, host.State);
            Assert.False(stopEvent.WaitOne(0));
            Assert.Contains("the supervisor was held: ", place.Log(), StringComparison.Ordinal);

            Volatile.Write(ref frozen, true);
            for (var i = 0; i < 40 && host.State == SupervisorState.Running; i++)
                await StepsAsync(1);
            Assert.Equal(SupervisorState.Stopping, host.State);
            Assert.True(stopEvent.WaitOne(0));
            Assert.Contains("to stop: frozen: shown frames stood at ", place.Log(), StringComparison.Ordinal);
        }
        finally
        {
            Volatile.Write(ref ended, true);
            engine.Join();
        }
    }

    [WindowsFact]
    public async Task ARecordThatNamesAnotherProcessIsNotThisEngines()
    {
        if (!Elevated)
            return;
        using var place = new EngineIdentityWindowsTests.Place();
        using var engines = new SupervisorStopTests.Helpers();
        using var host = place.Host(engines.Launch);
        host.Prepare();
        await host.StepAsync(CancellationToken.None);
        using var memory = EngineBeatMemory.Open(SupervisorNames.BeatOf(engines.StopEventName(0, place)), write: true, out _);
        Assert.NotNull(memory);
        var pen = new EngineBeatWriter(memory, engines.Pid(0) + 1);
        pen.Frame(1, 1, 1, GpuPhase.Running, 0);
        await host.StepAsync(CancellationToken.None);
        Assert.Equal(SupervisorCore.WaitsForBeat, FreezeRule(place));
        new EngineBeatWriter(memory, engines.Pid(0)).Frame(2, 1, 1, GpuPhase.Running, 0);
        await host.StepAsync(CancellationToken.None);
        Assert.StartsWith("active: ", FreezeRule(place), StringComparison.Ordinal);

        // The supervisor gone, the engine's own handle keeps the section: the next supervisor finds the record under the same name.
        var name = SupervisorNames.BeatOf(engines.StopEventName(0, place));
        host.Dispose();
        using var next = EngineBeatMemory.Open(name, write: false, out var why);
        Assert.Equal("", why);
        Assert.True(EngineBeat.TryRead(next!.Words, out var kept));
        Assert.Equal((engines.Pid(0), 2L), (kept.Pid, kept.Frames));
    }
}
