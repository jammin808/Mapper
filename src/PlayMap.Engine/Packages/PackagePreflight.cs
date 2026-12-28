using System.Collections.Immutable;
using PlayMap.Core.Bus;
using PlayMap.Core.Media.Packages;
using PlayMap.Core.Model;
using PlayMap.Core.Preflight;
using PlayMap.Engine.Host;
using PlayMap.Engine.Optimise;
using PlayMap.Engine.Show;
using PlayMap.Media.Packages;

namespace PlayMap.Engine.Packages;

/// <summary>What the show uses of one of its packages on this node.</summary>
/// <param name="Here">Its files; null when they are not here.</param>
/// <param name="Titles">The titles in use that this package answers for. One that no release changed is in several, and one of them answers: one
/// that is here before one that is not, then an approved one, then the last taken in.</param>
/// <param name="NeedsPictures">One of these titles plays from its pictures on this node, and not from a version.</param>
/// <param name="Playing">The folders in it whose pictures the show plays from here, also of a title that another answers for.</param>
internal sealed record PackageUse(MediaPackage Package, StoredPackage? Here, ImmutableArray<PackageItem> Titles, bool NeedsPictures, ImmutableArray<string> Playing)
{
    public static bool IsApproved(PackageStanding standing) => standing is PackageStanding.Approved or PackageStanding.Unproved;

    /// <summary>The show's packages in its order. No disk.</summary>
    public static ImmutableArray<PackageUse> Of(MediaBackend? media, Project show)
    {
        var used = MediaCheck.UsedMedia(show);
        used.IntersectWith(show.Packages.SelectMany(k => k.Items).Select(i => i.MediaId));
        // Those of them that play from their pictures here.
        var pictures = media is null ? [] : show.Media.Where(m => used.Contains(m.Id) && SequenceHere.Played(media, m) is null)
            .DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.ContentHash, StringComparer.Ordinal);
        var uses = show.Packages.Select(k => new PackageUse(k, media?.Packages.Packages.FirstOrDefault(s => s.Manifest.Hash == k.Hash), [], false, [])).ToArray();
        var answered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in Enumerable.Range(0, uses.Length).OrderByDescending(n => uses[n].Here is not { } here ? 0 : IsApproved(here.Standing) ? 2 : 1).ThenByDescending(n => n))
        {
            var (its, here) = (uses[n].Package.Items.Where(i => used.Contains(i.MediaId)).ToList(), uses[n].Here);
            ImmutableArray<PackageItem> titles = [.. its.Where(i => answered.Add(i.MediaId))];
            uses[n] = uses[n] with
            {
                Titles = titles,
                NeedsPictures = titles.Any(i => pictures.ContainsKey(i.MediaId)),
                Playing = here is null ? [] : [.. its.Select(i => (i.MediaId, Output: new PackageOutput(i.Person, i.Width, i.Height)))
                    .Where(i => pictures.TryGetValue(i.MediaId, out var hash) && media!.Packages.TryFind(hash, out var at) && at == here.PlaceOf(i.Output)).Select(i => i.Output.Folder + "/")],
            };
        }
        return [.. uses];
    }
}

/// <summary>Preflight's rows for the packages whose titles the show uses: whether each is here, as its list says (names and sizes; at full depth
/// every byte), and approved. Red only where pictures the show would play are not here or not the ones listed. A package that another answers for has
/// a row only where the pictures that play from it are not the ones listed.</summary>
public sealed class PackagePreflight : IPreflightCheck
{
    public string Section => "packages";

    public PreflightDepth MinDepth => PreflightDepth.Quick;

    public TimeSpan Budget { get; init; } = TimeSpan.FromSeconds(10);

    public Task<IReadOnlyList<PreflightRow>> RunAsync(PreflightContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var services = context.Engine.Services;
        var rows = new List<PreflightRow>();
        if (services.Media is not MediaBackend media)
            return Task.FromResult<IReadOnlyList<PreflightRow>>(rows);
        foreach (var use in PackageUse.Of(media, context.Engine.Store.Project).Where(u => u.Titles.Length + u.Playing.Length > 0))
        {
            var (light, value, words) = Look(media, use, context.Depth, ct);
            if (use.Titles.Length > 0 || light == Light.Red)
                rows.Add(new PreflightRow("package:" + use.Package.Id, services.Settings.Name, Section, use.Package.ShortWords, light, value, words, null));
        }
        return Task.FromResult<IReadOnlyList<PreflightRow>>(rows);
    }

    private static (Light Light, string Value, string Words) Look(MediaBackend media, PackageUse use, PreflightDepth depth, CancellationToken stop)
    {
        if (use.Here is not { } here)
            return media.Packages.IsRead ? (use.NeedsPictures ? Light.Red : Light.Amber, "missing", MediaBackend.NotHere(use.Package))
                : (Light.Amber, "looking", "this node still reads its packages: run the preflight again in a moment");
        var bad = use.Playing.Length > 0 ? Light.Red : Light.Amber;
        var seen = depth == PreflightDepth.Full ? PackageCheck.Whole(here.Folder, null, stop) : PackageCheck.Quick(here.Folder, stop);
        if (seen.State is not (PackageState.Valid or PackageState.Complete))
            return (seen.State == PackageState.Differs && (seen.Found > seen.Findings.Length || seen.Findings.Any(OfThose)) ? bad : Light.Amber, "not as listed", seen.Words);
        if (seen.Manifest!.Hash != use.Package.Hash)
            return (bad, "another package", "another package is in its folder: import it again");
        var approved = PackageUse.IsApproved(seen.Standing);
        return (approved ? Light.Green : Light.Amber, approved ? "approved" : "not approved", $"{seen.Words}; {EngineCore.ApprovalWords(seen.Standing)}");

        bool OfThose(PackageFinding f) => f.Code != PackageFinding.Extra && use.Playing.Any(p => f.Path.StartsWith(p, StringComparison.Ordinal));
    }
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
