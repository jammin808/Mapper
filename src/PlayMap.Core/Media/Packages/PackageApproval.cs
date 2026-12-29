namespace PlayMap.Core.Media.Packages;

/// <summary>What stands beside a package that says somebody approved it.</summary>
public enum PackageStanding
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>It names this package, and every byte of the package was just read and is as listed.</summary>
    Approved,

    /// <summary>It names this package, whose files were not all read or are not as listed.</summary>
    Unproved,

    ForAnother,

    /// <summary>A file of that name that is no whole approval.</summary>
    Unreadable,
}

/// <summary>Somebody's word for a package, by its hash. A note and not a signature. Who gave it is looked at and not kept, so it can reach no
/// STATE, journal or reply.</summary>
public sealed record PackageApproval(string Package, DateTime At)
{
    /// <summary>What an approval's bytes say; null where they are no whole one. Never throws for what is in them.</summary>
    public static PackageApproval? Read(ReadOnlySpan<byte> bytes) => new PackageManifestReader(CancellationToken.None).Approval(bytes);

    /// <summary>What an approval's bytes say of the package with this hash, before its files are looked at.</summary>
    public static PackageStanding Of(ReadOnlySpan<byte> bytes, string package) =>
        Read(bytes) is not { } approval ? PackageStanding.Unreadable : approval.Package == package ? PackageStanding.Unproved : PackageStanding.ForAnother;
}
