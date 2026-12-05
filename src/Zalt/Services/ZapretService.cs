using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Zalt.Models;

namespace Zalt.Services;

public sealed class ZapretService
{
    private readonly SettingsService _settings;

    public ZapretService(SettingsService settings)
    {
        _settings = settings;
    }

    public string ManagedDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zalt", "zapret");

    public string? Dir => _settings.Current.ZapretDir;

    public bool IsInstalled =>
        Dir is not null && File.Exists(Path.Combine(Dir, "bin", "winws2.exe"));

    /// <summary>If a portable "zapret" folder sits next to the exe, use it.</summary>
    public void UsePortableIfPresent()
    {
        if (IsInstalled) return;
        var local = Path.Combine(AppContext.BaseDirectory, "zapret");
        if (File.Exists(Path.Combine(local, "bin", "winws2.exe")))
        {
            _settings.Current.ZapretDir = local;
            _settings.Save();
        }
    }

    public IReadOnlyList<Strategy> GetStrategies()
    {
        var dir = Dir;
        if (dir is null || !System.IO.Directory.Exists(dir)) return Array.Empty<Strategy>();

        return System.IO.Directory.EnumerateFiles(dir, "general*.bat")
            .Select(f => new Strategy(Path.GetFileName(f), ParseDisplayName(Path.GetFileName(f))))
            .OrderBy(s => OrderKey(s.DisplayName), StringComparer.Ordinal)
            .ToList();
    }

    private static string ParseDisplayName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        if (name.Equals("general", StringComparison.OrdinalIgnoreCase)) return "STANDARD";
        var m = Regex.Match(name, @"\((.+)\)");
        return m.Success ? m.Groups[1].Value : name;
    }

    private static string OrderKey(string displayName) =>
        Regex.Replace(displayName.ToUpperInvariant(), @"\d+", m => m.Value.PadLeft(6, '0'));

    public bool IsRunning => GetRunningProcesses().Count > 0;

    private List<Process> GetRunningProcesses()
    {
        var dir = Dir;
        var result = new List<Process>();
        foreach (var name in new[] { "winws2", "winws" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (dir is null || (path is not null && path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)))
                    {
                        result.Add(p);
                    }
                }
                catch
                {
                    // Process vanished or access denied — ignore.
                }
            }
        }
        return result;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    private static void HideStrategyConsole(string fileName)
    {
        var title = "zapret: " + Path.GetFileNameWithoutExtension(fileName);

        for (var attempt = 0; attempt < 25; attempt++)
        {
            if (FindWindow(null, title) != IntPtr.Zero) break;
            Thread.Sleep(100);
        }

        HideAllZapretConsoles();
    }

    public void HideConsoleWindows() => HideAllZapretConsoles();

    private static void HideAllZapretConsoles()
    {
        var hidden = 0;

        EnumWindows((h, _) =>
        {
            var className = new StringBuilder(64);
            GetClassName(h, className, 64);
            if (className.ToString() != "ConsoleWindowClass") return true;

            var text = new StringBuilder(256);
            GetWindowText(h, text, 256);
            var windowTitle = text.ToString();
            if (windowTitle.StartsWith("zapret:", StringComparison.OrdinalIgnoreCase))
            {
                ShowWindow(h, 0);
                hidden++;
            }

            return true;
        }, IntPtr.Zero);

        if (hidden > 0) Log.Write($"hid {hidden} zapret console window(s)");
    }
    public async Task<(bool Ok, string Log)> StartAsync(string fileName, CancellationToken ct = default)
    {
        if (!IsInstalled || Dir is null)
            return (false, "Zapret не установлен.");

        var fullPath = Path.Combine(Dir, fileName);
        if (!File.Exists(fullPath))
            return (false, $"Файл стратегии не найден: {fileName}");

        Stop();

        var log = new StringBuilder();
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{fullPath}\"",
            WorkingDirectory = Dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["NO_UPDATE_CHECK"] = "1";

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (log) log.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (log) log.AppendLine(e.Data); };

        try
        {
            proc.Start();
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 8000)
        {
            ct.ThrowIfCancellationRequested();
            if (IsRunning)
            {
                HideStrategyConsole(fileName);
                await Task.Delay(450, ct);
                Log.Write($"started strategy {fileName}");
                return (true, Tail(log));
            }
            if (proc.HasExited) break;
            await Task.Delay(150, ct);
        }

        await Task.Delay(300, ct);
        Stop();
        Log.Write($"strategy {fileName} failed to start: {Tail(log)}");
        return (false, Tail(log));
    }

    private static string Tail(StringBuilder log)
    {
        lock (log)
        {
            var text = log.ToString().Trim();
            return text.Length <= 900 ? text : text[^900..];
        }
    }

    public void Stop()
    {
        foreach (var p in GetRunningProcesses())
        {
            try
            {
                p.Kill(entireProcessTree: true);
            }
            catch
            {
                try { p.Kill(); } catch { }
            }
        }

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 2000 && IsRunning)
        {
            Thread.Sleep(100);
        }
    }

    public sealed record ServiceInfo(bool Exists, bool Running, string? ImagePath);

    public ServiceInfo GetZapretServiceInfo()
    {
        const string serviceKey = @"SYSTEM\CurrentControlSet\Services\zapret";
        var exists = false;
        string? imagePath = null;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(serviceKey);
            if (key is not null)
            {
                exists = true;
                imagePath = key.GetValue("ImagePath") as string;
            }
        }
        catch
        {
            // Registry unavailable � treat as no service.
        }

        if (!exists) return new ServiceInfo(false, false, null);

        imagePath = ExtractExecutablePath(imagePath);

        var (_, output) = RunProcess("sc.exe", "query zapret");
        return new ServiceInfo(true, output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase), imagePath);
    }

    public async Task<(bool Ok, string Output)> RemoveZapretServiceAsync(CancellationToken ct = default)
    {
        var (_, stopOutput) = RunProcess("sc.exe", "stop zapret");
        await Task.Delay(1200, ct);
        var (_, deleteOutput) = RunProcess("sc.exe", "delete zapret");
        await Task.Delay(500, ct);

        var gone = !GetZapretServiceInfo().Exists;
        Log.Write($"zapret service removal: gone={gone}");
        return (gone, (stopOutput + Environment.NewLine + deleteOutput).Trim());
    }

    private static string? ExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var text = command.Trim();

        if (text.StartsWith("\""))
        {
            var end = text.IndexOf('"', 1);
            if (end > 1) return text[1..end];
        }

        var exeIndex = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex > 0) return text[..(exeIndex + 4)];

        var space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }
    private static (int Code, string Output) RunProcess(string fileName, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });

            if (process is null) return (-1, string.Empty);

            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(8000);
            return (process.HasExited ? process.ExitCode : -1, output.Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
    public async Task<string> DownloadLatestAsync(IProgress<double>? progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Zalt/1.0");

        var json = await http.GetStringAsync(
            "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/latest", ct);
        using var doc = JsonDocument.Parse(json);

        string? url = null;
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                url = asset.GetProperty("browser_download_url").GetString();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("В последнем релизе Flowseal не найден zip-архив.");

        var tempZip = Path.Combine(Path.GetTempPath(), $"zalt-{Guid.NewGuid():N}.zip");
        var tempDir = Path.Combine(Path.GetTempPath(), $"zalt-{Guid.NewGuid():N}");

        try
        {
            using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? -1;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(tempZip);
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    read += n;
                    if (total > 0) progress?.Report(0.85 * read / total);
                }
            }

            progress?.Report(0.9);
            ZipFile.ExtractToDirectory(tempZip, tempDir);

            var root = FindZapretRoot(tempDir)
                       ?? throw new InvalidOperationException("В архиве не найден bin\\winws2.exe.");

            Stop();

            var target = CreateInstallDir();
            try
            {
                CopyDirectory(root, target);
            }
            catch
            {
                TryDeleteDir(target);
                throw;
            }

            if (!File.Exists(Path.Combine(target, "bin", "winws2.exe")))
                throw new InvalidOperationException("Не удалось установить zapret: winws2.exe отсутствует.");

            var previous = _settings.Current.ZapretDir;
            _settings.Current.ZapretDir = target;
            _settings.Save();

            if (!string.IsNullOrWhiteSpace(previous) &&
                !string.Equals(previous, target, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (System.IO.Directory.Exists(previous)) System.IO.Directory.Delete(previous, true);
                }
                catch (Exception ex)
                {
                    // The WinDivert driver may still lock its .sys file — keep the old folder.
                    Log.Write($"old zapret folder kept: {ex.Message}");
                }
            }

            progress?.Report(1);
            Log.Write($"zapret downloaded to {target}");
            return target;
        }
        finally
        {
            TryDeleteFile(tempZip);
            TryDeleteDir(tempDir);
        }
    }

    private static string CreateInstallDir()
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zalt");
        System.IO.Directory.CreateDirectory(baseDir);

        var name = "zapret-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dir = Path.Combine(baseDir, name);
        var index = 1;
        while (System.IO.Directory.Exists(dir))
        {
            dir = Path.Combine(baseDir, name + "-" + index++);
        }

        return dir;
    }

    private static string? FindZapretRoot(string dir)
    {
        if (File.Exists(Path.Combine(dir, "bin", "winws2.exe"))) return dir;
        foreach (var sub in System.IO.Directory.GetDirectories(dir))
        {
            var found = FindZapretRoot(sub);
            if (found is not null) return found;
        }
        return null;
    }

    private static void CopyDirectory(string source, string target)
    {
        System.IO.Directory.CreateDirectory(target);
        foreach (var file in System.IO.Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var dest = Path.Combine(target, rel);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDir(string path)
    {
        try { if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); } catch { }
    }
}
