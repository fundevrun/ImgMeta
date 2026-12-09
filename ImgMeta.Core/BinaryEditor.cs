namespace ImgMeta.Core;

/// <summary>포맷을 바이트 시그니처로 판별해 PNG/JPEG/WEBP 편집기로 보내는 얇은 라우터.</summary>
public static class BinaryEditor
{
    public static ImageFormat? Detect(ReadOnlySpan<byte> d)
    {
        if (d.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ImageFormat.Png;
        if (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return ImageFormat.Jpeg;
        if (d.Length >= 12 && d[..4].SequenceEqual("RIFF"u8) && d.Slice(8, 4).SequenceEqual("WEBP"u8)) return ImageFormat.Webp;
        return null;
    }

    public static IReadOnlyList<MetaEntry> Inspect(byte[] d) => Detect(d) switch
    {
        ImageFormat.Png => PngEditor.Inspect(d),
        ImageFormat.Jpeg => JpegEditor.Inspect(d),
        ImageFormat.Webp => WebpEditor.Inspect(d),
        _ => throw new NotSupportedException("지원하지 않는 포맷입니다."),
    };

    public static EditOutcome Remove(byte[] d, RemoveSpec spec) => Detect(d) switch
    {
        ImageFormat.Png => PngEditor.Remove(d, spec),
        ImageFormat.Jpeg => JpegEditor.Remove(d, spec),
        ImageFormat.Webp => WebpEditor.Remove(d, spec),
        _ => throw new NotSupportedException("지원하지 않는 포맷입니다."),
    };
}
