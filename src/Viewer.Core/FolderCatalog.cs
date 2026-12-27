using System.IO.Enumeration;

namespace Viewer.Core;

public sealed record FolderSection(string Root, string Directory, int Start, int Count);

public sealed record FolderCatalog(string[] Files, FolderSection[] Sections, string[] Unreadable, bool CanSearchChildren = false)
{
    public static readonly FolderCatalog Empty = new([], [], []);

    public int SectionAt(int index)
    {
        if ((uint)index >= (uint)Files.Length) return -1;
        int lo = 0, hi = Sections.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;
            var section = Sections[mid];
            if (index < section.Start) hi = mid - 1;
            else if (index >= section.Start + section.Count) lo = mid + 1;
            else return mid;
        }
        return -1;
    }

    // Each selection is natural-sorted once. Subsequent additions append to
    // the user's existing order, and drag/picker duplicates keep the first path.
    public static string[] Normalize(IEnumerable<string> folders) => folders
        .Select(Path.TrimEndingDirectorySeparator)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(MediaLibrary.Names).ToArray();

    public static string? FindSibling(string current, int direction, bool wrap, CancellationToken token, bool audioOnly = false)
    {
        if (direction is not (-1 or 1) || Directory.GetParent(current) is not { } parent) return null;
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
        };
        var folders = new List<string> { current };
        foreach (var directory in parent.EnumerateDirectories("*", options))
        {
            token.ThrowIfCancellationRequested();
            if (!string.Equals(directory.FullName, current, StringComparison.OrdinalIgnoreCase)) folders.Add(directory.FullName);
        }
        folders.Sort(MediaLibrary.Names);
        int first = folders.IndexOf(current);
        for (int i = 1; i < folders.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            int index = first + direction * i;
            if (!wrap && (uint)index >= (uint)folders.Count) break;
            var path = folders[(index + folders.Count) % folders.Count];
            try
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", options))
                {
                    token.ThrowIfCancellationRequested();
                    if (MediaLibrary.IsCandidate(file, audioOnly)) return path;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    public static FolderCatalog Read(string[] roots, bool recursive, MediaSort sort, CancellationToken token) =>
        Read(roots, recursive, sort, token, audioOnly: false);

    public static FolderCatalog Read(string[] roots, bool recursive, MediaSort sort, CancellationToken token, bool audioOnly)
    {
        var files = new List<string>();
        var sections = new List<FolderSection>();
        var unreadable = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        bool childrenAvailable = false;
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            BufferSize = 16 * 1024,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
        };
        foreach (var root in roots)
        {
            pending.Push(root);
            while (pending.TryPop(out var directory))
            {
                token.ThrowIfCancellationRequested();
                if (!seen.Add(directory)) continue;
                try
                {
                    var children = recursive ? new List<string>() : null;
                    // Read names and sort keys in the same enumeration. Materialize
                    // full paths only for media and children we will visit.
                    var entries = new FileSystemEnumerable<(string Path, long Key)>(directory,
                        (ref FileSystemEntry file) => (file.ToFullPath(), sort switch
                        {
                            MediaSort.Newest or MediaSort.Oldest => file.LastWriteTimeUtc.Ticks,
                            MediaSort.Biggest or MediaSort.Smallest => file.Length,
                            _ => 0
                        }), options)
                    {
                        ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                        {
                            token.ThrowIfCancellationRequested();
                            if (!entry.IsDirectory) return MediaLibrary.IsCandidate(entry.FileName, audioOnly);
                            if ((entry.Attributes & FileAttributes.ReparsePoint) == 0)
                            {
                                if (children == null) childrenAvailable = true;
                                else children.Add(entry.ToFullPath());
                            }
                            return false;
                        }
                    };
                    var items = entries.ToList();
                    if (items.Count > 0)
                    {
                        int nameStart = items[0].Path.LastIndexOf(Path.DirectorySeparatorChar) + 1;
                        int Compare((string Path, long Key) a, (string Path, long Key) b)
                        {
                            int order = sort is MediaSort.Newest or MediaSort.Biggest ?
                                b.Key.CompareTo(a.Key) : a.Key.CompareTo(b.Key);
                            return order != 0 ? order : MediaLibrary.CompareNames(a.Path, b.Path, nameStart);
                        }
                        // Camera sequences are often already ordered, but the filesystem
                        // does not guarantee it. Sort as soon as we see an inversion.
                        for (int i = 1; i < items.Count; i++)
                        {
                            if (Compare(items[i - 1], items[i]) <= 0) continue;
                            items.Sort(Compare);
                            break;
                        }
                        if (sort == MediaSort.NameDescending) items.Reverse();
                        token.ThrowIfCancellationRequested();
                        sections.Add(new(root, directory, files.Count, items.Count));
                        files.AddRange(items.Select(i => i.Path));
                    }
                    if (children == null) continue;
                    children.Sort(MediaLibrary.Names);
                    for (int i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    unreadable.Add(directory);
                }
            }
        }
        return new(files.ToArray(), sections.ToArray(), unreadable.ToArray(), files.Count == 0 && childrenAvailable);
    }
}
