using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Pollux.Core.Files;
using Pollux.Core.Space;

namespace Pollux.App.Interop;

/// <summary>
/// Lists a folder for the Space Map with each entry's 128-bit file id, read from the folder handle in batches
/// (FILE_ID_EXTD_DIR_INFO), so hard links are recognised without opening every file. A file system without file ids
/// (FAT, some network shares) falls back to <see cref="PlainSpaceFolderReader"/>.
/// </summary>
internal sealed unsafe class FileIdFolderReader : ISpaceFolderReader
{
    public static FileIdFolderReader Instance { get; } = new();

    private const int ErrorAccessDenied = 5, ErrorNoMoreFiles = 18, ErrorInvalidFunction = 1, ErrorNotSupported = 50, ErrorInvalidParameter = 87;
    private const int BufferSize = 64 * 1024;

    // FILE_ID_EXTD_DIR_INFO: offsets of the fields read here.
    private const int NextEntryOffset = 0, EndOfFile = 40, FileAttributesOffset = 56, FileNameLength = 60, FileId = 72, FileName = 88;

    public IEnumerable<SpaceEntry> Read(string folder)
    {
        var handle = Native.CreateFileW(LongPath(folder), Native.FILE_LIST_DIRECTORY,
            Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE, 0, Native.OPEN_EXISTING, Native.FILE_FLAG_BACKUP_SEMANTICS, 0);
        if (handle == -1) throw Error(Marshal.GetLastPInvokeError(), folder);
        try
        {
            var entries = new List<SpaceEntry>();
            var buffer = new byte[BufferSize];
            var infoClass = Native.FileIdExtdDirectoryRestartInfo;
            while (true)
            {
                bool ok;
                fixed (byte* p = buffer) ok = Native.GetFileInformationByHandleEx(handle, infoClass, p, BufferSize);
                if (!ok)
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error == ErrorNoMoreFiles) return entries;
                    if ((error is ErrorInvalidFunction or ErrorNotSupported or ErrorInvalidParameter) && entries.Count == 0)
                        return PlainSpaceFolderReader.Instance.Read(folder);
                    throw Error(error, folder);
                }

                Parse(folder, buffer, entries);
                infoClass = Native.FileIdExtdDirectoryInfo;
            }
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }

    private static void Parse(string folder, byte[] buffer, List<SpaceEntry> entries)
    {
        var offset = 0;
        while (true)
        {
            var entry = buffer.AsSpan(offset);
            var nameBytes = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[FileNameLength..]);
            var name = new string(MemoryMarshal.Cast<byte, char>(entry.Slice(FileName, nameBytes)));
            if (name is not ("." or ".."))
            {
                var attributes = (FileAttributes)BinaryPrimitives.ReadUInt32LittleEndian(entry[FileAttributesOffset..]);
                var isDirectory = attributes.HasFlag(FileAttributes.Directory);
                var id = new UInt128(BinaryPrimitives.ReadUInt64LittleEndian(entry[(FileId + 8)..]), BinaryPrimitives.ReadUInt64LittleEndian(entry[FileId..]));
                entries.Add(new SpaceEntry(name, isDirectory, attributes,
                    isDirectory ? 0 : BinaryPrimitives.ReadInt64LittleEndian(entry[EndOfFile..]), isDirectory || id == 0 ? null : id,
                    IsLink: isDirectory && Links.Classify(Path.Combine(folder, name), attributes) is not null));
            }

            var next = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[NextEntryOffset..]);
            if (next == 0) return;
            offset += next;
        }
    }

    /// <summary><paramref name="folder"/> with the \\?\ prefix, so paths longer than MAX_PATH open too.</summary>
    private static string LongPath(string folder) =>
        folder.StartsWith(@"\\?\", StringComparison.Ordinal) ? folder
        : folder.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + folder[2..]
        : @"\\?\" + folder;

    private static Exception Error(int error, string folder) => error == ErrorAccessDenied
        ? new UnauthorizedAccessException($"{folder}: {new Win32Exception(error).Message}")
        : new IOException($"{folder}: {new Win32Exception(error).Message}");
}
