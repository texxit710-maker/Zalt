namespace Zalt.Models;

public sealed record Strategy(string FileName, string DisplayName)
{
    public override string ToString() => DisplayName;
}
