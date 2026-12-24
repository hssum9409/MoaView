namespace Viewer.Core;

public readonly record struct FileMark(int Stars = 0, bool Favorite = false, bool Hold = false);

public sealed record LibraryFilter(MediaKind Kind, int MinStars, bool Favorites, bool Held, string Extensions)
{
    public bool UsesMarks => MinStars > 0 || Favorites || Held;
    public bool Active => Kind != MediaKind.Unknown || UsesMarks || !string.IsNullOrWhiteSpace(Extensions);

    public FolderCatalog Apply(FolderCatalog catalog, IReadOnlyDictionary<string, FileMark> marks)
    {
        if (!Active) return catalog;
        var types = Extensions.Split([',', ';', ' ', '\t', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => "." + s.TrimStart('*', '.')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        var sections = new List<FolderSection>();
        foreach (var group in catalog.Sections)
        {
            int start = paths.Count;
            for (int i = group.Start; i < group.Start + group.Count; i++)
            {
                var path = catalog.Files[i];
                if (Kind != MediaKind.Unknown && MediaLibrary.Classify(path) != Kind) continue;
                if (types.Count != 0 && !types.Contains(Path.GetExtension(path))) continue;
                marks.TryGetValue(path, out var mark);
                if (mark.Stars < MinStars || Favorites && !mark.Favorite || Held && !mark.Hold) continue;
                paths.Add(path);
            }
            if (start != paths.Count) sections.Add(group with { Start = start, Count = paths.Count - start });
        }
        return new(paths.ToArray(), sections.ToArray(), catalog.Unreadable, catalog.CanSearchChildren);
    }
}

public sealed record SavedList(string Name, string[] Roots, bool Recursive, MediaSort Sort, FileStamp Last, int Offset, long Position)
{
    public int Locate(FolderCatalog catalog)
    {
        if (catalog.Files.Length == 0) return -1;
        int exact = Array.FindIndex(catalog.Files, p => string.Equals(p, Last.Path, StringComparison.OrdinalIgnoreCase));
        if (exact >= 0) return exact;
        var directory = catalog.Sections.FirstOrDefault(s =>
            string.Equals(s.Directory, Path.GetDirectoryName(Last.Path), StringComparison.OrdinalIgnoreCase));
        return directory == null ? 0 : directory.Start + Math.Clamp(Offset, 0, directory.Count - 1);
    }

    public long ResumeAt(FileStamp stamp) => stamp == Last && Position > 0 &&
        MediaLibrary.Classify(stamp.Path) is MediaKind.Video or MediaKind.Audio ? Position : 0;

    public SavedList Relink(int index, string replacement)
    {
        if ((uint)index >= Roots.Length) throw new ArgumentOutOfRangeException(nameof(index));
        string old = Path.TrimEndingDirectorySeparator(Roots[index]);
        var roots = (string[])Roots.Clone();
        roots[index] = replacement;
        var file = Last;
        string prefix = Path.EndsInDirectorySeparator(old) ? old : old + Path.DirectorySeparatorChar;
        if (file.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            file = file with { Path = Path.Combine(replacement, file.Path[prefix.Length..]) };
        return this with { Roots = roots, Last = file };
    }
}

public sealed record VideoBookmark(string Name, FileStamp File, long Start, long? End);
