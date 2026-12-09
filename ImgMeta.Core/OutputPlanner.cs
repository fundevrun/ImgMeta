namespace ImgMeta.Core;

/// <summary>출력 경로 계산. 덮어쓰기가 아니면 입력 루트 기준 상대 경로를 유지하고, 겹칠 때만 "이름 (2)"를 붙인다.
/// 원본 경로가 출력 경로가 되는 일은 없다(이미 존재하는 파일은 충돌로 취급).</summary>
public sealed class OutputPlanner(bool inPlace, string? outDir)
{
    private readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);

    public string Plan(WorkItem item)
    {
        if (inPlace) return item.Path;

        var baseDir = outDir is null
            ? Path.Combine(item.Root, InputCollector.DefaultOutputFolder)
            : Path.GetFullPath(outDir);
        var rel = Path.GetRelativePath(item.Root, item.Path);
        var dest = Path.Combine(baseDir, rel);

        if (Taken(dest))
        {
            var dir = Path.GetDirectoryName(dest)!;
            var name = Path.GetFileNameWithoutExtension(dest);
            var ext = Path.GetExtension(dest);
            for (int n = 2; ; n++)
            {
                var candidate = Path.Combine(dir, $"{name} ({n}){ext}");
                if (!Taken(candidate)) { dest = candidate; break; }
            }
        }
        _reserved.Add(dest);
        return dest;
    }

    private bool Taken(string path) => File.Exists(path) || Directory.Exists(path) || _reserved.Contains(path);
}
