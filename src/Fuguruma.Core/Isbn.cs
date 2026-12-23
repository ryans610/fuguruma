namespace Fuguruma.Core;

/// <summary>把各種寫法的 ISBN 統一成 13 碼數字。</summary>
public static class Isbn
{
    public static bool TryNormalize(string? input, out long isbn13)
    {
        isbn13 = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;

        Span<char> s = stackalloc char[13];
        var n = 0;
        foreach (var c in input)
        {
            if (c is '-' or ' ' or '\u2010' or '\u2011' or '\u2013') continue;
            if (n == 13 || !(char.IsAsciiDigit(c) || c is 'X' or 'x')) return false;
            s[n++] = char.ToUpperInvariant(c);
        }

        if (n == 10)
        {
            var sum = 0;
            for (var i = 0; i < 10; i++)
            {
                if (s[i] == 'X' && i != 9) return false;
                sum += (s[i] == 'X' ? 10 : s[i] - '0') * (10 - i);
            }
            if (sum % 11 != 0) return false;

            Span<char> t = stackalloc char[13];
            "978".CopyTo(t);
            s[..9].CopyTo(t[3..]);
            t[12] = CheckDigit(t);
            isbn13 = long.Parse(t);
            return true;
        }

        if (n != 13 || s.Contains('X')) return false;
        if (!s.StartsWith("978") && !s.StartsWith("979")) return false;   // 排除書背上的價格條碼
        if (s[12] != CheckDigit(s)) return false;
        isbn13 = long.Parse(s);
        return true;
    }

    private static char CheckDigit(ReadOnlySpan<char> s)
    {
        var sum = 0;
        for (var i = 0; i < 12; i++) sum += (s[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (char)('0' + (10 - sum % 10) % 10);
    }
}
