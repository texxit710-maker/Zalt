using System.Diagnostics;
using System.Text;

namespace Zalt.Services;

public sealed class AutoStartService
{
    private const string TaskName = "Zalt";

    public bool IsEnabled() => Run($"/Query /TN \"{TaskName}\"").Code == 0;

    public (bool Ok, string Output) Enable(string? exePath = null)
    {
        var exe = exePath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
            return (false, "РќРµ СѓРґР°Р»РѕСЃСЊ РѕРїСЂРµРґРµР»РёС‚СЊ РїСѓС‚СЊ Рє Zalt.exe");

        var result = Run($"/Create /F /SC ONLOGON /RL HIGHEST /TN \"{TaskName}\" /TR \"\\\"{exe}\\\" --autostart\"");
        return (result.Code == 0, result.Output);
    }

    public (bool Ok, string Output) Disable()
    {
        var result = Run($"/Delete /F /TN \"{TaskName}\"");
        return (result.Code == 0, result.Output);
    }

    private static (int Code, string Output) Run(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            });

            if (p is null) return (-1, "schtasks РЅРµ Р·Р°РїСѓСЃС‚РёР»СЃСЏ");

            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(8000);
            return (p.HasExited ? p.ExitCode : -1, output.Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
