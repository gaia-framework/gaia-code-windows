using System.Text;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public static partial class DiffPresentation
{
    public static string? LineNumber(CodeDiffLine line) => line.Marker switch
    {
        "-" => line.Before ?? line.After,
        "+" or " " => line.After ?? line.Before,
        _ => null
    };

    public static int GutterDigits(IEnumerable<CodeDiffFile> files, bool split = false)
        => files.SelectMany(file => file.Lines)
            .Select(line => split
                ? Math.Max(line.Before?.Length ?? 0, line.After?.Length ?? 0)
                : LineNumber(line)?.Length ?? 0)
            .DefaultIfEmpty().Max();

    public static string FormatSnapshot(CodeReview? review)
    {
        if (string.IsNullOrWhiteSpace(review?.Diff)) return "No changes included in this snapshot.";

        var files = CodeDiff.Parse(review);
        var width = Math.Max(4, GutterDigits(files));
        var result = new StringBuilder();
        foreach (var file in files)
        {
            if (result.Length > 0) result.AppendLine();
            result.AppendLine(file.Label);
            foreach (var line in file.Lines)
            {
                var number = LineNumber(line) ?? "";
                result.Append(' ', width - number.Length).Append(number).Append(' ')
                    .Append(line.Marker.Length == 0 ? " " : line.Marker).AppendLine(line.Text);
            }
        }
        return result.ToString();
    }
}
