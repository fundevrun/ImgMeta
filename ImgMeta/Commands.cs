using System.Text.Encodings.Web;
using System.Text.Json;
using ImgMeta.Core;

namespace ImgMeta;

public static class Commands
{
    public const int Ok = 0, SomeFailed = 1, UsageError = 2, NoTargets = 3;
    private const int Preview = 200;

    public static int Run(CliOptions o, TextWriter stdout, TextWriter stderr)
    {
        IReadOnlyList<WorkItem> items;
        try
        {
            bool writes = o.Command != Command.Show;
            // show는 아무것도 쓰지 않으므로 출력 폴더 제외 규칙이 필요 없다(inPlace=true로 건너뜀).
            items = InputCollector.Collect(o.Paths, o.Recursive, !writes || o.InPlace, o.Out);
        }
        catch (FileNotFoundException ex)
        {
            stderr.WriteLine(ex.Message);
            return UsageError;
        }
        if (items.Count == 0)
        {
            stderr.WriteLine("대상 파일이 없습니다(PNG/JPG/WEBP).");
            return NoTargets;
        }
        return o.Command == Command.Show ? Show(o, items, stdout, stderr) : Edit(o, items, stdout, stderr);
    }

    private static int Edit(CliOptions o, IReadOnlyList<WorkItem> items, TextWriter stdout, TextWriter stderr)
    {
        var opts = new ProcessOptions(
            new RemoveSpec(o.Kinds, o.Keys.Count > 0 ? o.Keys : null),
            o.Command == Command.Set ? o.Sets : null,
            o.Engine, o.Bake, o.InPlace, o.DryRun);
        var planner = new OutputPlanner(o.InPlace, o.Out);
        var prefix = o.DryRun ? "(dry-run) " : "";
        int changed = 0, skipped = 0, failed = 0;

        foreach (var item in items)
        {
            var r = FileProcessor.Process(item, opts, planner);
            switch (r.Status)
            {
                case FileStatus.Changed:
                    changed++;
                    stdout.WriteLine($"{prefix}[변경] {r.Path}{(r.Dest == r.Path ? "" : " -> " + r.Dest)}  ({r.Message})");
                    break;
                case FileStatus.Skipped:
                    skipped++;
                    stdout.WriteLine($"{prefix}[건너뜀] {r.Path}{(r.Dest is null ? "" : " -> " + r.Dest)}  ({r.Message})");
                    break;
                default:
                    failed++;
                    stderr.WriteLine($"[실패] {r.Path}: {r.Message}");
                    break;
            }
        }
        stdout.WriteLine($"{prefix}변경 {changed} · 건너뜀 {skipped} · 실패 {failed}");
        return failed > 0 ? SomeFailed : Ok;
    }

    private static int Show(CliOptions o, IReadOnlyList<WorkItem> items, TextWriter stdout, TextWriter stderr)
    {
        int failed = 0;
        var json = new List<object>();
        foreach (var item in items)
        {
            try
            {
                var data = File.ReadAllBytes(item.Path);
                var format = BinaryEditor.Detect(data) ?? throw new NotSupportedException("지원하지 않는 포맷");
                var entries = BinaryEditor.Inspect(data);
                var exif = o.All ? MagickEngine.ExifValues(data) : null;

                if (o.Json)
                {
                    json.Add(new
                    {
                        path = item.Path,
                        format = format.ToString().ToLowerInvariant(),
                        entries = entries.Select(e => new { kind = KindName(e.Kind), name = e.Name, length = e.Length, value = e.Value }),
                        exif = exif?.ToDictionary(p => p.Key, p => p.Value),
                    });
                    continue;
                }

                stdout.WriteLine($"{item.Path}  [{format.ToString().ToLowerInvariant()}]");
                if (entries.Count == 0 && exif is not { Count: > 0 }) stdout.WriteLine("  (메타데이터 없음)");
                foreach (var e in entries) PrintEntry(stdout, e, o.Full);
                foreach (var (k, v) in exif ?? []) stdout.WriteLine($"  exif  {k} = {v}");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failed++;
                stderr.WriteLine($"[실패] {item.Path}: {ex.Message}");
            }
        }
        if (o.Json)
        {
            var opt = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            stdout.WriteLine(JsonSerializer.Serialize(json, opt));
        }
        return failed > 0 ? SomeFailed : Ok;
    }

    private static string KindName(MetaKind k) => k.ToString().ToLowerInvariant();

    private static void PrintEntry(TextWriter w, MetaEntry e, bool full)
    {
        w.WriteLine($"  {KindName(e.Kind),-5} {e.Name}  ({e.Length}바이트)");
        if (e.Value is null) return;

        if (e.Kind == MetaKind.Text && e.Name == "parameters")
        {
            var (prompt, negative, settings) = ParametersParser.Split(e.Value);
            Block(w, "prompt", prompt, full);
            if (negative is not null) Block(w, "negative", negative, full);
            if (settings is not null) Block(w, "settings", settings, full);
        }
        else
        {
            Block(w, "value", e.Value, full);
        }
    }

    private static void Block(TextWriter w, string label, string text, bool full)
    {
        if (!full && text.Length > Preview) text = $"{text[..Preview]}…(+{text.Length - Preview}자, --full로 전체)";
        w.WriteLine($"        {label}: {text.Replace("\n", "\n                ")}");
    }
}
