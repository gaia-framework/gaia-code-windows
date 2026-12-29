using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GaiaCode.Services.WindowsDebug;

/// <summary>A user-selected unpackaged x64 build with matching portable symbols. Never evaluates MSBuild.</summary>
public sealed class WinUiBuild
{
    private WinUiBuild(string executable, string root, string digest, WinUiSource[] sources)
    {
        Executable = executable;
        Root = root;
        Digest = digest;
        Sources = Array.AsReadOnly(sources);
    }

    public string Executable { get; }
    public string Root { get; }
    public string Digest { get; }
    public IReadOnlyList<WinUiSource> Sources { get; }
    public string Name => Path.GetFileName(Executable);

    public static WinUiBuild Open(string selected)
    {
        var executable = LocalPath(selected);
        if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select an unpackaged WinUI executable.");

        var directory = new FileInfo(executable).Directory!;
        var root = ProjectRoot(directory);
        var dll = LocalPath(Path.ChangeExtension(executable, ".dll"));
        var pdb = LocalPath(Path.ChangeExtension(executable, ".pdb"));
        var config = LocalPath(Path.ChangeExtension(executable, ".runtimeconfig.json"));
        var deps = LocalPath(Path.ChangeExtension(executable, ".deps.json"));
        var xaml = LocalPath(Path.Combine(directory.FullName, "App.xbf"));

        using var hostFile = File.OpenRead(executable);
        using var host = new PEReader(hostFile);
        if (host.PEHeaders.CoffHeader.Machine != Machine.Amd64 ||
            host.PEHeaders.PEHeader?.Subsystem != Subsystem.WindowsGui)
            throw new InvalidDataException("This debugger supports x64 Windows GUI builds.");

        var sources = ReadSymbols(root, dll, pdb);
        if (sources.Length == 0)
            throw new InvalidDataException("No local C# sources matched this build. Rebuild with portable symbols.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in new[] { executable, dll, pdb, config, deps, xaml })
        {
            using var file = File.OpenRead(path);
            hash.AppendData(SHA256.HashData(file));
        }

        return new(executable, root, Convert.ToHexString(hash.GetHashAndReset()), sources);
    }

    // Hold all six approved inputs read-only through process creation or DAP configuration.
    // Approval is for a trusted local application, not a sandbox for its dependencies.
    internal IDisposable LockAndVerify()
    {
        var lease = new BuildLease();
        try
        {
            lease.Hold(Executable);
            foreach (var extension in new[] { ".dll", ".pdb", ".runtimeconfig.json", ".deps.json" })
                lease.Hold(Path.ChangeExtension(Executable, extension));

            lease.Hold(Path.Combine(Path.GetDirectoryName(Executable)!, "App.xbf"));
            if (Open(Executable).Digest != Digest)
                throw new InvalidDataException("The selected build changed. Choose the executable again.");

            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private sealed class BuildLease : IDisposable
    {
        private readonly List<FileStream> files = [];

        public void Hold(string file) => files.Add(File.OpenRead(LocalPath(file)));

        public void Dispose()
        {
            foreach (var file in files)
                file.Dispose();
        }
    }

    private static string ProjectRoot(DirectoryInfo directory)
    {
        bool configuration = false;
        for (var current = directory; current != null; current = current.Parent)
        {
            configuration |= current.Name is "Debug" or "Release";
            if (!current.Name.Equals("bin", StringComparison.OrdinalIgnoreCase))
                continue;

            var root = current.Parent?.FullName;
            if (!configuration || root == null)
                break;

            var projects = Directory.EnumerateFiles(root, "*.csproj").Take(2).ToArray();
            if (projects.Length != 1)
                break;

            var options = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1_000_000 };
            using var reader = XmlReader.Create(LocalPath(projects[0]), options);
            if (XDocument.Load(reader).Descendants().Any(e => e.Name.LocalName == "UseWinUI" &&
                string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)))
                return root;

            break;
        }

        throw new InvalidDataException("Choose a compiled executable under bin in a single WinUI project.");
    }

    private static WinUiSource[] ReadSymbols(string root, string dll, string pdb)
    {
        using var assembly = new PEReader(File.OpenRead(dll));
        using var symbols = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(pdb));
        var metadata = symbols.GetMetadataReader();
        var identity = new BlobContentId(metadata.DebugMetadataHeader!.Id);
        if (!assembly.ReadDebugDirectory().Any(entry => entry.Type == DebugDirectoryEntryType.CodeView &&
            entry.Stamp == identity.Stamp && assembly.ReadCodeViewDebugDirectoryData(entry).Guid == identity.Guid))
            throw new InvalidDataException("This PDB belongs to a different build.");

        var result = new List<WinUiSource>();
        foreach (var handle in metadata.Documents)
        {
            var item = metadata.GetDocument(handle);
            var path = metadata.GetString(item.Name);
            if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(path) ||
                !path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar)[0].ToLowerInvariant() is ".." or "bin" or "obj" or ".git")
                continue;

            if (metadata.GetGuid(item.HashAlgorithm) != WinUiSource.Sha256)
                continue;

            result.Add(new(relative, path, metadata.GetBlobBytes(item.Hash)));
        }

        return result.DistinctBy(source => source.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(source => source.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string LocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path.AsSpan(2).Contains(':') || new DriveInfo(path[..2]).DriveType != DriveType.Fixed)
            throw new InvalidDataException("Select a file on a local fixed drive.");

        string full = Path.GetFullPath(path);
        string parent = Path.GetPathRoot(full)!;
        foreach (var part in full[parent.Length..].Split(Path.DirectorySeparatorChar))
        {
            parent = Path.Combine(parent, part);
            if (File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("The local debugger does not follow linked files or directories.");
        }

        return full;
    }
}

public sealed class WinUiSource
{
    internal static readonly Guid Sha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");
    private readonly byte[] checksum;
    public string Name { get; }
    internal string Path { get; }

    internal WinUiSource(string name, string path, byte[] checksum)
    {
        Name = name;
        Path = path;
        this.checksum = checksum;
    }

    public string[] ReadLines()
    {
        var path = WinUiBuild.LocalPath(Path);
        if (new FileInfo(path).Length > 4 * 1024 * 1024)
            throw new InvalidDataException("This source file is too large to display.");

        var bytes = File.ReadAllBytes(path);
        if (!SHA256.HashData(bytes).SequenceEqual(checksum))
            throw new InvalidDataException("The file changed after compilation. Rebuild and reopen the app.");

        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
    }
}
