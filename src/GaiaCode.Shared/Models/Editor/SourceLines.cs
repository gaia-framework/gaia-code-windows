namespace GaiaCode.Models;

/// <summary>Line starts in the TextBox's UTF-16 buffer, including the final empty line.</summary>
public static class SourceLines
{
    public static int[] Starts(string text)
    {
        List<int> result = [0];
        int cursor = 0;
        while (cursor < text.Length)
        {
            var next = text.AsSpan(cursor).IndexOfAny('\r', '\n');
            if (next < 0) break;
            cursor += next + 1;
            if (text[cursor - 1] == '\r' && cursor < text.Length && text[cursor] == '\n')
                cursor++;
            result.Add(cursor);
        }
        return [.. result];
    }
}
