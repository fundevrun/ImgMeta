namespace ImgMeta.Core;

public enum ImageFormat { Png, Jpeg, Webp }

[Flags]
public enum MetaKind { None = 0, Text = 1, Exif = 2, Xmp = 4, Iptc = 8, All = 15 }

public enum Engine { Auto, Binary, Magick }

/// <summary>구조가 깨졌거나 잘린 파일. 바이너리 편집기는 이 경우 아무것도 쓰지 않는다(D-005).</summary>
public sealed class MalformedImageException(string message) : Exception(message);

public sealed record MetaEntry(MetaKind Kind, string Name, string? Value, int Length);

/// <summary>Kinds: 종류별 삭제. Keys: PNG 텍스트 키 이름 지정 삭제(두 조건의 합집합).</summary>
public sealed record RemoveSpec(MetaKind Kinds, IReadOnlyCollection<string>? Keys = null);

public sealed record EditOutcome(byte[] Data, bool Changed, IReadOnlyList<string> Notes);
