using System.Buffers.Binary;
using ImageMagick;
using ImgMeta.Core;

namespace ImgMeta.Tests;

[TestClass]
public class JpegEditorTests
{
    private static readonly RemoveSpec All = new(MetaKind.All);

    [TestMethod]
    public void RemoveAll_DropsMetaSegments_KeepsJfifIccAndScanBytes()
    {
        var jpg = Samples.Jpeg(Samples.JpegExif(1), Samples.JpegXmp("<x/>"), Samples.JpegIptc(), Samples.JpegCom("hi"), Samples.JpegIcc());
        var r = JpegEditor.Remove(jpg, All);

        Assert.IsTrue(r.Changed);
        Assert.AreEqual(0, JpegEditor.Inspect(r.Data).Count);
        CollectionAssert.AreEqual(Samples.FromSos(jpg), Samples.FromSos(r.Data)); // SOS 이후 바이트 불변
        Assert.IsTrue(r.Data.AsSpan().IndexOf("ICC_PROFILE"u8) > 0); // ICC는 보존
        Assert.IsTrue(r.Data.AsSpan().IndexOf("JFIF"u8) > 0);
    }

    [TestMethod]
    public void RemoveByKind_OnlyThatKind()
    {
        var jpg = Samples.Jpeg(Samples.JpegExif(1), Samples.JpegCom("hi"));
        var r = JpegEditor.Remove(jpg, new RemoveSpec(MetaKind.Text));
        var left = JpegEditor.Inspect(r.Data);
        Assert.AreEqual(1, left.Count);
        Assert.AreEqual(MetaKind.Exif, left[0].Kind);
    }

    [TestMethod]
    public void RemoveExif_KeepsOrientationOnly_AndIsIdempotent()
    {
        var r = JpegEditor.Remove(Samples.Jpeg(Samples.JpegExif(6)), new RemoveSpec(MetaKind.Exif));
        Assert.IsTrue(r.Changed);
        var e = JpegEditor.Inspect(r.Data).Single();
        Assert.AreEqual(26, e.Length - 6);
        Assert.IsFalse(JpegEditor.Remove(r.Data, new RemoveSpec(MetaKind.Exif)).Changed);
    }

    [TestMethod]
    public void NothingToRemove_IsUnchanged()
    {
        var jpg = Samples.Jpeg();
        var r = JpegEditor.Remove(jpg, All);
        Assert.IsFalse(r.Changed);
        Assert.AreSame(jpg, r.Data);
    }

    [TestMethod]
    public void Truncated_ThrowsMalformed()
    {
        var jpg = Samples.Jpeg(Samples.JpegCom("hi"));
        Assert.ThrowsException<MalformedImageException>(() => JpegEditor.Remove(jpg[..30], All));
        Assert.ThrowsException<MalformedImageException>(() => JpegEditor.Remove([0xFF, 0xD8, 0xFF], All));
    }

    [TestMethod]
    public void RealJpeg_RemoveComment_StillDecodesWithSamePixels()
    {
        using var src = new MagickImage(MagickColors.Red, 8, 8);
        src.SetAttribute("comment", "secret prompt");
        var jpg = src.ToByteArray(MagickFormat.Jpeg);
        Assert.AreEqual(MetaKind.Text, JpegEditor.Inspect(jpg).Single().Kind);

        var r = JpegEditor.Remove(jpg, new RemoveSpec(MetaKind.Text));
        Assert.AreEqual(0, JpegEditor.Inspect(r.Data).Count);
        CollectionAssert.AreEqual(Samples.FromSos(jpg), Samples.FromSos(r.Data));

        using var a = new MagickImage(jpg);
        using var b = new MagickImage(r.Data);
        CollectionAssert.AreEqual(a.ToByteArray(MagickFormat.Rgb), b.ToByteArray(MagickFormat.Rgb));
    }
}

[TestClass]
public class WebpEditorTests
{
    private static readonly RemoveSpec All = new(MetaKind.All);

    private static byte[] Image() => Samples.WebpChunk("VP8L", [1, 2, 3, 4, 5]); // 홀수 길이 → 패딩 확인

    [TestMethod]
    public void RemoveAll_DropsExifXmp_FixesRiffSizeAndFlags()
    {
        var webp = Samples.Webp(Samples.Vp8x(0x08 | 0x04 | 0x10), Image(), Samples.WebpChunk("EXIF", Samples.ExifWith(1)), Samples.WebpChunk("XMP ", "<x/>"u8.ToArray()));
        var r = WebpEditor.Remove(webp, All);

        Assert.IsTrue(r.Changed);
        Assert.AreEqual(0, WebpEditor.Inspect(r.Data).Count);
        Assert.AreEqual((uint)(r.Data.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(r.Data.AsSpan(4)));
        Assert.AreEqual(0x10, r.Data[20]); // VP8X 플래그: 알파만 남음 (RIFF 12 + 청크 헤더 8)
        var expected = Samples.Webp(Samples.Vp8x(0x10), Image());
        CollectionAssert.AreEqual(expected, r.Data);
    }

    [TestMethod]
    public void RemoveExif_KeepsOrientationOnly_AndFlagStays()
    {
        var webp = Samples.Webp(Samples.Vp8x(0x08), Image(), Samples.WebpChunk("EXIF", Samples.ExifWith(3)));
        var r = WebpEditor.Remove(webp, new RemoveSpec(MetaKind.Exif));
        Assert.IsTrue(r.Changed);
        Assert.AreEqual(26, WebpEditor.Inspect(r.Data).Single().Length);
        Assert.AreEqual(0x08, r.Data[20]);
        Assert.IsFalse(WebpEditor.Remove(r.Data, new RemoveSpec(MetaKind.Exif)).Changed);
    }

    [TestMethod]
    public void RemoveXmpOnly_KeepsExifAndItsFlag()
    {
        var webp = Samples.Webp(Samples.Vp8x(0x0C), Image(), Samples.WebpChunk("EXIF", Samples.ExifWith(1)), Samples.WebpChunk("XMP ", "<x/>"u8.ToArray()));
        var r = WebpEditor.Remove(webp, new RemoveSpec(MetaKind.Xmp));
        Assert.AreEqual(MetaKind.Exif, WebpEditor.Inspect(r.Data).Single().Kind);
        Assert.AreEqual(0x08, r.Data[20]);
    }

    [TestMethod]
    public void Truncated_ThrowsMalformed()
    {
        var webp = Samples.Webp(Image(), Samples.WebpChunk("EXIF", Samples.ExifWith(1)));
        Assert.ThrowsException<MalformedImageException>(() => WebpEditor.Remove(webp[..^3], All));
    }

    [TestMethod]
    public void RealWebp_RemoveXmp_StillDecodesWithSamePixels()
    {
        using var src = new MagickImage(MagickColors.Blue, 8, 8);
        src.SetProfile(new ImageProfile("xmp", "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8.ToArray()));
        var webp = src.ToByteArray(MagickFormat.WebP);
        Assert.IsTrue(WebpEditor.Inspect(webp).Any(e => e.Kind == MetaKind.Xmp), "사전 조건: 샘플에 XMP가 있어야 한다");

        var r = WebpEditor.Remove(webp, new RemoveSpec(MetaKind.Xmp));
        Assert.AreEqual(0, WebpEditor.Inspect(r.Data).Count);
        using var a = new MagickImage(webp);
        using var b = new MagickImage(r.Data);
        CollectionAssert.AreEqual(a.ToByteArray(MagickFormat.Rgb), b.ToByteArray(MagickFormat.Rgb));
    }
}
