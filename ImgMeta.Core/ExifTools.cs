using System.Buffers.Binary;

namespace ImgMeta.Core;

/// <summary>Orientation만 읽고 쓰는 최소 TIFF/EXIF 도구. 바이너리 삭제가 회전 정보를 잃지 않게 한다(D-008).</summary>
public static class ExifTools
{
    /// <summary>"Exif\0\0" 머리말이 있으면 떼어 TIFF 블록만 돌려준다.</summary>
    public static ReadOnlySpan<byte> StripHeader(ReadOnlySpan<byte> payload) =>
        payload.StartsWith("Exif\0\0"u8) ? payload[6..] : payload;

    /// <summary>TIFF 블록에서 Orientation(1~8)을 읽는다. 없거나 깨졌으면 1.</summary>
    public static int ReadOrientation(ReadOnlySpan<byte> tiff)
    {
        var t = tiff.ToArray(); // 로컬 함수가 span을 캡처할 수 없어 복사한다(EXIF는 수 KB)
        if (t.Length < 8) return 1;
        bool le = t[0] == 'I' && t[1] == 'I';
        if (!le && !(t[0] == 'M' && t[1] == 'M')) return 1;

        int U16(long o) => o < 0 || o + 2 > t.Length ? 0
            : le ? BinaryPrimitives.ReadUInt16LittleEndian(t.AsSpan((int)o)) : BinaryPrimitives.ReadUInt16BigEndian(t.AsSpan((int)o));
        long U32(long o) => o < 0 || o + 4 > t.Length ? long.MaxValue
            : le ? BinaryPrimitives.ReadUInt32LittleEndian(t.AsSpan((int)o)) : BinaryPrimitives.ReadUInt32BigEndian(t.AsSpan((int)o));

        if (U16(2) != 42) return 1;
        long ifd = U32(4);
        int n = U16(ifd);
        for (int i = 0; i < n; i++)
        {
            long e = ifd + 2 + i * 12L;
            if (e + 12 > t.Length) break;
            if (U16(e) == 0x0112)
            {
                int v = U16(e + 8);
                return v is >= 1 and <= 8 ? v : 1;
            }
        }
        return 1;
    }

    /// <summary>Orientation 태그 하나만 든 26바이트 TIFF 블록.</summary>
    public static byte[] OrientationOnly(int orientation) =>
    [
        0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,   // II, 42, IFD0 offset 8
        0x01, 0x00,                                       // 항목 1개
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,                           // 다음 IFD 없음
    ];
}
