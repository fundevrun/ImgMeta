using System.Text.Json;
using ImgMeta.Core;

namespace ImgMeta.Tests;

[TestClass]
public class CliParserTests
{
    private static void AssertUsage(params string[] args) =>
        Assert.ThrowsException<UsageException>(() => CliParser.Parse(args));

    [TestMethod]
    public void Help_ReturnsNull() => Assert.IsNull(CliParser.Parse(["--help"]));

    [TestMethod]
    public void Rm_WithoutTypeOrKey_DefaultsToAll()
    {
        var o = CliParser.Parse(["rm", "a.png"])!;
        Assert.AreEqual(MetaKind.All, o.Kinds);
        Assert.IsFalse(o.InPlace);
    }

    [TestMethod]
    public void Rm_TypeList_AndKeys()
    {
        var o = CliParser.Parse(["rm", "a.png", "--type", "exif,xmp", "--key", "parameters", "-r"])!;
        Assert.AreEqual(MetaKind.Exif | MetaKind.Xmp, o.Kinds);
        CollectionAssert.AreEqual(new[] { "parameters" }, o.Keys);
        Assert.IsTrue(o.Recursive);
    }

    [TestMethod]
    public void Set_ParsesPairs_AndSetFileReadsContent()
    {
        var dir = Samples.TempDir();
        var f = Path.Combine(dir, "p.txt");
        File.WriteAllText(f, "line1\nline2");
        var o = CliParser.Parse(["set", "a.png", "--set", "a=b=c", "--set-file", "parameters=" + f])!;
        Assert.AreEqual("b=c", o.Sets[0].Value);
        Assert.AreEqual("line1\nline2", o.Sets[1].Value);
    }

    [TestMethod]
    public void UsageErrors()
    {
        AssertUsage();
        AssertUsage("nope", "a.png");
        AssertUsage("show");                                        // 경로 없음
        AssertUsage("show", "a.png", "--in-place");                 // show에 쓰기 옵션
        AssertUsage("rm", "a.png", "--in-place", "--out", "x");     // 상호 배타
        AssertUsage("rm", "a.png", "--type", "wd14");               // 없는 종류
        AssertUsage("rm", "a.png", "--type", "text", "--bake-orientation"); // exif 없이 bake
        AssertUsage("rm", "a.png", "--bake-orientation", "--engine", "binary");
        AssertUsage("set", "a.png");                                // --set 없음
        AssertUsage("set", "a.png", "--set", "exif:Model=x");       // ':' 키
        AssertUsage("set", "a.png", "--set", "novalue");
        AssertUsage("rm", "a.png", "--engine");                     // 값 누락
    }
}

[TestClass]
public class CommandsTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = CliParser.Parse(args)!;
        var so = new StringWriter();
        var se = new StringWriter();
        return (Commands.Run(o, so, se), so.ToString(), se.ToString());
    }

    private static string Dir(params (string Name, byte[] Data)[] files)
    {
        var d = Samples.TempDir();
        foreach (var (n, data) in files) File.WriteAllBytes(Path.Combine(d, n), data);
        return d;
    }

    [TestMethod]
    public void ExitCodes_Success_Partial_NoTargets_Missing()
    {
        var good = Samples.Png(Samples.Text("parameters", "x"));
        var d = Dir(("a.png", good));
        Assert.AreEqual(0, Run("rm", d).Code);
        Assert.AreEqual(0, Run("rm", d).Code); // 건너뜀도 성공

        var mixed = Dir(("a.png", good), ("b.png", good[..^6]));
        var r = Run("rm", mixed);
        Assert.AreEqual(1, r.Code);
        StringAssert.Contains(r.Err, "b.png");

        Assert.AreEqual(3, Run("rm", Samples.TempDir()).Code);
        Assert.AreEqual(2, Run("rm", Path.Combine(d, "missing.png")).Code);
    }

    [TestMethod]
    public void DryRun_ReportsPlanAndWritesNothing()
    {
        var d = Dir(("a.png", Samples.Png(Samples.Text("parameters", "x"))));
        var r = Run("rm", d, "--dry-run");
        Assert.AreEqual(0, r.Code);
        StringAssert.Contains(r.Out, "(dry-run)");
        StringAssert.Contains(r.Out, "parameters");
        Assert.IsFalse(Directory.Exists(Path.Combine(d, "notags")));
    }

    [TestMethod]
    public void Set_ThenShow_RoundTrips_AndShowSplitsParameters()
    {
        var d = Dir(("a.png", Samples.Png()));
        Assert.AreEqual(0, Run("set", d, "--in-place", "--set", "parameters=소녀\nNegative prompt: bad\nSteps: 20").Code);

        var show = Run("show", d);
        Assert.AreEqual(0, show.Code);
        StringAssert.Contains(show.Out, "prompt: 소녀");
        StringAssert.Contains(show.Out, "negative: bad");
        StringAssert.Contains(show.Out, "settings: Steps: 20");
    }

    [TestMethod]
    public void Show_Json_IsValidJson_WithFullValues()
    {
        var long300 = new string('a', 300);
        var d = Dir(("a.png", Samples.Png(Samples.Text("comment", long300))), ("b.jpg", Samples.Jpeg(Samples.JpegCom("hi"))));
        var r = Run("show", d, "--json");
        Assert.AreEqual(0, r.Code);

        using var doc = JsonDocument.Parse(r.Out);
        Assert.AreEqual(2, doc.RootElement.GetArrayLength());
        var png = doc.RootElement.EnumerateArray().Single(e => e.GetProperty("format").GetString() == "png");
        Assert.AreEqual(long300, png.GetProperty("entries")[0].GetProperty("value").GetString());
    }

    [TestMethod]
    public void Show_Text_TruncatesLongValuesUnlessFull()
    {
        var d = Dir(("a.png", Samples.Png(Samples.Text("comment", new string('a', 300)))));
        StringAssert.Contains(Run("show", d).Out, "--full");
        Assert.IsFalse(Run("show", d, "--full").Out.Contains("--full로"));
    }

    [TestMethod]
    public void RecursiveOutput_PreservesStructure()
    {
        var d = Samples.TempDir();
        Directory.CreateDirectory(Path.Combine(d, "x"));
        Directory.CreateDirectory(Path.Combine(d, "y"));
        var png = Samples.Png(Samples.Text("a", "b"));
        File.WriteAllBytes(Path.Combine(d, "x", "same.png"), png);
        File.WriteAllBytes(Path.Combine(d, "y", "same.png"), png);

        Assert.AreEqual(0, Run("rm", d, "-r").Code);
        Assert.IsTrue(File.Exists(Path.Combine(d, "notags", "x", "same.png")));
        Assert.IsTrue(File.Exists(Path.Combine(d, "notags", "y", "same.png")));
        Assert.AreEqual(0, Run("rm", d, "-r").Code); // 재실행: 출력 폴더는 스캔 제외라 원본 2개만 다시 처리
        Assert.IsFalse(Directory.Exists(Path.Combine(d, "notags", "notags")));
    }
}
