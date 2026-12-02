using System.IO;
using System.Xml.Linq;

namespace MeetingTranscriber.UiProbe;

// The projects a project is built from and the newest source under them, shared by Freshness (the
// application against the window Windows started) and ProbeBuild (this tool against its own running
// copy). Public so UiProbe.Tests can reach it; there is no InternalsVisibleTo in this repository.
public static class Sources
{
    private static readonly string[] Output = ["bin", "obj"];

    // Compile inputs only, so the build a refusal asks for is a build that lifts it.
    public static readonly string[] AppFileKinds = ["*.cs", "*.xaml", "*.csproj"];

    public static readonly string[] ToolFileKinds = ["*.cs", "*.csproj"];

    // Above every project folder and still compile inputs: a package bump edits no project file.
    private static readonly string[] RootProps = ["Directory.Packages.props", "Directory.Build.props"];

    public static (string Path, DateTime Written)? NewestUnder(IReadOnlyList<string> folders, IReadOnlyList<string> kinds)
    {
        var newest = folders
            .SelectMany(folder => FilesUnder(folder, kinds))
            .Concat(RootPropsFiles(folders))
            .Select(path => (Path: path, Written: File.GetLastWriteTimeUtc(path)))
            .OrderByDescending(file => file.Written)
            .FirstOrDefault();

        return newest.Path is null ? null : newest;
    }

    // At the folder holding the solution, not the first match upwards: tests/ has its own
    // Directory.Build.props.
    private static IEnumerable<string> RootPropsFiles(IReadOnlyList<string> folders) =>
        folders.Select(Repository.RootAbove).FirstOrDefault(root => root is not null) is not { } root
            ? []
            : RootProps.Select(name => Path.Combine(root, name)).Where(File.Exists);

    // This project and everything it references, read off the project files.
    internal static IReadOnlyList<string> ProjectFolders(string projectFolder)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>(Directory.EnumerateFiles(projectFolder, "*.csproj"));

        while (pending.Count > 0)
        {
            var project = Path.GetFullPath(pending.Dequeue());
            if (!found.Add(project))
            {
                continue;
            }

            var folder = Path.GetDirectoryName(project)!;
            var references = XDocument.Load(project)
                .Descendants("ProjectReference")
                .Select(reference => reference.Attribute("Include")?.Value)
                .Where(include => !string.IsNullOrEmpty(include));

            foreach (var referenced in references)
            {
                pending.Enqueue(Path.GetFullPath(Path.Combine(folder, referenced!.Replace('\\', Path.DirectorySeparatorChar))));
            }
        }

        return found.Select(project => Path.GetDirectoryName(project)!).Distinct().ToList();
    }

    // bin and obj are skipped on the way down: this runs every MCP turn, and it keeps bin/mcp out.
    private static IEnumerable<string> FilesUnder(string folder, IReadOnlyList<string> kinds)
    {
        foreach (var kind in kinds)
        {
            foreach (var file in Directory.EnumerateFiles(folder, kind))
            {
                yield return file;
            }
        }

        foreach (var below in Directory.EnumerateDirectories(folder))
        {
            if (!Output.Contains(Path.GetFileName(below), StringComparer.OrdinalIgnoreCase))
            {
                foreach (var file in FilesUnder(below, kinds))
                {
                    yield return file;
                }
            }
        }
    }
}
