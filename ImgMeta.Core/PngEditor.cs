using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ImgMeta.Core;

/// <summary>PNG 청크 단위 편집. 이미지 데이터(IDAT 등)는 한 바이트도 건드리지 않는다(D-004).</summary>
public static class PngEditor
{
    private const string XmpKey = "XML:com.adobe.xmp";
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly record struct Chunk(string Type, int Start, int DataLength)
    {
        public int DataStart => Start + 8;
        public int End => Start + 12 + DataLength;
    }

    private static (List<Chunk> Chunks, int Tail) Parse(byte[] d)
    {
        if (d.Length < 8 || !d.AsSpan(0, 8).SequenceEqual(Signature))
            throw new MalformedImageException("PNG 시그니처가 아닙니다.");

        var list = new List<Chunk>();
        int pos = 8;
        while (pos < d.Length)
        {
            if (pos + 12 > d.Length) throw new MalformedImageException("PNG 청크가 잘렸습니다.");
            uint len = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(pos));
            if (len > int.MaxValue || (long)pos + 12 + len > d.Length)
                throw new MalformedImageException("PNG 청크 길이가 파일 범위를 벗어납니다.");
            var type = Encoding.ASCII.GetString(d, pos + 4, 4);
            list.Add(new Chunk(type, pos, (int)len));
            pos += 12 + (int)len;
            if (type == "IEND") break;
        }
        if (list.Count == 0 || list[0].Type != "IHDR") throw new MalformedImageException("PNG IHDR가 없습니다.");
        if (list[^1].Type != "IEND") throw new MalformedImageException("PNG IEND가 없습니다(파일이 잘렸을 수 있음).");
        return (list, pos);
    }

    private static bool IsText(Chunk c) => c.Type is "tEXt" or "zTXt" or "iTXt";

    private static string? KeyOf(byte[] d, Chunk c)
    {
        int z = Array.IndexOf(d, (byte)0, c.DataStart, c.DataLength);
        return z < 0 ? null : Encoding.Latin1.GetString(d, c.DataStart, z - c.DataStart);
    }

    private static MetaKind? KindOf(byte[] d, Chunk c, out string name)
    {
        name = c.Type;
        if (c.Type == "eXIf") return MetaKind.Exif;
        if (!IsText(c)) return null;
        name = KeyOf(d, c) ?? "";
        return c.Type == "iTXt" && name == XmpKey ? MetaKind.Xmp : MetaKind.Text;
    }

    private static string? ValueOf(byte[] d, Chunk c, string key)
    {
        try
        {
            int p = c.DataStart + key.Length + 1;
            int end = c.DataStart + c.DataLength;
            switch (c.Type)
            {
                case "tEXt":
                    return Encoding.Latin1.GetString(d, p, end - p);
                case "zTXt":
                    return Inflate(d, p + 1, end - p - 1, Encoding.Latin1);
                case "iTXt":
                    bool compressed = d[p] == 1;
                    p += 2;
                    for (int i = 0; i < 2; i++)
                    {
                        int z = Array.IndexOf(d, (byte)0, p, end - p);
                        if (z < 0) return null;
                        p = z + 1;
                    }
                    return compressed ? Inflate(d, p, end - p, Encoding.UTF8) : Encoding.UTF8.GetString(d, p, end - p);
            }
        }
        catch (Exception) { }
        return null;
    }

    private static string Inflate(byte[] d, int off, int len, Encoding enc)
    {
        using var z = new ZLibStream(new MemoryStream(d, off, len), CompressionMode.Decompress);
        using var o = new MemoryStream();
        z.CopyTo(o);
        return enc.GetString(o.ToArray());
    }

    public static IReadOnlyList<MetaEntry> Inspect(byte[] d)
    {
        var (chunks, _) = Parse(d);
        var r = new List<MetaEntry>();
        foreach (var c in chunks)
        {
            var kind = KindOf(d, c, out var name);
            if (kind is null) continue;
            r.Add(new MetaEntry(kind.Value, name, kind == MetaKind.Exif ? null : ValueOf(d, c, name), c.DataLength));
        }
        return r;
    }

    public static EditOutcome Remove(byte[] d, RemoveSpec spec)
    {
        var (chunks, tail) = Parse(d);
        var notes = new List<string>();
        var ms = new MemoryStream(d.Length);
        ms.Write(Signature);
        bool changed = false, orientationDone = false;

        foreach (var c in chunks)
        {
            var kind = KindOf(d, c, out var name);
            bool drop = kind is not null && ((spec.Kinds & kind.Value) != 0
                || (kind == MetaKind.Text && spec.Keys is not null && spec.Keys.Contains(name)));
            if (!drop)
            {
                ms.Write(d, c.Start, c.End - c.Start);
                continue;
            }

            if (kind == MetaKind.Exif && !orientationDone)
            {
                orientationDone = true;
                var payload = d.AsSpan(c.DataStart, c.DataLength);
                int o = ExifTools.ReadOrientation(ExifTools.StripHeader(payload));
                if (o != 1)
                {
                    var minimal = ExifTools.OrientationOnly(o);
                    if (payload.SequenceEqual(minimal))
                    {
                        ms.Write(d, c.Start, c.End - c.Start); // 이미 최소 EXIF: 변경 없음(재실행해도 같은 결과)
                    }
                    else
                    {
                        WriteChunk(ms, "eXIf", minimal);
                        changed = true;
                        notes.Add($"eXIf (Orientation {o} 유지)");
                    }
                    continue;
                }
            }
            changed = true;
            notes.Add(name);
        }
        ms.Write(d, tail, d.Length - tail);
        return changed ? new EditOutcome(ms.ToArray(), true, notes) : new EditOutcome(d, false, notes);
    }

    /// <summary>키 이름 규칙 검사. ':'가 든 이름은 ImageMagick 파생 값으로 취급되어 거부한다(D-006).</summary>
    public static void Validate(string key, string value)
    {
        if (key.Length is < 1 or > 79 || key.Any(ch => ch < ' ' || ch > '~'))
            throw new ArgumentException($"키 '{key}': 1~79자의 ASCII 출력 문자만 쓸 수 있습니다.");
        if (key.Contains(':'))
            throw new ArgumentException($"키 '{key}': ':'가 든 키는 사용할 수 없습니다.");
        if (value.Contains('\0'))
            throw new ArgumentException($"키 '{key}': 값에 NUL 문자를 넣을 수 없습니다.");
    }

    /// <summary>텍스트 키를 설정한다. 같은 키가 있으면 교체, 없으면 첫 IDAT 앞에 추가. ASCII 값은 tEXt, 그 외는 iTXt(UTF-8).</summary>
    public static EditOutcome SetText(byte[] d, IReadOnlyList<KeyValuePair<string, string>> items)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in items)
        {
            Validate(k, v);
            map[k] = v;
        }

        var (chunks, tail) = Parse(d);
        var ms = new MemoryStream(d.Length + 64);
        ms.Write(Signature);
        bool inserted = false;
        foreach (var c in chunks)
        {
            if (!inserted && c.Type == "IDAT")
            {
                foreach (var (k, v) in map) WriteTextChunk(ms, k, v);
                inserted = true;
            }
            if (KindOf(d, c, out var name) == MetaKind.Text && map.ContainsKey(name)) continue;
            ms.Write(d, c.Start, c.End - c.Start);
        }
        if (!inserted) throw new MalformedImageException("PNG IDAT가 없습니다.");
        ms.Write(d, tail, d.Length - tail);

        var result = ms.ToArray();
        bool changed = !result.AsSpan().SequenceEqual(d);
        return changed ? new EditOutcome(result, true, map.Keys.ToList()) : new EditOutcome(d, false, []);
    }

    private static void WriteTextChunk(MemoryStream ms, string key, string value)
    {
        var k = Encoding.ASCII.GetBytes(key);
        if (value.All(ch => ch < 0x80))
        {
            WriteChunk(ms, "tEXt", [.. k, 0, .. Encoding.ASCII.GetBytes(value)]);
        }
        else
        {
            // key\0 + 압축 플래그 0 + 방식 0 + 언어 태그 "" \0 + 번역 키 "" \0 + UTF-8 본문
            WriteChunk(ms, "iTXt", [.. k, 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(value)]);
        }
    }

    private static void WriteChunk(MemoryStream ms, string type, byte[] data)
    {
        var t = Encoding.ASCII.GetBytes(type);
        Span<byte> n = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(n, (uint)data.Length);
        ms.Write(n);
        ms.Write(t);
        ms.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(n, Crc32.Compute(t, data));
        ms.Write(n);
    }
}
