using Pollux.App.ViewModels;
using Pollux.Core.ShellNew;

namespace Pollux.App.Views;

/// <summary>"New from Template": files from the registered ShellNew types, created in the active pane's folder.</summary>
internal sealed partial class MainWindow
{
    private List<PaletteItem> _templateItems = [];

    private async Task ShowTemplatePaletteAsync()
    {
        var entries = await _app.Services.ShellNew.EntriesAsync();
        if (entries.Count == 0)
        {
            ShowToast("No file templates registered");
            return;
        }

        _templateItems = [.. entries.Select(e => new PaletteItem(e.DisplayName, e.Extension, "", () => NewFromTemplate(e)))];
        ShowPalette(PaletteMode.Templates);
    }

    public void NewFromTemplate(ShellNewEntry entry) => _ = NewFromTemplateAsync(entry);

    private async Task NewFromTemplateAsync(ShellNewEntry entry)
    {
        // The "New" submenu and the template palette call in directly, past Execute.
        if (!Decide("file.newFromTemplate").Runs || Active.Folder is not { } dir) return;
        var created = await Files.NewFileAsync(dir, taken => ShellNewCreator.UniqueName(entry, taken), stream => ShellNewCreator.Write(entry, stream));
        if (!Done(created)) return;
        var path = created.Paths[0];
        var name = Path.GetFileName(path);
        Active.SelectByName(name);

        var renamed = await PromptAsync("Rename", name, selectStem: true);
        if (string.IsNullOrWhiteSpace(renamed) || renamed == name) return;
        if (Done(Files.Rename(path, renamed))) Active.SelectByName(renamed);
    }
}
