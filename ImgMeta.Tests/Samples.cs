using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ImgMeta.Core;

namespace ImgMeta.Tests;

/// <summary>테스트용 샘플 이미지 빌더. 구조만 맞춘 가짜 JPEG/WEBP와, 실제로 디코드되는 1x1 PNG를 만든다.</summary>
internal static class Samples
{
    public static readonly byte[] ScanBytes = [0x11, 0x22, 0xFF, 0x00, 0x33, 0x44, 0x55];

    // ---- PNG ----
    public static byte[] PngChunk(string type, byte[] data)
    {
        var t = Encoding.ASCII.GetBytes(type);
        var ms = new MemoryStream();
        var n = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(n, (uint)data.Length);
        ms.Write(n);
        ms.Write(t);
        ms.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(n, Crc32.Compute(t, data));
        ms.Write(n);
        return ms.ToArray();
    }

    public static byte[] Text(string key, string value) =>
        PngChunk("tEXt", [.. Encoding.ASCII.GetBytes(key), 0, .. Encoding.Latin1.GetBytes(value)]);

    public static byte[] Xmp(string xml) =>
        PngChunk("iTXt", [.. Encoding.ASCII.GetBytes("XML:com.adobe.xmp"), 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(xml)]);

    public static byte[] ExifChunk(int orientation) => PngChunk("eXIf", ExifWith(orientation));

    /// <summary>Orientation 외에 다른 태그(Make)를 하나 더 가진 TIFF. 최소 EXIF와 구분되게 한다.</summary>
    public static byte[] ExifWith(int orientation) =>
    [
        0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
        0x02, 0x00,
        0x0F, 0x01, 0x02, 0x00, 0x02, 0x00, 0x00, 0x00, (byte)'A', 0x00, 0x00, 0x00,                    // Make = "A"
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,           // Orientation
        0x00, 0x00, 0x00, 0x00,
    ];

    public static byte[] Png(params byte[][] metaChunks)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0), 1);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), 1);
        ihdr[8] = 8; ihdr[9] = 2; // 8비트 RGB
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true)) z.Write(new byte[] { 0, 255, 0, 0 });

        var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        ms.Write(PngChunk("IHDR", ihdr));
        foreach (var c in metaChunks) ms.Write(c);
        ms.Write(PngChunk("IDAT", raw.ToArray()));
        ms.Write(PngChunk("IEND", []));
        return ms.ToArray();
    }

    /// <summary>메타데이터가 아닌 청크(IHDR/IDAT/IEND 등)의 바이트를 이어 붙인다. 삭제 후에도 같아야 한다.</summary>
    public static byte[] NonMetaPngBytes(byte[] png)
    {
        var ms = new MemoryStream();
        int pos = 8;
        while (pos < png.Length)
        {
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type is not ("tEXt" or "zTXt" or "iTXt" or "eXIf")) ms.Write(png, pos, 12 + len);
            pos += 12 + len;
        }
        return ms.ToArray();
    }

    // ---- JPEG (구조만 맞춘 가짜) ----
    public static byte[] JpegSeg(byte marker, byte[] payload)
    {
        var ms = new MemoryStream();
        ms.WriteByte(0xFF);
        ms.WriteByte(marker);
        ms.WriteByte((byte)((payload.Length + 2) >> 8));
        ms.WriteByte((byte)(payload.Length + 2));
        ms.Write(payload);
        return ms.ToArray();
    }

    public static byte[] JpegExif(int orientation) => JpegSeg(0xE1, [.. "Exif\0\0"u8.ToArray(), .. ExifWith(orientation)]);
    public static byte[] JpegXmp(string xml) => JpegSeg(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8.ToArray(), .. Encoding.UTF8.GetBytes(xml)]);
    public static byte[] JpegIptc() => JpegSeg(0xED, [.. "Photoshop 3.0\0"u8.ToArray(), 0x38, 0x42, 0x49, 0x4D]);
    public static byte[] JpegCom(string s) => JpegSeg(0xFE, Encoding.UTF8.GetBytes(s));
    public static byte[] JpegIcc() => JpegSeg(0xE2, [.. "ICC_PROFILE\0"u8.ToArray(), 1, 1, 9, 9]);

    public static byte[] Jpeg(params byte[][] segs)
    {
        var ms = new MemoryStream();
        ms.Write(new byte[] { 0xFF, 0xD8 });
        ms.Write(JpegSeg(0xE0, [.. "JFIF\0"u8.ToArray(), 1, 1, 0, 0, 1, 0, 1, 0, 0]));
        foreach (var s in segs) ms.Write(s);
        ms.Write(JpegSeg(0xDB, [0, 1, 2, 3]));
        ms.Write(new byte[] { 0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00 });
        ms.Write(ScanBytes);
        ms.Write(new byte[] { 0xFF, 0xD9 });
        return ms.ToArray();
    }

    /// <summary>SOS 마커부터 끝까지(이미지 데이터). 삭제 후에도 같아야 한다.</summary>
    public static byte[] FromSos(byte[] jpeg)
    {
        for (int i = 2; i + 1 < jpeg.Length; i++)
            if (jpeg[i] == 0xFF && jpeg[i + 1] == 0xDA) return jpeg[i..];
        throw new InvalidOperationException("SOS 없음");
    }

    // ---- WEBP (구조만 맞춘 가짜) ----
    public static byte[] WebpChunk(string id, byte[] data)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(id));
        var n = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(n, (uint)data.Length);
        ms.Write(n);
        ms.Write(data);
        if ((data.Length & 1) == 1) ms.WriteByte(0);
        return ms.ToArray();
    }

    public static byte[] Vp8x(byte flags) => WebpChunk("VP8X", [flags, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

    public static byte[] Webp(params byte[][] chunks)
    {
        var body = new MemoryStream();
        body.Write("WEBP"u8);
        foreach (var c in chunks) body.Write(c);
        var ms = new MemoryStream();
        ms.Write("RIFF"u8);
        var n = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(n, (uint)body.Length);
        ms.Write(n);
        ms.Write(body.ToArray());
        return ms.ToArray();
    }

    public static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "imgmeta-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
