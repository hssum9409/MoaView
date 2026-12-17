namespace Viewer.Core;

// Keep this on the UI dispatcher. The byte budget covers decoded pixels, including thumbnails.
public sealed class ImageCache<TKey, TValue>(long limit) where TKey : notnull where TValue : class
{
    private readonly record struct Entry(TKey Key, TValue Value, long Bytes);
    private readonly LinkedList<Entry> _recent = new();
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map = new();
    public long Size { get; private set; }
    public TValue? Get(TKey key)
    {
        if (!_map.TryGetValue(key, out var link)) return null;
        _recent.Remove(link);
        _recent.AddFirst(link);
        return link.Value.Value;
    }
    public void Put(TKey key, TValue value, long length)
    {
        if (length <= 0 || length > limit) return;
        if (_map.Remove(key, out var old))
        {
            _recent.Remove(old);
            Size -= old.Value.Bytes;
        }
        while (Size > limit - length && _recent.Last is { } last)
        {
            _map.Remove(last.Value.Key);
            Size -= last.Value.Bytes;
            _recent.RemoveLast();
        }
        _map.Add(key, _recent.AddFirst(new Entry(key, value, length)));
        Size += length;
    }
    public void Clear()
    {
        _map.Clear();
        _recent.Clear();
        Size = 0;
    }

    public void RemoveWhere(Func<TKey, bool> matches)
    {
        for (var node = _recent.First; node != null;)
        {
            var next = node.Next;
            if (matches(node.Value.Key))
            {
                _map.Remove(node.Value.Key);
                _recent.Remove(node);
                Size -= node.Value.Bytes;
            }
            node = next;
        }
    }
}
