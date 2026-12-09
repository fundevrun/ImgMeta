using System.Buffers.Binary;
using System.Text;

namespace ImgMeta.Core;

/// <summary>WEBP(RIFF) 청크 단위 편집. EXIF/XMP 청크만 빼고 RIFF 크기와 VP8X 플래그를 맞춘다.</summary>
public static class WebpEditor
{
    private const byte ExifFlag = 0x08, XmpFlag = 0x04;

    private readonly record struct Chunk(string Id, int Start, int DataStart, int Size, int End);

    private static (List<Chunk> Chunks, int RiffEnd) Parse(byte[] d)
    {
        if (d.Length < 12 || !d.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !d.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            throw new MalformedImageException("WEBP 시그니처가 아닙니다.");

        long riffEnd = 8L + BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
        if (riffEnd > d.Length) throw new MalformedImageException("WEBP 파일이 잘렸습니다.");
        if (riffEnd < 12) throw new MalformedImageException("WEBP RIFF 크기가 잘못되었습니다.");

        var list = new List<Chunk>();
        int pos = 12;
        while (pos < riffEnd)
        {
            if (pos + 8 > riffEnd) throw new MalformedImageException("WEBP 청크 헤더가 잘렸습니다.");
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos + 4));
            long dataEnd = pos + 8L + size;
            if (dataEnd > riffEnd) throw new MalformedImageException("WEBP 청크 길이가 파일 범위를 벗어납니다.");
            int end = (int)Math.Min(dataEnd + (size & 1), riffEnd);
            list.Add(new Chunk(Encoding.ASCII.GetString(d, pos, 4), pos, pos + 8, (int)size, end));
            pos = end;
        }
        return (list, (int)riffEnd);
    }

    public static IReadOnlyList<MetaEntry> Inspect(byte[] d)
    {
        var (chunks, _) = Parse(d);
        var r = new List<MetaEntry>();
        foreach (var c in chunks)
        {
            if (c.Id == "EXIF") r.Add(new MetaEntry(MetaKind.Exif, "EXIF", null, c.Size));
            else if (c.Id == "XMP ") r.Add(new MetaEntry(MetaKind.Xmp, "XMP", Encoding.UTF8.GetString(d, c.DataStart, c.Size), c.Size));
        }
        return r;
    }

    public static EditOutcome Remove(byte[] d, RemoveSpec spec)
    {
        var (chunks, riffEnd) = Parse(d);
        bool dropExif = (spec.Kinds & MetaKind.Exif) != 0, dropXmp = (spec.Kinds & MetaKind.Xmp) != 0;
        var notes = new List<string>();
        var ms = new MemoryStream(d.Length);
        ms.Write(d, 0, 12);
        int vp8xFlagPos = -1;
        bool exifRemains = false, xmpRemains = false, changed = false, orientationDone = false;

        foreach (var c in chunks)
        {
            if (c.Id == "EXIF")
            {
                if (dropExif)
                {
                    if (!orientationDone)
                    {
                        orientationDone = true;
                        var payload = d.AsSpan(c.DataStart, c.Size);
                        int o = ExifTools.ReadOrientation(ExifTools.StripHeader(payload));
                        if (o != 1)
                        {
                            exifRemains = true;
                            var minimal = ExifTools.OrientationOnly(o);
                            if (payload.SequenceEqual(minimal))
                            {
                                ms.Write(d, c.Start, c.End - c.Start); // 이미 최소 EXIF: 변경 없음
                            }
                            else
                            {
                                WriteChunk(ms, "EXIF", minimal);
                                changed = true;
                                notes.Add($"EXIF (Orientation {o} 유지)");
                            }
                            continue;
                        }
                    }
                    changed = true;
                    notes.Add("EXIF");
                    continue;
                }
                exifRemains = true;
            }
            else if (c.Id == "XMP ")
            {
                if (dropXmp)
                {
                    changed = true;
                    notes.Add("XMP");
                    continue;
                }
                xmpRemains = true;
            }
            else if (c.Id == "VP8X" && c.Size >= 10)
            {
                vp8xFlagPos = (int)ms.Position + 8;
            }
            ms.Write(d, c.Start, c.End - c.Start);
        }
        if (!changed) return new EditOutcome(d, false, notes);

        int mainLength = (int)ms.Length;
        ms.Write(d, riffEnd, d.Length - riffEnd); // RIFF 뒤에 붙은 여분 바이트는 그대로 보존
        var result = ms.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)(mainLength - 8));
        if (vp8xFlagPos >= 0)
        {
            if (!exifRemains) result[vp8xFlagPos] &= unchecked((byte)~ExifFlag);
            if (!xmpRemains) result[vp8xFlagPos] &= unchecked((byte)~XmpFlag);
        }
        return new EditOutcome(result, true, notes);
    }

    private static void WriteChunk(MemoryStream ms, string id, byte[] data)
    {
        Span<byte> n = stackalloc byte[4];
        ms.Write(Encoding.ASCII.GetBytes(id));
        BinaryPrimitives.WriteUInt32LittleEndian(n, (uint)data.Length);
        ms.Write(n);
        ms.Write(data);
        if ((data.Length & 1) == 1) ms.WriteByte(0);
    }
}
