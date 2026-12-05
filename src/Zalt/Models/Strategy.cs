namespace Zalt.Models;

public sealed record Strategy(string FileName, string DisplayName)
{
    public string Initial => string.IsNullOrEmpty(DisplayName)
        ? "?"
        : DisplayName[..1].ToUpperInvariant();

    public override string ToString() => DisplayName;
}
