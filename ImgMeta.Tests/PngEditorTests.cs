using ImgMeta.Core;
using ImageMagick;

namespace ImgMeta.Tests;

[TestClass]
public class PngEditorTests
{
    private static readonly RemoveSpec All = new(MetaKind.All);

    [TestMethod]
    public void RemoveAll_DropsMetaChunksAndKeepsImageBytes()
    {
        var png = Samples.Png(Samples.Text("parameters", "1girl"), Samples.Xmp("<x/>"), Samples.ExifChunk(1));
        var r = PngEditor.Remove(png, All);

        Assert.IsTrue(r.Changed);
        CollectionAssert.AreEqual(Samples.NonMetaPngBytes(png), Samples.NonMetaPngBytes(r.Data)); // 이미지 데이터 바이트 불변
        Assert.AreEqual(0, PngEditor.Inspect(r.Data).Count);
        Assert.AreEqual(Samples.NonMetaPngBytes(png).Length, r.Data.Length - 8); // 시그니처 외에는 비메타 청크만 남음
        using var img = new MagickImage(r.Data); // 실제로 디코드된다
        Assert.AreEqual(1u, img.Width);
    }

    [TestMethod]
    public void RemoveByKind_OnlyThatKind()
    {
        var png = Samples.Png(Samples.Text("parameters", "1girl"), Samples.ExifChunk(1));
        var r = PngEditor.Remove(png, new RemoveSpec(MetaKind.Exif));
        var left = PngEditor.Inspect(r.Data);
        Assert.AreEqual(1, left.Count);
        Assert.AreEqual("parameters", left[0].Name);
    }

    [TestMethod]
    public void RemoveByKey_OnlyThatKey_AndMissingKeyIsUnchanged()
    {
        var png = Samples.Png(Samples.Text("parameters", "a"), Samples.Text("Software", "b"));
        var r = PngEditor.Remove(png, new RemoveSpec(MetaKind.None, ["parameters"]));
        CollectionAssert.AreEqual(new[] { "Software" }, PngEditor.Inspect(r.Data).Select(e => e.Name).ToArray());

        var none = PngEditor.Remove(png, new RemoveSpec(MetaKind.None, ["nope"]));
        Assert.IsFalse(none.Changed);
        Assert.AreSame(png, none.Data);
    }

    [TestMethod]
    public void RemoveExif_KeepsOrientationOnly_AndIsIdempotent()
    {
        var png = Samples.Png(Samples.ExifChunk(6));
        var r = PngEditor.Remove(png, new RemoveSpec(MetaKind.Exif));
        Assert.IsTrue(r.Changed);
        var entries = PngEditor.Inspect(r.Data);
        Assert.AreEqual(1, entries.Count);
        Assert.AreEqual(26, entries[0].Length);

        var again = PngEditor.Remove(r.Data, new RemoveSpec(MetaKind.Exif));
        Assert.IsFalse(again.Changed); // 재실행해도 변경 없음
    }

    [TestMethod]
    public void RemoveExif_OrientationOne_DropsCompletely()
    {
        var r = PngEditor.Remove(Samples.Png(Samples.ExifChunk(1)), new RemoveSpec(MetaKind.Exif));
        Assert.AreEqual(0, PngEditor.Inspect(r.Data).Count);
    }

    [TestMethod]
    public void Truncated_ThrowsMalformed()
    {
        var png = Samples.Png(Samples.Text("a", "b"));
        Assert.ThrowsException<MalformedImageException>(() => PngEditor.Remove(png[..^6], All));
        Assert.ThrowsException<MalformedImageException>(() => PngEditor.Remove(png[..20], All));
    }

    [TestMethod]
    public void SetText_Ascii_UsesTextChunk_AndReplacesExisting()
    {
        var png = Samples.Png(Samples.Text("parameters", "old"));
        var r = PngEditor.SetText(png, [new("parameters", "new"), new("Extra", "x")]);

        var e = PngEditor.Inspect(r.Data);
        Assert.AreEqual(2, e.Count);
        Assert.AreEqual("new", e.Single(x => x.Name == "parameters").Value);
        CollectionAssert.AreEqual(Samples.NonMetaPngBytes(png), Samples.NonMetaPngBytes(r.Data)); // 이미지 데이터 불변
        using var img = new MagickImage(r.Data);
        Assert.AreEqual("new", img.GetAttribute("parameters"));
    }

    [TestMethod]
    public void SetText_Korean_UsesItxt_AndMagickCanReadItBack()
    {
        var png = Samples.Png();
        var r = PngEditor.SetText(png, [new("parameters", "소녀, 긴 머리\nSteps: 20")]);

        Assert.AreEqual("소녀, 긴 머리\nSteps: 20", PngEditor.Inspect(r.Data).Single().Value);
        using var img = new MagickImage(r.Data);
        Assert.AreEqual("소녀, 긴 머리\nSteps: 20", img.GetAttribute("parameters"));
    }

    [TestMethod]
    public void SetText_SameValueAgain_IsUnchanged()
    {
        var once = PngEditor.SetText(Samples.Png(), [new("k", "v")]);
        var twice = PngEditor.SetText(once.Data, [new("k", "v")]);
        Assert.IsFalse(twice.Changed);
    }

    [TestMethod]
    public void SetText_InvalidKey_IsRejected()
    {
        var png = Samples.Png();
        Assert.ThrowsException<ArgumentException>(() => PngEditor.SetText(png, [new("exif:Model", "x")]));
        Assert.ThrowsException<ArgumentException>(() => PngEditor.SetText(png, [new("", "x")]));
        Assert.ThrowsException<ArgumentException>(() => PngEditor.SetText(png, [new("k", "a\0b")]));
    }
}
