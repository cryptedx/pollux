using Pollux.Core.Settings;

namespace Pollux.Core.Commands;

public enum MenuShape { None, Bar, Button }

public enum CommandCenterShape { None, Box, Icon }

/// <summary>
/// What the title bar shows of the menus and the command center for its width. The box sits in the middle, or right of the
/// menus where they reach past the middle, and shrinks; when even its smallest width does not fit next to the menu bar, the
/// menu bar collapses to the ☰ button, and after that the box becomes an icon.
/// </summary>
/// <param name="BoxLeft">Left edge of the command center's box within the title bar's content.</param>
public readonly record struct TitleBarLayout(MenuShape Menu, CommandCenterShape CommandCenter, double BoxWidth = 0, double BoxLeft = 0)
{
    public const double MenuButtonWidth = 36;
    public const double MaxBoxWidth = 360;
    public const double MinBoxWidth = 200;

    /// <summary>Space kept free between the menus and the command center's box.</summary>
    public const double Gap = 16;

    /// <param name="width">Width of the title bar's content.</param>
    /// <param name="fixedLeft">Width taken on the left before the menus (logo, version, badge).</param>
    /// <param name="menuBarWidth">Width the menu bar needs, 0 while unknown.</param>
    public static TitleBarLayout Choose(double width, double fixedLeft, double menuBarWidth, MenuBarMode mode, bool commandCenter)
    {
        MenuShape[] menus = mode switch
        {
            MenuBarMode.Visible => [MenuShape.Bar, MenuShape.Button],
            MenuBarMode.Compact => [MenuShape.Button],
            _ => [MenuShape.None],
        };

        foreach (var menu in menus)
        {
            var menuRight = fixedLeft + menu switch { MenuShape.Bar => menuBarWidth, MenuShape.Button => MenuButtonWidth, _ => 0 };
            if (!commandCenter)
            {
                if (menu != MenuShape.Bar || menuRight + Gap <= width) return new(menu, CommandCenterShape.None);
                continue;
            }

            var boxWidth = Math.Min(MaxBoxWidth, width - menuRight - Gap);
            if (boxWidth >= MinBoxWidth) return new(menu, CommandCenterShape.Box, boxWidth, Math.Max(menuRight + Gap, (width - boxWidth) / 2));
        }

        return new(menus[^1], commandCenter ? CommandCenterShape.Icon : CommandCenterShape.None);
    }
}
