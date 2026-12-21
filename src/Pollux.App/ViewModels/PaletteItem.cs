namespace Pollux.App.ViewModels;

/// <summary>A row in the command palette / Quick Search.</summary>
public sealed partial class PaletteItem(string title, string detail, string keyText, Action run)
{
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string KeyText { get; } = keyText;
    public Action Run { get; } = run;

    /// <summary>A group title in the empty command palette (menu name, "Recently used"); it cannot be selected or run.</summary>
    public bool IsHeader { get; private init; }

    public static PaletteItem Header(string title) => new(title.ToUpperInvariant(), "", "", () => { }) { IsHeader = true };

    public Microsoft.UI.Xaml.Visibility KeyVisibility => KeyText.Length > 0 ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public Microsoft.UI.Xaml.Visibility DetailVisibility => Detail.Length > 0 ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public Microsoft.UI.Xaml.Visibility HeaderVisibility => IsHeader ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public Microsoft.UI.Xaml.Visibility RowVisibility => IsHeader ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
}
