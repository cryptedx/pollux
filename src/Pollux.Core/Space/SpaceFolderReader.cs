using System.IO.Enumeration;
using Pollux.Core.Files;

namespace Pollux.Core.Space;

/// <summary>
/// One entry of a folder as <see cref="SpaceScan"/> needs it. <see cref="FileId"/> identifies the file on its volume
/// (all hard links of a file share it); null where the reader cannot tell. <see cref="IsLink"/>: a folder that is a
/// Link (<see cref="Links.Classify(string, FileAttributes)"/>), which the scan does not enter.
/// </summary>
public readonly record struct SpaceEntry(string Name, bool IsDirectory, FileAttributes Attributes, long Length, UInt128? FileId = null, bool IsLink = false);

/// <summary>Lists one folder for <see cref="SpaceScan"/>; throws like <see cref="Directory.EnumerateFileSystemEntries(string)"/> when it cannot.</summary>
public interface ISpaceFolderReader
{
    IEnumerable<SpaceEntry> Read(string folder);
}

/// <summary>The portable reader: names, attributes and lengths, no file ids, so hard links count once per link.</summary>
public sealed class PlainSpaceFolderReader : ISpaceFolderReader
{
    public static PlainSpaceFolderReader Instance { get; } = new();

    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public IEnumerable<SpaceEntry> Read(string folder) =>
        new FileSystemEnumerable<SpaceEntry>(
            folder,
            (ref FileSystemEntry e) => new SpaceEntry(e.FileName.ToString(), e.IsDirectory, e.Attributes, e.IsDirectory ? 0 : e.Length,
                IsLink: e.IsDirectory && Links.Classify(e.ToFullPath(), e.Attributes) is not null),
            Options);
}
