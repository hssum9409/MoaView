namespace Viewer.Core;

public enum CopyFormat { Jpeg, Png, Original }

public sealed record CopyItem(string Source, string Output, bool Renumbered)
{
    public string Name => Path.GetFileName(Source);
    public string Label => Renumbered ? Output + "  ·  중복 조정" : Output;
}

public sealed record CopyPlan(CopyFormat Format, int Edge, int Quality, string Folder, CopyItem[] Items)
{
    public static CopyPlan Create(string[] photos, CopyFormat format, int edge, int quality, string folder, string prefix)
    {
        if (!Enum.IsDefined(format) || edge is < 0 or > 32000 || quality is < 1 or > 100)
            throw new InvalidDataException("긴 변은 0~32,000, JPEG 품질은 1~100으로 입력하세요.");
        if (photos.Length == 0) throw new InvalidDataException("내보낼 사진이 없습니다.");
        ValidateName(folder);
        if (prefix.Length > 0) ValidateName(prefix);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var items = new CopyItem[photos.Length];
        for (int i = 0; i < photos.Length; i++)
        {
            string file = photos[i];
            if (MediaLibrary.Classify(file) != MediaKind.Picture) throw new InvalidDataException("사진만 내보낼 수 있습니다.");
            string stem = prefix.Length == 0 ? Path.GetFileNameWithoutExtension(file) : $"{prefix}_{i + 1:D4}";
            if (string.IsNullOrWhiteSpace(stem)) stem = $"사진_{i + 1:D4}";
            string extension = format switch { CopyFormat.Jpeg => ".jpg", CopyFormat.Png => ".png", _ => Path.GetExtension(file) };
            string proposed = stem + extension;
            string name = proposed;
            int suffix = used.GetValueOrDefault(proposed, 1);
            while (!taken.Add(name)) name = $"{stem} ({++suffix}){extension}";
            used[proposed] = suffix;
            ValidateName(name);
            items[i] = new(file, name, name != proposed);
        }
        return new(format, edge, quality, folder, items);
    }

    public static void ValidateName(string value)
    {
        var reserved = value.Split('.')[0].Trim().ToUpperInvariant();
        if (value.Length is 0 or > 255 || value.EndsWith(' ') || value.EndsWith('.') ||
            value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || reserved is "NUL" or "AUX" or "CON" or "PRN" ||
            reserved.Length == 4 && (reserved.StartsWith("COM") || reserved.StartsWith("LPT")) && char.IsDigit(reserved[3]))
            throw new InvalidDataException("Windows에서 사용할 수 있는 새 폴더명과 파일명을 입력하세요.");
    }

    public string Destination(string parent)
    {
        ValidateName(Folder);
        if (MediaLibrary.LocalPath(parent) is not { } root || !Directory.Exists(root)) throw new InvalidDataException("저장할 위치를 선택하세요.");
        string target = Path.Combine(root, Folder);
        if (Path.Exists(target)) throw new InvalidDataException("같은 이름이 이미 있습니다. 새 폴더 이름을 바꿔 주세요.");
        return target;
    }
}
