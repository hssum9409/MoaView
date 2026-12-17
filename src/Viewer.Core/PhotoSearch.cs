using System.Numerics;
using System.Security.Cryptography;

namespace Viewer.Core;

public sealed record PhotoMatch(string First, string Second, bool Exact)
{
    public string Label => Exact ? "내용 일치" : "유사 후보";
    public string Names => Path.GetFileName(First) + "  ·  " + Path.GetFileName(Second);
}
public sealed record PhotoSearchProgress(int Finished, int Skipped, PhotoMatch? Pair);

public static class PhotoSearch
{
    private sealed record Signature(string Path, ulong Hash, byte[] Swatches, double Ratio);

    // Area-average an 8 by 8 grid. Ignore transparent RGB noise by compositing
    // against neutral grey. Use colour as well as edge shape, so differently
    // coloured flat backgrounds do not all collapse to the same dHash.
    private static Signature Measure(string path, Frame frame)
    {
        Span<int> sums = stackalloc int[64 * 3];
        Span<int> counts = stackalloc int[64];
        sums.Clear();
        counts.Clear();
        int w = frame.Width, h = frame.Height;
        for (int y = 0; y < Math.Max(h, 8); y++)
        {
            int row = y * 8 / Math.Max(h, 8) * 8;
            for (int x = 0; x < Math.Max(w, 8); x++)
            {
                int cell = row + x * 8 / Math.Max(w, 8);
                counts[cell]++;
                int pos = (y * h / Math.Max(h, 8) * w + x * w / Math.Max(w, 8)) * 4;
                int alpha = frame.Pixels[pos + 3];
                for (int c = 0; c < 3; c++)
                    sums[cell * 3 + c] += (frame.Pixels[pos + c] * alpha + 128 * (255 - alpha) + 127) / 255;
            }
        }
        var samples = new byte[64 * 3];
        for (int i = 0; i < samples.Length; i++) samples[i] = (byte)(sums[i] / counts[i / 3]);
        ulong key = 0;
        int Light(int i) => (samples[3 * i] + samples[3 * i + 1] * 6 + samples[3 * i + 2] * 3) / 10;
        for (int i = 0; i < 64; i++)
        {
            int other = (i % 8 == 7) ? (i + 8) % 64 : i + 1;
            if (Light(i) > Light(other) + 3) key |= 1UL << i;
        }
        return new(path, key, samples, (double)frame.Info.Width / frame.Info.Height);
    }

    // Every signature differing by at most seven bits shares a full byte.
    // Index a single representative per visual group to avoid quadratic
    // output on folders containing many copies of the same photograph.
    private sealed class Index
    {
        private readonly Dictionary<int, List<Signature>> _bands = [];
        private static int Band(ulong hash, int number) => (number << 8) | (byte)(hash >> (number * 8));

        public string? FindOrAdd(Signature item, CancellationToken token)
        {
            var seen = new HashSet<Signature>();
            for (int i = 0; i < 8; i++)
            {
                if (!_bands.TryGetValue(Band(item.Hash, i), out var candidates)) continue;
                foreach (var candidate in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    if (!seen.Add(candidate) || Math.Abs(candidate.Ratio / item.Ratio - 1) > .055 ||
                        BitOperations.PopCount(candidate.Hash ^ item.Hash) > 7) continue;
                    int difference = 0;
                    for (int j = 0; j < item.Swatches.Length; j++)
                    {
                        difference += Math.Abs(item.Swatches[j] - candidate.Swatches[j]);
                        if (difference > 12 * item.Swatches.Length) break;
                    }
                    if (difference <= 12 * item.Swatches.Length) return candidate.Path;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                int key = Band(item.Hash, i);
                if (!_bands.TryGetValue(key, out var group)) _bands.Add(key, group = []);
                group.Add(item);
            }
            return null;
        }
    }

    public static async Task Run(string[] files, IProgress<PhotoSearchProgress> progress, CancellationToken token)
    {
        var stamps = new List<FileStamp>();
        int skipped = 0, done = 0;
        foreach (string path in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (MediaLibrary.LocalPath(path) == null || MediaLibrary.Classify(path) != MediaKind.Picture) continue;
            try { stamps.Add(FileStamp.Inspect(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; done++; }
        }
        var sharedSizes = stamps.GroupBy(f => f.Size).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var hashes = new Dictionary<string, FileStamp>();
        var similar = new Index();
        using var reader = new DecoderClient();
        foreach (var stamp in stamps)
        {
            token.ThrowIfCancellationRequested();
            PhotoMatch? result = null;
            try
            {
                if (sharedSizes.Contains(stamp.Size))
                {
                    using var stream = File.Open(stamp.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    string digest = Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
                    if (FileStamp.Inspect(stamp.Path) != stamp) throw new IOException();
                    if (hashes.TryGetValue(digest, out var first) && FileStamp.Inspect(first.Path) == first)
                        result = new(first.Path, stamp.Path, true);
                    else hashes[digest] = stamp;
                }
                if (result == null)
                {
                    var frame = await reader.ReadAsync(stamp, 0, 128, token).ConfigureAwait(false);
                    string? neighbor = similar.FindOrAdd(Measure(stamp.Path, frame), token);
                    if (neighbor != null) result = new(neighbor, stamp.Path, false);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
            { skipped++; }
            done++;
            if (result != null || (done & 7) == 0) progress.Report(new(done, skipped, result));
        }
        progress.Report(new(done, skipped, null));
    }
}
