using System.Collections.Immutable;
using PlayMap.Core.Media.Packages;

namespace PlayMap.Core.Model;

/// <summary>A delivery package the show took in, and which of its library's items the outputs of it are. It is known by its hash: the same
/// name and release with another hash is another package. An item that was removed since is still named here.</summary>
public sealed record MediaPackage(string Id, string Name, int Release, string Hash, ImmutableArray<PackageItem> Items) : IEntity
{
    /// <summary>What people read to each other: "clean release 3 (1a2b 3c4d 5e6f)".</summary>
    public string Words => PackageManifest.IsHash(Hash) ? $"{ShortWords} ({PackageManifest.Short(Hash)})" : ShortWords;

    /// <summary>"clean release 3".</summary>
    public string ShortWords => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Name} release {Release}");
}

/// <summary>One output of a package. <paramref name="Person"/> is the package's word for somebody ("id-1042", "p0001") and never a name.</summary>
public sealed record PackageItem(string Person, int Width, int Height, string MediaId);
