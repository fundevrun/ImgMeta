namespace ImgMeta.Core;

/// <summary>A1111 `parameters` 형식을 프롬프트 / Negative prompt / 설정으로 나눈다.
/// 마지막 "Steps: " 줄부터가 설정, "Negative prompt:" 줄부터가 네거티브. (샘플 미확인: D-012)</summary>
public static class ParametersParser
{
    private const string NegativePrefix = "Negative prompt:";

    public static (string Prompt, string? Negative, string? Settings) Split(string s)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n');
        string? settings = null;
        int end = lines.Length;
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].StartsWith("Steps: ", StringComparison.Ordinal)) continue;
            settings = string.Join("\n", lines[i..]);
            end = i;
            break;
        }
        int neg = Array.FindIndex(lines, 0, end, l => l.StartsWith(NegativePrefix, StringComparison.Ordinal));
        var prompt = string.Join("\n", lines[..(neg >= 0 ? neg : end)]).Trim();
        string? negative = neg >= 0 ? string.Join("\n", lines[neg..end])[NegativePrefix.Length..].Trim() : null;
        return (prompt, negative, settings);
    }
}
