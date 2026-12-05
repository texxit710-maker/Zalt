using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using Zalt.Models;

namespace Zalt.Services;

public sealed class TestRunner
{
    private static readonly HttpClient Http = CreateClient();

    private readonly ZapretService _zapret;

    public TestRunner(ZapretService zapret)
    {
        _zapret = zapret;
    }

    public sealed record Target(string Group, string Name, string Url);

    public sealed record TargetResult(string Group, string Name, bool Ok, string Detail);

    public sealed class StrategyResult
    {
        public required Strategy Strategy { get; init; }
        public bool Started { get; init; }
        public string? Error { get; init; }
        public List<TargetResult> Targets { get; init; } = new();

        public int DiscordOk => Targets.Count(t => t.Group == "Discord" && t.Ok);
        public int DiscordTotal => Targets.Count(t => t.Group == "Discord");
        public int YouTubeOk => Targets.Count(t => t.Group == "YouTube" && t.Ok);
        public int YouTubeTotal => Targets.Count(t => t.Group == "YouTube");
        public int GoogleOk => Targets.Count(t => t.Group == "Google" && t.Ok);
        public int GoogleTotal => Targets.Count(t => t.Group == "Google");
        public int CloudflareOk => Targets.Count(t => t.Group == "Cloudflare" && t.Ok);
        public int CloudflareTotal => Targets.Count(t => t.Group == "Cloudflare");

        public int Score => Started
            ? DiscordOk * 1000 + YouTubeOk * 100 + GoogleOk * 10 + CloudflareOk
            : -1;

        public bool IsPerfect => Started && DiscordTotal > 0 && DiscordOk == DiscordTotal;

        public string DiscordText => $"{DiscordOk}/{DiscordTotal}";
        public string YouTubeText => $"{YouTubeOk}/{YouTubeTotal}";
        public string GoogleText => $"{GoogleOk}/{GoogleTotal}";
        public string CloudflareText => $"{CloudflareOk}/{CloudflareTotal}";
    }

    public static IReadOnlyList<Target> LoadTargets(string? zapretDir)
    {
        var targets = new List<Target>();

        if (zapretDir is not null)
        {
            var file = Path.Combine(zapretDir, "utils", "targets.txt");
            if (File.Exists(file))
            {
                foreach (var line in File.ReadAllLines(file))
                {
                    var m = Regex.Match(line, "^\\s*(\\w+)\\s*=\\s*\"(.+)\"\\s*$");
                    if (!m.Success) continue;

                    var name = m.Groups[1].Value;
                    var value = m.Groups[2].Value;
                    if (value.StartsWith("PING:", StringComparison.OrdinalIgnoreCase)) continue;

                    targets.Add(new Target(GroupOf(name), name, value));
                }
            }
        }

        if (targets.Count == 0)
        {
            targets.AddRange(new[]
            {
                new Target("Discord", "DiscordMain", "https://discord.com"),
                new Target("Discord", "DiscordGateway", "https://gateway.discord.gg"),
                new Target("Discord", "DiscordCDN", "https://cdn.discordapp.com"),
                new Target("Discord", "DiscordUpdates", "https://updates.discord.com"),
                new Target("YouTube", "YouTubeWeb", "https://www.youtube.com"),
                new Target("YouTube", "YouTubeShort", "https://youtu.be"),
                new Target("YouTube", "YouTubeImage", "https://i.ytimg.com"),
                new Target("YouTube", "YouTubeVideoRedirect", "https://redirector.googlevideo.com"),
                new Target("Google", "GoogleMain", "https://www.google.com"),
                new Target("Google", "GoogleGstatic", "https://www.gstatic.com"),
                new Target("Cloudflare", "CloudflareWeb", "https://www.cloudflare.com"),
                new Target("Cloudflare", "CloudflareCDN", "https://cdnjs.cloudflare.com"),
            });
        }

        return targets;
    }

    private static string GroupOf(string key)
    {
        if (key.StartsWith("Discord", StringComparison.OrdinalIgnoreCase)) return "Discord";
        if (key.StartsWith("YouTube", StringComparison.OrdinalIgnoreCase)) return "YouTube";
        if (key.StartsWith("Google", StringComparison.OrdinalIgnoreCase)) return "Google";
        if (key.StartsWith("Cloudflare", StringComparison.OrdinalIgnoreCase)) return "Cloudflare";
        return "Other";
    }

    public async Task<StrategyResult> RunStrategyAsync(
        Strategy strategy,
        IReadOnlyList<Target> targets,
        CancellationToken ct)
    {
        _zapret.Stop();

        var (ok, log) = await _zapret.StartAsync(strategy.FileName, ct);
        if (!ok)
        {
            return new StrategyResult
            {
                Strategy = strategy,
                Started = false,
                Error = string.IsNullOrWhiteSpace(log) ? "winws2 РЅРµ Р·Р°РїСѓСЃС‚РёР»СЃСЏ" : Shorten(log, 300),
            };
        }

        try
        {
            await Task.Delay(600, ct);

            var checks = targets.Select(t => CheckAsync(t, ct)).ToArray();
            var results = await Task.WhenAll(checks);

            return new StrategyResult
            {
                Strategy = strategy,
                Started = true,
                Targets = results.ToList(),
            };
        }
        finally
        {
            _zapret.Stop();
        }
    }

    private static async Task<TargetResult> CheckAsync(Target target, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync(target.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            return new TargetResult(target.Group, target.Name, true, $"HTTP {(int)resp.StatusCode}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return new TargetResult(target.Group, target.Name, false, "С‚Р°Р№РјР°СѓС‚");
        }
        catch (HttpRequestException ex)
        {
            return new TargetResult(target.Group, target.Name, false, Shorten(ex.Message, 80));
        }
        catch (Exception ex)
        {
            return new TargetResult(target.Group, target.Name, false, Shorten(ex.Message, 80));
        }
    }

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = true,
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Zalt/1.0");
        return client;
    }

    private static string Shorten(string text, int max)
    {
        var flat = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return flat.Length <= max ? flat : flat[..max] + "вЂ¦";
    }
}
