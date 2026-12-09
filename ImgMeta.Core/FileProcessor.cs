namespace ImgMeta.Core;

public enum FileStatus { Changed, Skipped, Failed }

public sealed record FileResult(string Path, string? Dest, FileStatus Status, string Message, bool Reencoded);

/// <param name="Sets">null이면 rm, 값이 있으면 set.</param>
public sealed record ProcessOptions(
    RemoveSpec Remove,
    IReadOnlyList<KeyValuePair<string, string>>? Sets,
    Engine Engine,
    bool BakeOrientation,
    bool InPlace,
    bool DryRun);

public static class FileProcessor
{
    public static FileResult Process(WorkItem item, ProcessOptions o, OutputPlanner planner)
    {
        try
        {
            var data = File.ReadAllBytes(item.Path);
            var format = BinaryEditor.Detect(data);
            if (format is null) return new(item.Path, null, FileStatus.Skipped, "지원하지 않는 포맷", false);

            EditOutcome outcome;
            bool reencoded = false;
            if (o.Sets is not null)
            {
                if (format != ImageFormat.Png)
                    return new(item.Path, null, FileStatus.Failed, "set은 PNG만 지원합니다.", false);
                outcome = PngEditor.SetText(data, o.Sets);
            }
            else if (UseMagick(o, format.Value))
            {
                outcome = MagickEngine.Remove(data, o.Remove);
                reencoded = outcome.Changed;
            }
            else
            {
                // 바이너리 파싱이 실패하면 예외 → 실패로 보고. Magick으로 자동 전환하지 않는다(D-005).
                outcome = BinaryEditor.Remove(data, o.Remove);
            }

            var notes = string.Join(", ", outcome.Notes);
            if (reencoded) notes += " [재인코딩됨]";

            if (!outcome.Changed)
            {
                string? copied = null;
                if (!o.InPlace)
                {
                    copied = planner.Plan(item); // 변경 없음 + 출력 모드: 바이트 그대로 복사
                    if (!o.DryRun) WriteAtomic(copied, data);
                }
                return new(item.Path, copied, FileStatus.Skipped, "변경할 항목 없음", false);
            }

            var dest = planner.Plan(item);
            if (!o.DryRun) WriteAtomic(dest, outcome.Data);
            return new(item.Path, dest, FileStatus.Changed, notes, reencoded);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(item.Path, null, FileStatus.Failed, ex.Message, false);
        }
    }

    private static bool UseMagick(ProcessOptions o, ImageFormat format) =>
        o.Engine == Engine.Magick
        || (o.BakeOrientation && format != ImageFormat.Png && (o.Remove.Kinds & MetaKind.Exif) != 0);

    /// <summary>같은 폴더의 .tmp에 쓴 뒤 교체한다. 실패 시 .tmp를 정리하고 원본은 건드리지 않는다.</summary>
    private static void WriteAtomic(string dest, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, dest, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { }
            throw;
        }
    }
}
