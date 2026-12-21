using Pollux.Core.Files;

namespace Pollux.Core.Notes;

/// <summary>The Notes list: the Markdown files in the Notes folder and its subfolders.</summary>
public static class NoteFiles
{
    /// <summary>
    /// The full paths of the <c>*.md</c> files under <paramref name="folder"/>, recursively. Links (junctions, symbolic
    /// links) are not followed, neither into folders nor to files, so the list never reads outside the Notes folder
    /// (S-30); cloud placeholders (OneDrive) are no Links and stay listed. Empty when the folder does not exist.
    /// </summary>
    public static IEnumerable<string> Enumerate(string folder) =>
        Links.Walk(folder)
            .Where(e => !e.IsLink && !e.Entry.IsDirectory && e.Entry.Name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Entry.FullPath);
}
