using PlayMap.Core.Bus;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Show;
using PlayMap.Media.Packages;

namespace PlayMap.Engine.Packages;

/// <summary>Preflight's rows for the packages whose titles the show uses: whether each is here, as its list says (names and sizes; at full depth
/// every byte), and approved. Red only where pictures the show would play are not here or not the ones listed.</summary>
public sealed class PackagePreflight : IPreflightCheck
{
    public string Section => "packages";

    public PreflightDepth MinDepth => PreflightDepth.Quick;

    public TimeSpan Budget { get; init; } = TimeSpan.FromSeconds(10);

    public Task<IReadOnlyList<PreflightRow>> RunAsync(PreflightContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (services, show) = (context.Engine.Services, context.Engine.Store.Project);
        var rows = new List<PreflightRow>();
        if (services.Media is not MediaBackend media)
            return Task.FromResult<IReadOnlyList<PreflightRow>>(rows);
        var used = MediaCheck.UsedMedia(show);
        foreach (var package in show.Packages.Where(k => k.Items.Any(i => used.Contains(i.MediaId))))
        {
            var (light, value, words) = Look(media, show, package, used, context.Depth, ct);
            rows.Add(new PreflightRow("package:" + package.Id, services.Settings.Name, Section, package.ShortWords, light, value, words, null));
        }
        return Task.FromResult<IReadOnlyList<PreflightRow>>(rows);
    }

    private static (Light Light, string Value, string Words) Look(MediaBackend media, Project show, MediaPackage package, HashSet<string> used, PreflightDepth depth, CancellationToken stop)
    {
        var shown = PlayedFromPictures(media, show, package, used);
        var bad = shown.Count > 0 ? Light.Red : Light.Amber;
        if (media.Packages.Packages.FirstOrDefault(s => s.Manifest.Hash == package.Hash) is not { } here)
            return media.Packages.IsRead ? (bad, "missing", MediaBackend.NotHere(package))
                : (Light.Amber, "looking", "this node still reads its packages: run the preflight again in a moment");
        var seen = depth == PreflightDepth.Full ? PackageCheck.Whole(here.Folder, null, stop) : PackageCheck.Quick(here.Folder, stop);
        if (seen.State is not (PackageState.Valid or PackageState.Complete))
            return (seen.State == PackageState.Differs && (seen.Found > seen.Findings.Length || seen.Findings.Any(OfThose)) ? bad : Light.Amber, "not as listed", seen.Words);
        if (seen.Manifest!.Hash != package.Hash)
            return (bad, "another package", "another package is in its folder: import it again");
        var approved = seen.Standing is PackageStanding.Approved or PackageStanding.Unproved;
        return (approved ? Light.Green : Light.Amber, approved ? "approved" : "not approved", $"{seen.Words}; {EngineCore.ApprovalWords(seen.Standing)}");

        bool OfThose(PackageFinding f) => f.Code != PackageFinding.Extra
            && shown.Exists(i => f.Path.StartsWith(new PackageOutput(i.Person, i.Width, i.Height).Folder + "/", StringComparison.Ordinal));
    }

    /// <summary>The titles in use whose own pictures play on this node: one that plays from a version of it does not need them here.</summary>
    internal static List<PackageItem> PlayedFromPictures(MediaBackend media, Project show, MediaPackage package, HashSet<string> used) =>
        [.. package.Items.Where(i => used.Contains(i.MediaId) && show.FindMedia(i.MediaId) is { } m && SequenceHere.Played(media, m) is null)];
}

/// <summary>The packages' part of the exe: their preflight check in the services; nothing to start.</summary>
internal sealed class PackageExtension : IEngineExtension
{
    public static readonly EngineExtensionFactory Factory = _ => new PackageExtension();

    public string Name => "packages";

    public EngineServices Configure(EngineServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services with { PreflightChecks = [.. services.PreflightChecks, new PackagePreflight()] };
    }

    public Task StartAsync(EngineCore engine, CancellationToken ct) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
