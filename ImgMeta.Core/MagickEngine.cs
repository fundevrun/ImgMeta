using ImageMagick;

namespace ImgMeta.Core;

/// <summary>재인코딩이 일어나는 경로. `--bake-orientation`, `--engine magick`, `show --all`에서만 쓴다(D-004).</summary>
public static class MagickEngine
{
    private static readonly string[] ProfileNames = ["exif", "xmp", "iptc"];

    /// <summary>`exif:*` 파생 값을 사람이 읽을 형태로 돌려준다(읽기 전용).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ExifValues(byte[] d)
    {
        using var img = new MagickImage(d);
        var r = new List<KeyValuePair<string, string>>();
        // exif:* 속성은 읽을 때 계산되어 AttributeNames에 없으므로 EXIF 프로필의 태그를 직접 읽는다.
        foreach (var v in img.GetExifProfile()?.Values ?? [])
            r.Add(new($"exif:{v.Tag}", Format(v.GetValue())));
        return r;
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        byte[] b => DecodeUserComment(b),
        Array a => string.Join(",", a.Cast<object?>()),
        _ => value.ToString() ?? "",
    };

    /// <summary>UserComment는 8바이트 문자셋 접두어 + 본문. A1111(piexif)은 "UNICODE\0" + UTF-16BE로 쓴다. (샘플 미확인: D-012)</summary>
    private static string DecodeUserComment(byte[] b)
    {
        if (b.Length >= 8)
        {
            var body = b.AsSpan(8);
            var prefix = System.Text.Encoding.ASCII.GetString(b, 0, 8).TrimEnd('\0');
            if (prefix == "UNICODE")
            {
                var enc = body.Length >= 2 && body[0] == 0xFF && body[1] == 0xFE
                    ? System.Text.Encoding.Unicode : System.Text.Encoding.BigEndianUnicode;
                return enc.GetString(body).TrimStart('﻿');
            }
            if (prefix == "ASCII") return System.Text.Encoding.ASCII.GetString(body);
        }
        return $"({b.Length} bytes)";
    }

    /// <summary>기존 PicZipVu RemoveTagsAndSave와 같은 동작을 종류/키 선택에 맞게 일반화했다.
    /// EXIF를 지울 때는 회전을 픽셀에 먼저 반영하고(AutoOrient) 전체를 재인코딩한다.</summary>
    public static EditOutcome Remove(byte[] d, RemoveSpec spec)
    {
        using var img = new MagickImage(d);
        // ':'가 든 이름은 exif:* 같은 파생 값이라 파일에 쓰이지 않는다. 텍스트 속성만 대상으로 한다.
        var attrs = img.AttributeNames.Where(n => !n.Contains(':')
            && ((spec.Kinds & MetaKind.Text) != 0 || spec.Keys?.Contains(n) == true)).ToList();
        var profiles = img.ProfileNames.Where(n => ProfileNames.Contains(n, StringComparer.OrdinalIgnoreCase)
            && (spec.Kinds & KindOf(n)) != 0).ToList();

        if (attrs.Count == 0 && profiles.Count == 0) return new EditOutcome(d, false, []);

        if (profiles.Contains("exif", StringComparer.OrdinalIgnoreCase)) img.AutoOrient();
        foreach (var n in attrs) img.RemoveAttribute(n);
        foreach (var n in profiles) img.RemoveProfile(n);

        using var ms = new MemoryStream();
        img.Write(ms, img.Format);
        return new EditOutcome(ms.ToArray(), true, [.. attrs, .. profiles]);
    }

    private static MetaKind KindOf(string profile) => profile.ToLowerInvariant() switch
    {
        "exif" => MetaKind.Exif,
        "xmp" => MetaKind.Xmp,
        "iptc" => MetaKind.Iptc,
        _ => MetaKind.None,
    };
}
