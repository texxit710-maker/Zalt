namespace Zalt.Models;

public sealed class AppSettings
{
    public string? ZapretDir { get; set; }
    public string? SelectedStrategy { get; set; }
    public bool AutoStart { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    public string AccentKey { get; set; } = "aurora";
    public string BackdropKey { get; set; } = "night";
}
