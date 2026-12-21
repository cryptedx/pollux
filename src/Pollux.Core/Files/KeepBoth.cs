namespace Pollux.Core.Files;

/// <summary>
/// Keep both (GLOSSARY): the name an entry takes when its own is taken, so that nothing is replaced. A file is numbered
/// before its extension ("a (2).txt"); a folder or a dot file ("v1.2", ".gitignore") numbers its whole name.
/// </summary>
public static class KeepBoth
{
    /// <summary><paramref name="name"/> itself when <paramref name="taken"/> says it is free, else the first free "stem (n).ext" from 2 on.</summary>
    public static string Name(string name, bool isDirectory, Func<string, bool> taken)
    {
        var (stem, extension) = Split(name, isDirectory);
        return Numbered(stem, extension, taken);
    }

    /// <summary>The name of a copy into the folder of its source: "stem - Copy.ext", then "stem - Copy (2).ext", and so on.</summary>
    public static string CopyName(string name, bool isDirectory, Func<string, bool> taken)
    {
        var (stem, extension) = Split(name, isDirectory);
        return Numbered(stem + " - Copy", extension, taken);
    }

    /// <summary>The first free of "stem.ext", "stem (2).ext", ...: for a name made of parts (a template's, a Clip's, "New folder").</summary>
    public static string Numbered(string stem, string extension, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var name = stem + extension;
        for (var i = 2; taken(name); i++) name = $"{stem} ({i}){extension}";
        return name;
    }

    /// <summary>What is taken in <paramref name="folder"/> on disk: a file or a folder of that name.</summary>
    public static Func<string, bool> TakenIn(string folder) =>
        name => File.Exists(Path.Combine(folder, name)) || Directory.Exists(Path.Combine(folder, name));

    private static (string Stem, string Extension) Split(string name, bool isDirectory)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        return isDirectory || stem.Length == 0 ? (name, "") : (stem, Path.GetExtension(name));
    }
}
