using System.Globalization;

namespace WinClean.Helpers;

public static class ByteSizeFormatter
{
    private static readonly string[] Suffixes = ["B", "KB", "MB", "GB", "TB"];
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Format(long bytes)
    {
        if (bytes <= 0) return "0 B";

        double value = bytes;
        int suffixIndex = 0;

        while (value >= 1024 && suffixIndex < Suffixes.Length - 1)
        {
            value /= 1024;
            suffixIndex++;
        }

        return suffixIndex == 0
            ? $"{bytes} B"
            : $"{value.ToString("0.##", PtBr)} {Suffixes[suffixIndex]}";
    }
}
