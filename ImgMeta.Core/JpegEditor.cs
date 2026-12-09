using System.Buffers.Binary;
using System.Text;

namespace ImgMeta.Core;

/// <summary>JPEG 세그먼트 단위 편집. SOS(이미지 데이터) 이후는 그대로 복사한다(재인코딩 없음).</summary>
public static class JpegEditor
{
    private readonly record struct Seg(byte Marker, int Start, int End, int DataStart);

    private static (List<Seg> Segs, int Sos) Parse(byte[] d)
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8)
            throw new MalformedImageException("JPEG 시그니처가 아닙니다.");

        var list = new List<Seg>();
        int pos = 2;
        while (true)
        {
            int start = pos;
            while (pos + 1 < d.Length && d[pos] == 0xFF && d[pos + 1] == 0xFF) pos++; // 채움 바이트
            if (pos + 1 >= d.Length || d[pos] != 0xFF)
                throw new MalformedImageException("JPEG 마커가 잘렸거나 잘못되었습니다.");

            byte m = d[pos + 1];
            if (m == 0xDA) return (list, start);
            if (m == 0xD9) throw new MalformedImageException("JPEG 이미지 데이터(SOS) 없이 끝났습니다.");
            if (m is 0x01 or (>= 0xD0 and <= 0xD8))
            {
                list.Add(new Seg(m, start, pos + 2, pos + 2));
                pos += 2;
                continue;
            }
            if (pos + 4 > d.Length) throw new MalformedImageException("JPEG 세그먼트가 잘렸습니다.");
            int len = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(pos + 2));
            if (len < 2 || pos + 2 + len > d.Length)
                throw new MalformedImageException("JPEG 세그먼트 길이가 파일 범위를 벗어납니다.");
            list.Add(new Seg(m, start, pos + 2 + len, pos + 4));
            pos += 2 + len;
        }
    }

    private static MetaKind? KindOf(byte[] d, Seg s, out string name)
    {
        ReadOnlySpan<byte> p = d.AsSpan(s.DataStart, s.End - s.DataStart);
        name = "";
        switch (s.Marker)
        {
            case 0xE1 when p.StartsWith("Exif\0\0"u8):
                name = "APP1 Exif";
                return MetaKind.Exif;
            case 0xE1 when p.StartsWith("http://ns.adobe.com/xap/1.0/\0"u8)
                        || p.StartsWith("http://ns.adobe.com/xmp/extension/\0"u8):
                name = "APP1 XMP";
                return MetaKind.Xmp;
            case 0xED when p.StartsWith("Photoshop 3.0\0"u8):
                name = "APP13 IPTC";
                return MetaKind.Iptc;
            case 0xFE:
                name = "COM";
                return MetaKind.Text;
        }
        return null;
    }

    public static IReadOnlyList<MetaEntry> Inspect(byte[] d)
    {
        var (segs, _) = Parse(d);
        var r = new List<MetaEntry>();
        foreach (var s in segs)
        {
            var kind = KindOf(d, s, out var name);
            if (kind is null) continue;
            int len = s.End - s.DataStart;
            string? value = kind switch
            {
                MetaKind.Text => Encoding.UTF8.GetString(d, s.DataStart, len),
                MetaKind.Xmp => Encoding.UTF8.GetString(d, s.DataStart, len).Substring(
                    Math.Min(len, d.AsSpan(s.DataStart, len).IndexOf((byte)0) + 1)),
                _ => null,
            };
            r.Add(new MetaEntry(kind.Value, name, value, len));
        }
        return r;
    }

    public static EditOutcome Remove(byte[] d, RemoveSpec spec)
    {
        var (segs, sos) = Parse(d);
        var notes = new List<string>();
        var ms = new MemoryStream(d.Length);
        ms.Write(d, 0, 2);
        bool changed = false, exifDone = false;

        foreach (var s in segs)
        {
            var kind = KindOf(d, s, out var name);
            if (kind is null || (spec.Kinds & kind.Value) == 0)
            {
                ms.Write(d, s.Start, s.End - s.Start);
                continue;
            }

            if (kind == MetaKind.Exif && !exifDone)
            {
                exifDone = true;
                var tiff = d.AsSpan(s.DataStart + 6, s.End - s.DataStart - 6);
                int o = ExifTools.ReadOrientation(tiff);
                if (o != 1)
                {
                    var minimal = ExifTools.OrientationOnly(o);
                    if (tiff.SequenceEqual(minimal))
                    {
                        ms.Write(d, s.Start, s.End - s.Start); // 이미 최소 EXIF: 변경 없음
                    }
                    else
                    {
                        ms.WriteByte(0xFF);
                        ms.WriteByte(0xE1);
                        int segLen = 2 + 6 + minimal.Length;
                        ms.WriteByte((byte)(segLen >> 8));
                        ms.WriteByte((byte)segLen);
                        ms.Write("Exif\0\0"u8);
                        ms.Write(minimal);
                        changed = true;
                        notes.Add($"APP1 Exif (Orientation {o} 유지)");
                    }
                    continue;
                }
            }
            changed = true;
            notes.Add(name);
        }
        ms.Write(d, sos, d.Length - sos);
        return changed ? new EditOutcome(ms.ToArray(), true, notes) : new EditOutcome(d, false, notes);
    }
}
