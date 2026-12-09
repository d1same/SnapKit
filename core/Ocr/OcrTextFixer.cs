using System.Text;

namespace SnapKit;

/// <summary>
/// Conservative, context-aware post-processor for classic OCR confusions
/// (<c>0</c>/<c>O</c>/<c>o</c> and <c>1</c>/<c>l</c>/<c>I</c>/<c>|</c>).
/// Only rewrites unambiguous numeric, hex, and pure-word patterns so serial keys, passwords,
/// UUIDs, Store IDs, and technical alphanumeric tokens (<c>9PHTKVBK521J</c>, <c>CO2</c>,
/// <c>5G</c>, <c>x64</c>, <c>eth0</c>, <c>P@ssw0rd</c>) are never corrupted.
/// </summary>
public static class OcrTextFixer
{
    private static readonly string[] NumericUnits =
    {
        "px", "pt", "em", "rem", "ms", "ns", "us", "fps", "dpi", "ghz", "mhz", "khz", "hz",
        "tb", "gb", "mb", "kb", "kg", "mg", "lb", "lbs", "oz", "km", "cm", "mm", "mi", "ft",
        "st", "nd", "rd", "th", "am", "pm", "s", "m", "h", "b"
    };

    public static string FixToken(string token)
    {
        if (string.IsNullOrEmpty(token))
            return token;

        // Preserve leading/trailing outer punctuation while inspecting the core token.
        int start = 0;
        int end = token.Length;
        while (start < end && IsOuterLeadingPunct(token[start]))
            start++;
        while (end > start && IsOuterTrailingPunct(token[end - 1]))
            end--;

        if (start >= end)
            return token;

        string prefix = token[..start];
        string core = token[start..end];
        string suffix = token[end..];

        string fixedCore = TryFixHex(core)
            ?? TryFixNumeric(core)
            ?? TryFixWord(core)
            ?? core;

        return ReferenceEquals(fixedCore, core) ? token : prefix + fixedCore + suffix;
    }

    /// <summary>Rebuilds a clean single-line string from fixed tokens when any token on that line changed.</summary>
    public static string FixLine(string rawLine, IReadOnlyList<string> rawWords, IReadOnlyList<string> fixedWords)
    {
        bool anyChanged = false;
        int count = Math.Min(rawWords.Count, fixedWords.Count);
        for (int i = 0; i < count; i++)
        {
            if (!string.Equals(rawWords[i], fixedWords[i], StringComparison.Ordinal))
            {
                anyChanged = true;
                break;
            }
        }
        if (!anyChanged)
            return rawLine;

        // Replace each changed raw word sequentially inside rawLine to preserve original spacing.
        var sb = new StringBuilder(rawLine.Length);
        int cursor = 0;
        for (int i = 0; i < count; i++)
        {
            string rw = rawWords[i];
            if (string.IsNullOrEmpty(rw))
                continue;
            int idx = rawLine.IndexOf(rw, cursor, StringComparison.Ordinal);
            if (idx < 0)
                return string.Join(" ", fixedWords);
            sb.Append(rawLine, cursor, idx - cursor);
            sb.Append(fixedWords[i]);
            cursor = idx + rw.Length;
        }
        if (cursor < rawLine.Length)
            sb.Append(rawLine, cursor, rawLine.Length - cursor);
        return sb.ToString();
    }

    private static string? TryFixHex(string core)
    {
        // 0x... / 0X... hex literals (e.g. 0x1O -> 0x10, 0xFFl0 -> 0xFF10)
        if (core.Length >= 3 && (core[0] == '0' || core[0] == 'O' || core[0] == 'o') && (core[1] == 'x' || core[1] == 'X'))
        {
            bool hasRealHexDigit = false;
            bool hasConfused = core[0] != '0';
            for (int i = 2; i < core.Length; i++)
            {
                char c = core[i];
                if (IsHexDigit(c))
                {
                    if (char.IsDigit(c) || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))
                        hasRealHexDigit = true;
                }
                else if (IsNumericConfused(c))
                {
                    hasConfused = true;
                }
                else
                {
                    return null;
                }
            }
            if (!hasRealHexDigit || !hasConfused)
                return null;

            var chars = core.ToCharArray();
            chars[0] = '0';
            for (int i = 2; i < chars.Length; i++)
                chars[i] = ToDigitIfConfused(chars[i]);
            return new string(chars);
        }

        // CSS #RRGGBB / #AARRGGBB hex colors (require 6 or 8 chars + at least one real digit or uppercase A-F so #hashtags stay safe)
        if (core[0] == '#' && (core.Length == 7 || core.Length == 9))
        {
            bool hasRealDigitOrUpperHex = false;
            bool hasConfused = false;
            for (int i = 1; i < core.Length; i++)
            {
                char c = core[i];
                if (char.IsDigit(c) || (c >= 'A' && c <= 'F'))
                    hasRealDigitOrUpperHex = true;
                else if (c >= 'a' && c <= 'f')
                    continue;
                else if (IsNumericConfused(c))
                    hasConfused = true;
                else
                    return null;
            }
            if (!hasRealDigitOrUpperHex || !hasConfused)
                return null;

            var chars = core.ToCharArray();
            for (int i = 1; i < chars.Length; i++)
                chars[i] = ToDigitIfConfused(chars[i]);
            return new string(chars);
        }

        return null;
    }

    private static string? TryFixNumeric(string core)
    {
        // Handle optional version prefix 'v' / 'V' (e.g. vO.5.6 -> v0.5.6)
        int bodyStart = 0;
        if (core.Length >= 3 && (core[0] == 'v' || core[0] == 'V') && (char.IsDigit(core[1]) || IsNumericConfused(core[1])))
            bodyStart = 1;

        // Handle optional leading currency / sign inside core (e.g. $1O.50, -1O0, +1O%)
        bool hasNumericMarker = bodyStart > 0;
        while (bodyStart < core.Length && core[bodyStart] is '$' or '€' or '£' or '¥' or '+' or '-')
        {
            hasNumericMarker = true;
            bodyStart++;
        }

        // Handle optional trailing % or known unit suffix (e.g. 1OO%, 12Opx, 1O0ms)
        int bodyEnd = core.Length;
        if (bodyEnd > bodyStart && core[bodyEnd - 1] == '%')
        {
            hasNumericMarker = true;
            bodyEnd--;
        }
        else
        {
            int stripped = StripKnownUnitSuffix(core, bodyStart, bodyEnd);
            if (stripped != bodyEnd)
                hasNumericMarker = true;
            bodyEnd = stripped;
        }

        int len = bodyEnd - bodyStart;
        if (len < 2)
            return null;

        int digitCount = 0;
        int confusedCount = 0;
        for (int i = bodyStart; i < bodyEnd; i++)
        {
            char c = core[i];
            if (char.IsDigit(c))
            {
                digitCount++;
            }
            else if (IsNumericConfused(c))
            {
                confusedCount++;
            }
            else if (c is '.' or ',' or ':' or '-' or '/' or '×' or 'x')
            {
                // 'x' only allowed as dimension separator between numeric chars (e.g. 192Ox1O8O)
                if (c == 'x')
                {
                    bool leftOk = i > bodyStart && (char.IsDigit(core[i - 1]) || IsNumericConfused(core[i - 1]));
                    bool rightOk = i + 1 < bodyEnd && (char.IsDigit(core[i + 1]) || IsNumericConfused(core[i + 1]));
                    if (!leftOk || !rightOk)
                        return null;
                }
                hasNumericMarker = true;
            }
            else
            {
                return null;
            }
        }

        if (digitCount == 0 || confusedCount == 0)
            return null;

        // Avoid turning "2l" (2 liters) into "21": skip 2-char token ending in lowercase 'l'.
        if (len == 2 && core[bodyEnd - 1] == 'l')
            return null;

        // Without an explicit numeric marker (currency, %, unit, decimal/comma/colon),
        // require digits to at least match confused letters on longer tokens.
        if (!hasNumericMarker && len > 4 && digitCount < confusedCount)
            return null;

        var chars = core.ToCharArray();
        bool changed = false;
        for (int i = bodyStart; i < bodyEnd; i++)
        {
            char next = ToDigitIfConfused(chars[i]);
            if (next != chars[i])
            {
                chars[i] = next;
                changed = true;
            }
        }
        return changed ? new string(chars) : null;
    }

    private static string? TryFixWord(string core)
    {
        if (core.Length < 3)
            return null;

        int confusedIdx = -1;
        int confusedCount = 0;
        for (int i = 0; i < core.Length; i++)
        {
            char c = core[i];
            if (i == 0 && char.IsUpper(c))
                continue;
            if (char.IsLower(c) || c == '\'')
                continue;
            if (c is '0' or '1' or '|')
            {
                confusedIdx = i;
                confusedCount++;
                if (confusedCount > 1)
                    return null;
                continue;
            }
            // Any uppercase after index 0, other digit, or symbol (like P@ssw0rd, camelCase, serials) -> leave untouched!
            return null;
        }

        if (confusedCount != 1 || confusedIdx < 0)
            return null;

        char ch = core[confusedIdx];

        // Leading '0' before >= 2 lowercase letters (e.g. "0pen" -> "Open", "0nly" -> "Only")
        if (confusedIdx == 0)
        {
            if (ch == '0' && core.Length >= 3 && char.IsLower(core[1]) && char.IsLower(core[2]))
                return "O" + core[1..];
            return null;
        }

        // Never rewrite trailing digits (e.g. "eth0", "user1", "col0", "item1")
        if (confusedIdx == core.Length - 1)
            return null;

        // Internal confused char surrounded on both sides by lowercase letters (e.g. "he1lo", "fi1e", "c0py", "f0r")
        if (char.IsLower(core[confusedIdx - 1]) && char.IsLower(core[confusedIdx + 1]))
        {
            char replacement = ch == '0' ? 'o' : 'l';
            var chars = core.ToCharArray();
            chars[confusedIdx] = replacement;
            return new string(chars);
        }

        return null;
    }

    private static int StripKnownUnitSuffix(string core, int start, int end)
    {
        int len = end - start;
        foreach (string unit in NumericUnits)
        {
            if (len <= unit.Length)
                continue;
            int idx = end - unit.Length;
            if (core.AsSpan(idx, unit.Length).Equals(unit.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                // Only strip if the character immediately before the unit is a digit or confused numeric char
                char prev = core[idx - 1];
                if (char.IsDigit(prev) || IsNumericConfused(prev))
                    return idx;
            }
        }
        return end;
    }

    private static bool IsNumericConfused(char c) => c is 'O' or 'o' or 'l' or 'I' or '|';

    private static char ToDigitIfConfused(char c) => c switch
    {
        'O' or 'o' => '0',
        'l' or 'I' or '|' => '1',
        _ => c
    };

    private static bool IsHexDigit(char c) =>
        char.IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    private static bool IsOuterLeadingPunct(char c) =>
        c is '(' or '[' or '{' or '"' or '\'' or '“' or '‘';

    private static bool IsOuterTrailingPunct(char c) =>
        c is ')' or ']' or '}' or '"' or '\'' or '”' or '’' or ',' or '.' or ';' or ':' or '!' or '?';
}
