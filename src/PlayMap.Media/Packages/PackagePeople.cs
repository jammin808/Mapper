using System.Text;
using PlayMap.Core.Media.Packages;

namespace PlayMap.Media.Packages;

/// <summary>Who a package's words for people stand for, for one question: whether two releases mean the same person. No name leaves
/// here.</summary>
public sealed class PackagePeople
{
    /// <summary>The people of a package whose list is not here: no number of it is anybody.</summary>
    public static readonly PackagePeople Nobody = new();

    private readonly Dictionary<string, string?> _names = new(StringComparer.Ordinal);

    private PackagePeople()
    {
    }

    /// <summary>Reads the list of people of a package that is here. One that is not as the package lists it names nobody.</summary>
    public static PackagePeople Of(StoredPackage package, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        var people = new PackagePeople();
        var listed = package.Manifest.Files.FirstOrDefault(f => f.Path == PackageManifest.People);
        if (listed.Path is null || listed.Size > PackageLimits.PeopleBytes)
            return people;
        try
        {
            if (new PackageBytes(PackageDisk.Real, null, stop).Listed(package.Folder, listed) is { } bytes)
                people.Take(Rows(Encoding.UTF8.GetString(bytes)));
        }
        catch (Exception ex) when (PackageDisk.Refuses(ex))
        {
            // What cannot be read names nobody, and nobody unnamed is the same as another.
            people._names.Clear();
        }
        return people;
    }

    /// <summary>An id is a person's own in every release; a number is a place in a list, and the same person only where both lists have the same
    /// name there and nowhere else.</summary>
    public bool Same(PackagePeople other, string person)
    {
        ArgumentNullException.ThrowIfNull(other);
        ArgumentNullException.ThrowIfNull(person);
        return person.StartsWith("id-", StringComparison.Ordinal)
            || (_names.GetValueOrDefault(person) is { Length: > 0 } name && other._names.GetValueOrDefault(person) == name);
    }

    private void Take(List<List<string>> rows)
    {
        if (rows.Count == 0 || (rows[0].IndexOf("Number"), rows[0].IndexOf("Name")) is not ( >= 0 and var number, >= 0 and var name))
            return;
        var people = rows.Skip(1).Where(r => r.Count > Math.Max(number, name)).ToList();
        var once = people.CountBy(r => r[name]).Where(n => n.Value == 1).Select(n => n.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var row in people)
        {
            // A number or a name that is there twice is nobody's: another list may have the other of the two at this number.
            if (!_names.TryAdd(row[number], once.Contains(row[name]) ? row[name] : null))
                _names[row[number]] = null;
        }
    }

    /// <summary>Lines of fields between commas. A field in quotes holds commas, line ends, and a quote written twice.</summary>
    private static List<List<string>> Rows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = text.StartsWith('\uFEFF') ? 1 : 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"' && quoted && i + 1 < text.Length && text[i + 1] == '"')
                field.Append(text[++i]);
            else if (c == '"')
                quoted = !quoted;
            else if (quoted || c is not (',' or '\r' or '\n'))
                field.Append(c);
            else if (c != '\r')
            {
                row.Add(field.ToString());
                field.Clear();
                if (c == ',')
                    continue;
                rows.Add(row);
                row = [];
            }
        }
        return rows;
    }
}
