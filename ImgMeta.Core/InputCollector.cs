namespace ImgMeta.Core;

/// <summary>Path: 처리할 파일. Root: 출력 상대 경로의 기준(폴더 입력이면 그 폴더, 파일 입력이면 파일이 든 폴더).</summary>
public sealed record WorkItem(string Path, string Root);

public static class InputCollector
{
    public static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".webp"];
    public const string DefaultOutputFolder = "notags";

    /// <summary>입력(파일/폴더)을 처리 목록으로 펼친다. 같은 파일은 한 번만(전체 경로 기준), 정렬해서 결정적 순서를 보장한다.
    /// 쓰기 모드(덮어쓰기가 아님)에서는 출력 폴더를 스캔에서 제외해 출력물을 다시 처리하지 않는다(D-009).</summary>
    /// <exception cref="FileNotFoundException">존재하지 않는 입력 경로</exception>
    public static IReadOnlyList<WorkItem> Collect(IEnumerable<string> inputs, bool recursive, bool inPlace, string? outDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<WorkItem>();
        string? outFull = outDir is null ? null : System.IO.Path.GetFullPath(outDir);

        foreach (var input in inputs)
        {
            var full = System.IO.Path.GetFullPath(input);
            if (File.Exists(full))
            {
                if (seen.Add(full)) items.Add(new WorkItem(full, System.IO.Path.GetDirectoryName(full)!));
            }
            else if (Directory.Exists(full))
            {
                var excluded = inPlace ? null : outFull ?? System.IO.Path.Combine(full, DefaultOutputFolder);
                var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                foreach (var f in Directory.EnumerateFiles(full, "*", option).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    if (!Extensions.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) continue;
                    if (excluded is not null && IsUnder(f, excluded)) continue;
                    if (seen.Add(f)) items.Add(new WorkItem(f, full));
                }
            }
            else
            {
                throw new FileNotFoundException($"경로를 찾을 수 없습니다: {input}");
            }
        }
        return items;
    }

    private static bool IsUnder(string path, string dir) =>
        path.StartsWith(dir.TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
