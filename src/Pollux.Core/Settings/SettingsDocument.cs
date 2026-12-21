namespace Pollux.Core.Settings;

/// <summary>
/// settings.json and the <see cref="PolluxSettings"/> read from it. Pollux never writes over a settings.json it could not
/// read: after a read error (broken JSON, or still locked after retrying) the file is left as it is, <see cref="Current"/>
/// keeps the settings last read (the defaults if there were none), <see cref="Error"/> says why, and <see cref="Update"/>
/// changes <see cref="Current"/> without writing until the file reads again. Not thread-safe: use it from one thread.
/// </summary>
public sealed class SettingsDocument
{
    private const int ReadAttempts = 3;
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(100);

    // The file's text as last read or written; null while unknown or missing.
    private string? _text;
    // Why the file could not be read; while set, nothing is written.
    private string? _readError;
    private string? _saveError;

    private SettingsDocument(string path) => Path = path;

    public string Path { get; }

    public PolluxSettings Current { get; private set; } = new();

    /// <summary>Null while the file holds <see cref="Current"/>; otherwise why it could not be read or saved, for the user.</summary>
    public string? Error => _readError ?? _saveError;

    /// <summary>Reads the file; a missing one is written with the defaults.</summary>
    public static SettingsDocument Open(string path)
    {
        var document = new SettingsDocument(path);
        if (File.Exists(path)) document.Sync();
        else document.Write();
        return document;
    }

    /// <summary>
    /// Applies <paramref name="change"/> to <see cref="Current"/> and writes the file. The file is read first, so an edit
    /// saved outside Pollux is taken over rather than undone; <paramref name="change"/> must therefore work on the
    /// settings it is given, not on a reference taken before. Returns false when nothing was written (see <see cref="Error"/>);
    /// the change then holds for this run only.
    /// </summary>
    public bool Update(Action<PolluxSettings> change)
    {
        Sync();
        change(Current);
        return _readError is null && Write();
    }

    /// <summary>Reads the file again after it changed outside Pollux. Reading what Pollux itself wrote keeps <see cref="Current"/>.</summary>
    public void Reload() => Sync();

    /// <summary>Replaces the settings with the defaults. A file that could not be read is kept as settings.json.broken first.</summary>
    public bool Reset()
    {
        if (_readError is not null && File.Exists(Path))
        {
            try
            {
                File.Copy(Path, Path + ".broken", overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _saveError = $"{FileName} could not be reset: {ex.Message}";
                return false;
            }
        }

        Current = new PolluxSettings();
        _readError = null;
        return Write();
    }

    private string FileName => System.IO.Path.GetFileName(Path);

    private void Sync()
    {
        string? text;
        try
        {
            text = Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readError = $"{FileName} could not be read, changes are not saved: {ex.Message}";
            return;
        }

        if (text == _text && _readError is null) return;

        var parsed = text is null ? new SettingsResult(new PolluxSettings(), null) : SettingsStore.Parse(text);
        if (parsed.Error is not null)
        {
            _text = text;
            _readError = $"{FileName} has an error, changes are not saved until it is fixed: {parsed.Error}";
            return;
        }

        // The same text again after a read error: what was changed meanwhile is not in conflict with the file, so it stays.
        if (text != _text)
        {
            Current = parsed.Settings;
            _saveError = null;
        }

        _text = text;
        _readError = null;
    }

    /// <summary>The file's text, null if there is none; a file locked or denied for a moment is read again.</summary>
    private string? Read()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(Path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < ReadAttempts)
            {
                Thread.Sleep(ReadRetryDelay);
            }
        }
    }

    private bool Write()
    {
        var text = SettingsStore.Serialize(Current);
        if (text == _text && _saveError is null) return true;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
            AtomicFile.WriteAllText(Path, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _saveError = $"{FileName} could not be saved: {ex.Message}";
            return false;
        }

        _text = text;
        _saveError = null;
        return true;
    }
}
