using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace Zalt.Services;

public static class ThemeService
{
    public sealed record AccentPreset(
        string Key, string Name, Color Accent, Color Hover, Color Soft, Color Grad1, Color Grad2);

    public sealed record BackdropPreset(
        string Key, string Name, Color Bg, Color Sidebar, Color Card, Color CardHover, Color Input, Color Line);

    public static readonly IReadOnlyList<AccentPreset> Accents = new[]
    {
        new AccentPreset("aurora", "Аврора",
            Color.FromRgb(0x6C, 0x8C, 0xFF), Color.FromRgb(0x8A, 0xA4, 0xFF), Color.FromRgb(0x3B, 0x4A, 0x8C),
            Color.FromRgb(0x7C, 0x6C, 0xFF), Color.FromRgb(0x4E, 0xC7, 0xF0)),
        new AccentPreset("emerald", "Изумруд",
            Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0x5E, 0xE0, 0xAD), Color.FromRgb(0x1F, 0x5C, 0x4A),
            Color.FromRgb(0x22, 0xD3, 0xA7), Color.FromRgb(0x7C, 0xF0, 0xC0)),
        new AccentPreset("ocean", "Океан",
            Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0x7D, 0xD3, 0xFC), Color.FromRgb(0x1E, 0x4E, 0x6B),
            Color.FromRgb(0x2E, 0xA8, 0xFF), Color.FromRgb(0x67, 0xE8, 0xF9)),
        new AccentPreset("sunset", "Закат",
            Color.FromRgb(0xFF, 0x7A, 0x59), Color.FromRgb(0xFF, 0x9A, 0x7A), Color.FromRgb(0x6B, 0x3A, 0x2E),
            Color.FromRgb(0xFF, 0x6B, 0x6B), Color.FromRgb(0xFF, 0xB8, 0x6B)),
        new AccentPreset("orchid", "Орхидея",
            Color.FromRgb(0xF4, 0x72, 0xB6), Color.FromRgb(0xF9, 0xA8, 0xD4), Color.FromRgb(0x5C, 0x2A, 0x45),
            Color.FromRgb(0xE8, 0x79, 0xF9), Color.FromRgb(0xF9, 0xA8, 0xD4)),
        new AccentPreset("gold", "Золото",
            Color.FromRgb(0xF5, 0xB9, 0x42), Color.FromRgb(0xFF, 0xD1, 0x66), Color.FromRgb(0x5A, 0x4A, 0x1E),
            Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0xFF, 0xE2, 0x9A)),
    };

    public static readonly IReadOnlyList<BackdropPreset> Backdrops = new[]
    {
        new BackdropPreset("night", "Ночь",
            Color.FromRgb(0x0B, 0x0E, 0x14), Color.FromRgb(0x0E, 0x12, 0x19), Color.FromRgb(0x14, 0x1A, 0x25),
            Color.FromRgb(0x1A, 0x22, 0x31), Color.FromRgb(0x0F, 0x14, 0x1D), Color.FromRgb(0x22, 0x2B, 0x3B)),
        new BackdropPreset("coal", "Уголь",
            Color.FromRgb(0x06, 0x07, 0x0A), Color.FromRgb(0x09, 0x0A, 0x0D), Color.FromRgb(0x10, 0x11, 0x16),
            Color.FromRgb(0x16, 0x18, 0x1E), Color.FromRgb(0x0B, 0x0C, 0x10), Color.FromRgb(0x1F, 0x21, 0x29)),
        new BackdropPreset("deep", "Глубина",
            Color.FromRgb(0x07, 0x11, 0x20), Color.FromRgb(0x0A, 0x16, 0x28), Color.FromRgb(0x0D, 0x1B, 0x2E),
            Color.FromRgb(0x12, 0x23, 0x3A), Color.FromRgb(0x08, 0x14, 0x22), Color.FromRgb(0x1B, 0x2F, 0x49)),
        new BackdropPreset("forest", "Лес",
            Color.FromRgb(0x08, 0x12, 0x0F), Color.FromRgb(0x0B, 0x17, 0x13), Color.FromRgb(0x0F, 0x1D, 0x18),
            Color.FromRgb(0x14, 0x26, 0x1F), Color.FromRgb(0x09, 0x16, 0x11), Color.FromRgb(0x1D, 0x33, 0x2B)),
        new BackdropPreset("plum", "Слива",
            Color.FromRgb(0x12, 0x0B, 0x18), Color.FromRgb(0x16, 0x0E, 0x1E), Color.FromRgb(0x1B, 0x12, 0x26),
            Color.FromRgb(0x23, 0x18, 0x32), Color.FromRgb(0x13, 0x0D, 0x1B), Color.FromRgb(0x2E, 0x21, 0x40)),
    };

    public static AccentPreset Accent(string? key) =>
        Accents.FirstOrDefault(a => a.Key == key) ?? Accents[0];

    public static BackdropPreset Backdrop(string? key) =>
        Backdrops.FirstOrDefault(b => b.Key == key) ?? Backdrops[0];

    public static void Apply(string? accentKey, string? backdropKey)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        var accent = Accent(accentKey);
        var backdrop = Backdrop(backdropKey);

        app.Resources["AccentBrush"] = new SolidColorBrush(accent.Accent);
        app.Resources["AccentHoverBrush"] = new SolidColorBrush(accent.Hover);
        app.Resources["AccentSoftBrush"] = new SolidColorBrush(accent.Soft);
        app.Resources["AccentGradient"] = new LinearGradientBrush(
            accent.Grad1, accent.Grad2, new Point(0, 0), new Point(1, 1));

        app.Resources["BgBrush"] = new SolidColorBrush(backdrop.Bg);
        app.Resources["SidebarBrush"] = new SolidColorBrush(backdrop.Sidebar);
        app.Resources["CardBrush"] = new SolidColorBrush(backdrop.Card);
        app.Resources["CardHoverBrush"] = new SolidColorBrush(backdrop.CardHover);
        app.Resources["InputBrush"] = new SolidColorBrush(backdrop.Input);
        app.Resources["LineBrush"] = new SolidColorBrush(backdrop.Line);
    }
}
