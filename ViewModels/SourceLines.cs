namespace GaiaCode.ViewModels;

/// <summary>Line starts in the TextBox's UTF-16 buffer, including the final empty line.</summary>
public static class SourceLines
{
    public static int[] Starts(string text)
    {
        List<int> result = [0];
        for (var cursor = 0; cursor < text.Length; cursor++)
        {
            if (text[cursor] is not ('\r' or '\n')) continue;
            if (text[cursor] == '\r' && cursor + 1 < text.Length && text[cursor + 1] == '\n')
                cursor++;
            result.Add(cursor + 1);
        }
        return [.. result];
    }
}
