using System.Text;
using ImgMeta.Core;

namespace ImgMeta;

public enum Command { Show, Rm, Set }

public sealed class UsageException(string message) : Exception(message);

public sealed class CliOptions
{
    public Command Command { get; init; }
    public List<string> Paths { get; } = [];
    public bool Recursive { get; set; }
    public bool InPlace { get; set; }
    public bool DryRun { get; set; }
    public bool All { get; set; }
    public bool Full { get; set; }
    public bool Json { get; set; }
    public bool Bake { get; set; }
    public string? Out { get; set; }
    public Engine Engine { get; set; } = Engine.Auto;
    public MetaKind Kinds { get; set; }
    public List<string> Keys { get; } = [];
    public List<KeyValuePair<string, string>> Sets { get; } = [];
}

public static class CliParser
{
    public const string Usage = """
        사용법:
          imgmeta show <경로...> [-r] [--all] [--full] [--json]
          imgmeta rm   <경로...> [-r] [--type text|exif|xmp|iptc ...] [--key 이름 ...]
                       [--out 폴더 | --in-place] [--engine auto|binary|magick] [--bake-orientation] [--dry-run]
          imgmeta set  <경로...> [-r] --set 키=값 ... [--set-file 키=파일 ...]
                       [--out 폴더 | --in-place] [--dry-run]

        대상: PNG / JPG / WEBP. 출력 기본값은 원본 폴더 옆 notags 폴더이며, 덮어쓰기는 --in-place를 줘야 한다.
        종료 코드: 0 성공 / 1 일부 실패 / 2 사용법 오류 / 3 대상 파일 없음
        """;

    /// <returns>null이면 도움말 요청.</returns>
    public static CliOptions? Parse(string[] args)
    {
        if (args.Length == 0) throw new UsageException("명령(show/rm/set)을 지정하세요.");
        if (args[0] is "-h" or "--help" or "help") return null;

        var cmd = args[0] switch
        {
            "show" => Command.Show,
            "rm" => Command.Rm,
            "set" => Command.Set,
            _ => throw new UsageException($"알 수 없는 명령: {args[0]}"),
        };
        var o = new CliOptions { Command = cmd };

        for (int i = 1; i < args.Length; i++)
        {
            var a = args[i];
            string Value() => i + 1 < args.Length ? args[++i] : throw new UsageException($"{a}에 값이 필요합니다.");
            void Only(params Command[] allowed)
            {
                if (!allowed.Contains(cmd)) throw new UsageException($"{a}는 {args[0]} 명령에서 쓸 수 없습니다.");
            }

            switch (a)
            {
                case "-h" or "--help": return null;
                case "-r" or "--recursive": o.Recursive = true; break;
                case "--all": Only(Command.Show); o.All = true; break;
                case "--full": Only(Command.Show); o.Full = true; break;
                case "--json": Only(Command.Show); o.Json = true; break;
                case "--dry-run": Only(Command.Rm, Command.Set); o.DryRun = true; break;
                case "--in-place": Only(Command.Rm, Command.Set); o.InPlace = true; break;
                case "--out": Only(Command.Rm, Command.Set); o.Out = Value(); break;
                case "--engine":
                    Only(Command.Rm);
                    o.Engine = Value().ToLowerInvariant() switch
                    {
                        "auto" => Engine.Auto, "binary" => Engine.Binary, "magick" => Engine.Magick,
                        var v => throw new UsageException($"--engine 값이 잘못되었습니다: {v}"),
                    };
                    break;
                case "--bake-orientation": Only(Command.Rm); o.Bake = true; break;
                case "--type":
                    Only(Command.Rm);
                    foreach (var t in Value().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        o.Kinds |= t.ToLowerInvariant() switch
                        {
                            "text" => MetaKind.Text, "exif" => MetaKind.Exif, "xmp" => MetaKind.Xmp, "iptc" => MetaKind.Iptc,
                            _ => throw new UsageException($"--type 값이 잘못되었습니다: {t} (text|exif|xmp|iptc)"),
                        };
                    break;
                case "--key": Only(Command.Rm); o.Keys.Add(Value()); break;
                case "--set": Only(Command.Set); o.Sets.Add(SplitPair(a, Value())); break;
                case "--set-file":
                    Only(Command.Set);
                    var (key, path) = SplitPair(a, Value());
                    if (!File.Exists(path)) throw new UsageException($"--set-file 파일이 없습니다: {path}");
                    o.Sets.Add(new(key, File.ReadAllText(path, new UTF8Encoding(false))));
                    break;
                default:
                    if (a.StartsWith('-') && a.Length > 1) throw new UsageException($"알 수 없는 옵션: {a}");
                    o.Paths.Add(a);
                    break;
            }
        }
        Validate(o);
        return o;
    }

    private static KeyValuePair<string, string> SplitPair(string opt, string v)
    {
        int eq = v.IndexOf('=');
        if (eq <= 0) throw new UsageException($"{opt} 값은 '키=값' 형식이어야 합니다: {v}");
        return new(v[..eq], v[(eq + 1)..]);
    }

    private static void Validate(CliOptions o)
    {
        if (o.Paths.Count == 0) throw new UsageException("대상 경로를 하나 이상 지정하세요.");
        if (o.InPlace && o.Out is not null) throw new UsageException("--in-place와 --out은 함께 쓸 수 없습니다.");

        if (o.Command == Command.Rm)
        {
            if (o.Kinds == MetaKind.None && o.Keys.Count == 0) o.Kinds = MetaKind.All;
            if (o.Bake && (o.Kinds & MetaKind.Exif) == 0)
                throw new UsageException("--bake-orientation은 exif를 지울 때만 쓸 수 있습니다.");
            if (o.Bake && o.Engine == Engine.Binary)
                throw new UsageException("--bake-orientation은 --engine binary와 함께 쓸 수 없습니다.");
        }
        if (o.Command == Command.Set)
        {
            if (o.Sets.Count == 0) throw new UsageException("--set 또는 --set-file을 하나 이상 지정하세요.");
            foreach (var (k, v) in o.Sets)
            {
                try { PngEditor.Validate(k, v); }
                catch (ArgumentException ex) { throw new UsageException(ex.Message); }
            }
        }
    }
}
