namespace Viewer.Core;

public readonly record struct PanePlace(int Slot, int X, int Y, int Width, int Height)
{
    public bool Merged => Width > 1 || Height > 1;
}

public readonly record struct PaneDivider(bool Vertical, int Line, int Offset, int Span, int First, int Second, bool CanMerge);

// A slot owns a media session. Merging changes which session covers a cell,
// never the slot's identity, playlist or playback state.
public sealed class PaneLayout
{
    private readonly int[] _slots;
    private readonly int[] _owners;
    public int Columns { get; }
    public int Rows { get; }
    public int Capacity => _slots.Length;
    public IReadOnlyList<PanePlace> Places { get; private set; } = [];

    public PaneLayout(int count, bool alternate = false)
    {
        if (count is < 2 or > 4) throw new ArgumentOutOfRangeException(nameof(count));
        bool wideLeft = count == 3 && alternate;
        _slots = wideLeft ? [0, 1, 3, 2] : Enumerable.Range(0, count).ToArray();
        Columns = Capacity == 4 ? 2 : alternate ? 1 : count;
        Rows = Capacity / Columns;
        _owners = [.. _slots];
        if (wideLeft) _owners[2] = 0;
        Rebuild();
    }

    private void Rebuild()
    {
        var places = new List<PanePlace>();
        for (int i = 0; i < Capacity; i++)
        {
            int slot = _owners[i];
            if (Array.IndexOf(_owners, slot) != i) continue;
            int last = Array.LastIndexOf(_owners, slot);
            places.Add(new(slot, i % Columns, i / Columns, last % Columns - i % Columns + 1, last / Columns - i / Columns + 1));
        }
        Places = places;
    }

    public IEnumerable<PanePlace> Neighbors(int slot)
    {
        if (Places.Count <= 2) yield break;
        var source = Places.FirstOrDefault(p => p.Slot == slot);
        if (source.Width != 1 || source.Height != 1) yield break;
        foreach (var p in Places)
            if (!p.Merged && Math.Abs(p.X - source.X) + Math.Abs(p.Y - source.Y) == 1)
                yield return p;
    }

    public bool Merge(int keep, int other)
    {
        if (!Neighbors(keep).Any(p => p.Slot == other)) return false;
        _owners[Array.IndexOf(_slots, other)] = keep;
        Rebuild();
        return true;
    }

    public bool Separate(int slot)
    {
        if (!Places.Any(p => p.Slot == slot && p.Merged)) return false;
        for (int i = 0; i < Capacity; ++i)
            if (_owners[i] == slot) _owners[i] = _slots[i];
        Rebuild();
        return true;
    }

    public void SeparateAll()
    {
        _slots.CopyTo(_owners, 0);
        Rebuild();
    }

    public IEnumerable<PaneDivider> Dividers()
    {
        // Each shared edge has its own midpoint. Combine segments only if
        // both owners match, e.g. after merging the two entire columns.
        foreach (bool vertical in new[] { true, false })
        {
            int length = vertical ? Rows : Columns;
            int step = vertical ? 1 : Columns;
            int stride = vertical ? Columns : 1;
            for (int line = 1; line < (vertical ? Columns : Rows); line++)
            {
                for (int i = 0; i < length; i++)
                {
                    int index = line * step + i * stride;
                    int a = _owners[index - step], b = _owners[index];
                    if (a == b) continue;
                    int start = i;
                    while (i + 1 < length && _owners[index + stride - step] == a && _owners[index + stride] == b)
                    {
                        i++;
                        index += stride;
                    }
                    yield return new(vertical, line, start, i - start + 1, a, b, Neighbors(a).Any(p => p.Slot == b));
                }
            }
        }
    }
}
