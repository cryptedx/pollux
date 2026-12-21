using Pollux.Core.Files;

namespace Pollux.Core.ShellNew;

/// <summary>Naming and creating the file of a <see cref="ShellNewEntry"/>.</summary>
public static class ShellNewCreator
{
    /// <summary>"New Name.ext" (the name alone when it starts with New or Neu), then "New Name (2).ext", ... until <paramref name="exists"/> (a name in the folder) is false.</summary>
    public static string UniqueName(ShellNewEntry entry, Func<string, bool> exists)
    {
        var display = Sanitize(entry.DisplayName);
        // Registered item names are often already "new" names ("Neues Office Open XML-Dokument"), like Explorer uses them.
        var stem = display.StartsWith("New", StringComparison.OrdinalIgnoreCase) || display.StartsWith("Neu", StringComparison.OrdinalIgnoreCase) ? display : "New " + display;
        return KeepBoth.Numbered(stem, entry.Extension, exists);
    }

    /// <summary>Display names come from the registry: invalid file name characters and trailing dots/spaces go.</summary>
    internal static string Sanitize(string displayName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. displayName.Select(c => Array.IndexOf(invalid, c) >= 0 ? ' ' : c)]);
        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        return cleaned.Length == 0 ? "File" : cleaned;
    }

    /// <summary>
    /// Fills the new file of <paramref name="entry"/>: a copy of its template, its data, or nothing. Blocking I/O; the File
    /// Action that creates the file (FileActions.NewFileAsync) calls it off the UI thread and removes a half-written file.
    /// </summary>
    public static void Write(ShellNewEntry entry, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(stream);
        if (entry.Kind == ShellNewKind.Template)
        {
            using var template = new FileStream(entry.TemplatePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            template.CopyTo(stream);
        }
        else if (entry.Kind == ShellNewKind.Data)
        {
            stream.Write(entry.Data!);
        }
    }
}

/// <summary>Finding a ShellNew <c>FileName</c> template.</summary>
public static class ShellNewTemplates
{
    /// <summary>An absolute name as is, a relative one in the first of <paramref name="folders"/> that has it; null if none exists.</summary>
    public static string? Resolve(string fileName, IEnumerable<string> folders, Func<string, bool> fileExists)
    {
        if (Path.IsPathRooted(fileName)) return fileExists(fileName) ? fileName : null;
        foreach (var folder in folders)
        {
            if (string.IsNullOrEmpty(folder)) continue;
            var candidate = Path.Combine(folder, fileName);
            if (fileExists(candidate)) return candidate;
        }

        return null;
    }
}
