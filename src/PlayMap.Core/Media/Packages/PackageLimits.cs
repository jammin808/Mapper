namespace PlayMap.Core.Media.Packages;

/// <summary>What a delivery package may have at most: Patterns' own limits (its docs/PACKAGE.md), and those a node adds.</summary>
public static class PackageLimits
{
    public const int Files = 250_000;

    /// <summary>The longest list, in bytes.</summary>
    public const int ManifestBytes = 128 * 1024 * 1024;

    /// <summary>How deep a list's objects and arrays go.</summary>
    public const int Depth = 8;

    public const int People = 9_999;

    public const int Sizes = 8;

    /// <summary>The most outputs a node takes in; the contract allows more.</summary>
    public const int Outputs = 1_000;

    /// <summary>The largest <c>people.csv</c> a node keeps in memory; the contract names none.</summary>
    public const int PeopleBytes = 4 * 1024 * 1024;

    public const int ApprovalBytes = 4096;

    /// <summary>The longest full path a program on Windows opens whatever its settings. It holds on every system: a node's folders move.</summary>
    public const int FullPath = 259;

    internal const int Releases = 99_999;

    /// <summary>Five digits is what a picture's name holds.</summary>
    internal const int Frames = 99_999;

    internal const int SmallestSide = 16;
    internal const int LargestSide = 8192;
    internal const long LargestPixels = 33_177_600;

    /// <summary>The longest text that is no path, in UTF-16 units.</summary>
    internal const int Text = 1_000;

    internal const int Name = 64;

    internal const int Approver = 80;

    /// <summary>The most notes and the most fonts, and the most fields of one object.</summary>
    internal const int Rows = 10_000;

    /// <summary>The most unknown fields that are named.</summary>
    internal const int Unknown = 20;

    /// <summary>The largest whole number every reader of JSON has exactly.</summary>
    internal const long Number = 9_007_199_254_740_991;

    /// <summary>The longest list the set in a package has of itself, in bytes.</summary>
    public static int SetListBytes(int files) => (int)Math.Min(ManifestBytes, 1_048_576 + 1024L * files);

    /// <summary>The most words, numbers and brackets in that list.</summary>
    internal static long SetListTokens(int files) => 10_000 + 20L * files;
}
