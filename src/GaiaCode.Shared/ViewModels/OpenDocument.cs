namespace GaiaCode.ViewModels;

public sealed record OpenDocument(string Path, bool Modified)
{
    public string Name => System.IO.Path.GetFileName(Path) + (Modified ? "  • Unsaved" : "");

    public string Folder => Path.Contains('/') ? Path[..Path.LastIndexOf('/')] : "Repository root";

    public static OpenDocument[] Search(IEnumerable<OpenDocument> documents, string query)
    {
        var term = query.Trim();
        return documents.Where(document => document.Path.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(document => document.Modified)
            .ThenBy(document => document.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public override string ToString() => Modified ? $"{Path}, unsaved" : Path;
}
