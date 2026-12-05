using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Zalt.Models;
using Zalt.Services;

namespace Zalt;

public partial class MainWindow : Window
{
    private readonly SettingsService _settings = new();
    private readonly ZapretService _zapret;
    private readonly AutoStartService _autoStart = new();
    private readonly TestRunner _runner;
    private readonly DispatcherTimer _statusTimer;
    private readonly ObservableCollection<TestRow> _testRows = new();
    private readonly bool _startHidden;
    private List<Strategy> _allStrategies = new();

    private CancellationTokenSource? _testCts;
    private Strategy? _best;
    private bool _suppressEvents;
    private bool _testRunning;
    private bool _busy;
    private bool _reallyClose;
    private bool _trayHintShown;
    private ZapretService.ServiceInfo? _serviceInfo;
    private DateTime _serviceInfoAt = DateTime.MinValue;

    private System.Windows.Forms.NotifyIcon? _tray;
    private System.Windows.Forms.ToolStripMenuItem? _trayToggle;

    public MainWindow(bool startHidden = false)
    {
        _startHidden = startHidden;
        InitializeComponent();

        _zapret = new ZapretService(_settings);
        _runner = new TestRunner(_zapret);
        _zapret.UsePortableIfPresent();

        TestResults.ItemsSource = _testRows;

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();

        ApplySettingsToUi();
        ReloadStrategies();
        ShowPage("home");
        RefreshStatus();

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitTray();

        if (!_startHidden && !_settings.Current.StartMinimized)
        {
            ShowInTaskbar = true;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        if (_startHidden || _settings.Current.StartMinimized)
        {
            HideToTray();
        }

        if (_startHidden && !string.IsNullOrEmpty(_settings.Current.SelectedStrategy))
        {
            _ = StartSelectedAsync();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
        catch
        {
            // Older Windows without DWMWA_USE_IMMERSIVE_DARK_MODE — keep default title bar.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ---------- Navigation ----------

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string tag) ShowPage(tag);
    }

    private void ShowPage(string tag)
    {
        if (HomePage is null) return;

        HomePage.Visibility = tag == "home" ? Visibility.Visible : Visibility.Collapsed;
        StrategiesPage.Visibility = tag == "strategies" ? Visibility.Visible : Visibility.Collapsed;
        TestPage.Visibility = tag == "test" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

        _suppressEvents = true;
        NavHome.IsChecked = tag == "home";
        NavStrategies.IsChecked = tag == "strategies";
        NavTest.IsChecked = tag == "test";
        NavSettings.IsChecked = tag == "settings";
        _suppressEvents = false;

        if (tag == "strategies") ReloadStrategies();
        if (tag == "home" || tag == "test") RefreshStatus();
    }

    private void ChooseStrategy_Click(object sender, RoutedEventArgs e) => ShowPage("strategies");

    private void GoTest_Click(object sender, RoutedEventArgs e) => ShowPage("test");

    // ---------- Settings / state ----------

    private void ApplySettingsToUi()
    {
        _suppressEvents = true;
        HomeAutoStartToggle.IsChecked = _settings.Current.AutoStart;
        SettingsAutoStartToggle.IsChecked = _settings.Current.AutoStart;
        CloseToTrayToggle.IsChecked = _settings.Current.CloseToTray;
        StartMinimizedToggle.IsChecked = _settings.Current.StartMinimized;
        _suppressEvents = false;

        AutoStartState.Text = _settings.Current.AutoStart ? "Включён" : "Выключен";
        SyncPathText();
    }

    private void SyncPathText()
    {
        SettingsPathText.Text = _settings.Current.ZapretDir ?? "не задана";
    }

    private void ReloadStrategies()
    {
        _allStrategies = _zapret.GetStrategies().ToList();
        ApplyStrategyFilter();
    }

    private void ApplyStrategyFilter()
    {
        var query = SearchBox.Text?.Trim() ?? "";
        var list = query.Length == 0
            ? _allStrategies
            : _allStrategies.Where(s =>
                s.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        var selectedFile = (StrategiesList.SelectedItem as Strategy)?.FileName
                           ?? _settings.Current.SelectedStrategy;

        StrategiesList.ItemsSource = list;
        StrategiesList.SelectedItem = list.FirstOrDefault(s => s.FileName == selectedFile);
        StrategyCountText.Text = $"{list.Count} из {_allStrategies.Count}";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_allStrategies.Count == 0 && _zapret.IsInstalled) ReloadStrategies();
        else ApplyStrategyFilter();
    }

    private void StrategiesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StrategiesList.SelectedItem is not Strategy s)
        {
            StrategyHint.Text = "";
            return;
        }

        StrategyHint.Text = _settings.Current.SelectedStrategy == s.FileName && _zapret.IsRunning
            ? "Эта стратегия сейчас активна"
            : "";
    }

    private string? CurrentStrategyName()
    {
        var file = _settings.Current.SelectedStrategy;
        if (string.IsNullOrEmpty(file)) return null;
        return _allStrategies.FirstOrDefault(s => s.FileName == file)?.DisplayName
               ?? Path.GetFileNameWithoutExtension(file);
    }

    private Strategy? SelectedStrategy()
    {
        if (StrategiesList.SelectedItem is Strategy fromList) return fromList;
        var file = _settings.Current.SelectedStrategy;
        return _allStrategies.FirstOrDefault(s => s.FileName == file);
    }

    private ZapretService.ServiceInfo GetServiceInfo(bool force = false)
    {
        if (force || _serviceInfo is null || DateTime.Now - _serviceInfoAt > TimeSpan.FromSeconds(5))
        {
            _serviceInfo = _zapret.GetZapretServiceInfo();
            _serviceInfoAt = DateTime.Now;
        }

        return _serviceInfo;
    }

    private void RefreshStatus()
    {
        if (_busy || _testRunning) return;

        var installed = _zapret.IsInstalled;
        var running = installed && _zapret.IsRunning;
        var current = CurrentStrategyName();

        PowerToggle.IsChecked = running;
        PowerToggle.IsEnabled = installed;
        HomeStatusText.Text = !installed
            ? "zapret не установлен"
            : running ? "Обход включён" : "Обход выключен";
        HomeStatusDot.Fill = BrushFrom(!installed ? "DangerBrush" : running ? "SuccessBrush" : "MutedBrush");
        SideStatusDot.Fill = HomeStatusDot.Fill;
        SideStatusText.Text = running ? "Обход активен" : "Обход выключен";
        HomeStrategyText.Text = running
            ? $"Стратегия: {current}"
            : current is null ? "Стратегия не выбрана" : $"Выбрана: {current}";
        HomeCurrentStrategy.Text = current ?? "—";
        InstallCard.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        ApplyStrategyBtn.IsEnabled = installed;
        StopBtn.IsEnabled = running;
        AutoStartState.Text = _settings.Current.AutoStart ? "Включён" : "Выключен";

        var service = GetServiceInfo();
        ServiceCard.Visibility = service.Exists ? Visibility.Visible : Visibility.Collapsed;
        if (service.Exists)
        {
            var path = service.ImagePath ?? "путь неизвестен";
            ServiceInfoText.Text = service.Running
                ? $"Служба zapret уже запущена из другой установки: {path}. Она конфликтует с Zalt — остановите и удалите её, чтобы управлять обходом из приложения."
                : $"Служба zapret установлена: {path}. Если стратегии не запускаются — удалите её.";
        }

        if (_trayToggle is not null)
            _trayToggle.Text = running ? "Выключить обход" : "Включить обход";
    }

    private Brush BrushFrom(string key) => (Brush)FindResource(key);

    private void SetBusy(bool busy)
    {
        _busy = busy;
        DownloadBtn.IsEnabled = !busy;
        ApplyStrategyBtn.IsEnabled = !busy && _zapret.IsInstalled;
        PowerToggle.IsEnabled = !busy && _zapret.IsInstalled;
        StartTestBtn.IsEnabled = !busy && !_testRunning;
    }

    // ---------- Power ----------

    private async void Power_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _testRunning) return;

        if (_zapret.IsRunning)
        {
            SetBusy(true);
            try
            {
                _zapret.Stop();
            }
            finally
            {
                SetBusy(false);
                RefreshStatus();
            }
            return;
        }

        await StartSelectedAsync();
    }

    private async Task StartSelectedAsync()
    {
        if (!_zapret.IsInstalled)
        {
            ShowError("Сначала установите zapret: на главном экране «Скачать zapret» или укажите папку.");
            ShowPage("home");
            return;
        }

        var service = GetServiceInfo(force: true);
        if (service.Running)
        {
            if (_startHidden)
            {
                Log.Write("autostart skipped: external zapret service is running");
                return;
            }

            var answer = System.Windows.MessageBox.Show(this,
                "Служба zapret уже работает (запущена из другой установки).\n\n" +
                "Пока она работает, Zalt не сможет включить обход. Остановить и удалить её?\n\n" +
                "После удаления обходом будет управлять Zalt.",
                "Zalt", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                ShowPage("home");
                return;
            }

            SetBusy(true);
            var (removed, removeOutput) = await _zapret.RemoveZapretServiceAsync();
            SetBusy(false);
            _serviceInfo = null;

            if (!removed)
            {
                ShowError("Не удалось удалить службу zapret.\n\n" + removeOutput);
                RefreshStatus();
                return;
            }
        }

        var strategy = SelectedStrategy();
        if (strategy is null)
        {
            ShowPage("strategies");
            StrategyHint.Text = "Выберите стратегию из списка.";
            return;
        }

        SetBusy(true);
        HomeStatusText.Text = "Запуск…";
        SideStatusText.Text = "Запуск…";
        try
        {
            var (ok, log) = await _zapret.StartAsync(strategy.FileName);
            if (ok)
            {
                _settings.Current.SelectedStrategy = strategy.FileName;
                _settings.Save();
                StrategyHint.Text = $"Запущено: {strategy.DisplayName}";
            }
            else
            {
                ShowError("Не удалось запустить стратегию.\n\n" + log);
            }
        }
        catch (Exception ex)
        {
            ShowError("Ошибка запуска: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
            ReloadStrategies();
            RefreshStatus();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_testRunning) return;
        SetBusy(true);
        try
        {
            _zapret.Stop();
        }
        finally
        {
            SetBusy(false);
            RefreshStatus();
        }
    }

    private async void ApplyStrategy_Click(object sender, RoutedEventArgs e)
    {
        if (_testRunning) return;
        if (StrategiesList.SelectedItem is not Strategy s)
        {
            StrategyHint.Text = "Сначала выберите стратегию в списке.";
            return;
        }

        _settings.Current.SelectedStrategy = s.FileName;
        _settings.Save();
        await StartSelectedAsync();
        ShowPage("home");
    }

    // ---------- Autostart ----------

    private void AutoStart_Checked(object sender, RoutedEventArgs e) => SetAutoStart(true);

    private void AutoStart_Unchecked(object sender, RoutedEventArgs e) => SetAutoStart(false);

    private void SetAutoStart(bool enabled)
    {
        if (_suppressEvents) return;

        var currentlyEnabled = _autoStart.IsEnabled();
        if (currentlyEnabled == enabled)
        {
            _settings.Current.AutoStart = enabled;
            _settings.Save();
            SyncAutoStartToggles(enabled);
            RefreshStatus();
            return;
        }

        var (ok, output) = enabled ? _autoStart.Enable() : _autoStart.Disable();
        if (!ok)
        {
            ShowError("Не удалось изменить автозапуск.\n\n" + output);
            SyncAutoStartToggles(!enabled);
            return;
        }

        _settings.Current.AutoStart = enabled;
        _settings.Save();
        SyncAutoStartToggles(enabled);
        RefreshStatus();
    }

    private void SyncAutoStartToggles(bool value)
    {
        _suppressEvents = true;
        HomeAutoStartToggle.IsChecked = value;
        SettingsAutoStartToggle.IsChecked = value;
        _suppressEvents = false;
    }

    // ---------- Behaviour toggles ----------

    private void CloseToTray_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _settings.Current.CloseToTray = true;
        _settings.Save();
    }

    private void CloseToTray_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _settings.Current.CloseToTray = false;
        _settings.Save();
    }

    private void StartMinimized_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _settings.Current.StartMinimized = true;
        _settings.Save();
    }

    private void StartMinimized_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _settings.Current.StartMinimized = false;
        _settings.Save();
    }

    // ---------- Zapret install ----------

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _testRunning) return;

        SetBusy(true);
        InstallStatus.Text = "Скачиваю zapret…";
        var progress = new Progress<double>(p => InstallStatus.Text = $"Скачиваю zapret… {p:P0}");

        try
        {
            await _zapret.DownloadLatestAsync(progress, CancellationToken.None);
            ReloadStrategies();
            SyncPathText();
            InstallStatus.Text = "Готово: zapret скачан.";
            RefreshStatus();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось скачать zapret.\n\n" + ex.Message);
            InstallStatus.Text = "Скачивание не удалось.";
        }
        finally
        {
            SetBusy(false);
            RefreshStatus();
        }
    }

    private async void RemoveService_Click(object sender, RoutedEventArgs e)
    {
        var service = GetServiceInfo(force: true);
        if (!service.Exists)
        {
            RefreshStatus();
            return;
        }

        var answer = System.Windows.MessageBox.Show(this,
            "Остановить и удалить службу zapret?\n\n" +
            "Если это ваша рабочая установка zapret, она больше не будет запускаться автоматически — её заменит Zalt.",
            "Zalt", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes) return;

        SetBusy(true);
        try
        {
            var (ok, output) = await _zapret.RemoveZapretServiceAsync();
            if (!ok) ShowError("Не удалось удалить службу zapret.\n\n" + output);
        }
        finally
        {
            SetBusy(false);
            _serviceInfo = null;
            RefreshStatus();
        }
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Выберите папку дистрибутива zapret (где есть bin\\winws2.exe)",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var path = dialog.SelectedPath;
        if (!File.Exists(Path.Combine(path, "bin", "winws2.exe")))
        {
            ShowError("В этой папке нет bin\\winws2.exe. Выберите корень распакованного дистрибутива zapret.");
            return;
        }

        _zapret.Stop();
        _settings.Current.ZapretDir = path;
        _settings.Save();
        ReloadStrategies();
        SyncPathText();
        RefreshStatus();
    }

    private void OpenZapretFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = _settings.Current.ZapretDir;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            ShowError("Папка zapret ещё не задана.");
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private void OpenAppData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Log.Dir);
        Process.Start(new ProcessStartInfo("explorer.exe", Log.Dir) { UseShellExecute = true });
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(Log.FilePath))
        {
            ShowError("Лог пока пуст.");
            return;
        }

        Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
    }

    // ---------- Tests ----------

    private async void StartTest_Click(object sender, RoutedEventArgs e) => await RunTestsAsync();

    private void CancelTest_Click(object sender, RoutedEventArgs e) => _testCts?.Cancel();

    private async Task RunTestsAsync()
    {
        if (_testRunning || _busy) return;

        if (!_zapret.IsInstalled)
        {
            ShowError("Сначала установите zapret.");
            return;
        }

        var strategies = _zapret.GetStrategies().ToList();
        if (strategies.Count == 0)
        {
            ShowError("Стратегии не найдены — проверьте папку дистрибутива zapret.");
            return;
        }

        var service = GetServiceInfo(force: true);
        if (service.Running)
        {
            var answer = System.Windows.MessageBox.Show(this,
                "Служба zapret уже работает (запущена из другой установки).\n\n" +
                "Пока она работает, автотест бессмысленен: ни одна стратегия не запустится. Остановить и удалить её?",
                "Zalt", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                ShowPage("home");
                return;
            }

            SetBusy(true);
            var (removed, removeOutput) = await _zapret.RemoveZapretServiceAsync();
            SetBusy(false);
            _serviceInfo = null;

            if (!removed)
            {
                ShowError("Не удалось удалить службу zapret.\n\n" + removeOutput);
                RefreshStatus();
                return;
            }
        }

        _testRows.Clear();
        _best = null;
        ApplyBestBtn.IsEnabled = false;
        BestText.Text = "Идёт тест…";
        TestProgress.Value = 0;
        TestPercentText.Text = "0%";

        _testCts = new CancellationTokenSource();
        var ct = _testCts.Token;
        SetTesting(true);

        var wasRunning = _zapret.IsRunning;
        var previous = _settings.Current.SelectedStrategy;
        var targets = TestRunner.LoadTargets(_zapret.Dir);

        try
        {
            for (var i = 0; i < strategies.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var strategy = strategies[i];

                TestProgressText.Text = $"Стратегия {i + 1} из {strategies.Count}: {strategy.DisplayName}";
                var result = await _runner.RunStrategyAsync(strategy, targets, ct);
                AddTestRow(result);

                var percent = (i + 1) * 100.0 / strategies.Count;
                TestProgress.Value = percent;
                TestPercentText.Text = $"{(int)percent}%";
            }

            FinishTest(strategies);
        }
        catch (OperationCanceledException)
        {
            TestProgressText.Text = "Тест отменён";
            BestText.Text = "Тест отменён.";
        }
        catch (Exception ex)
        {
            TestProgressText.Text = "Ошибка теста";
            ShowError("Ошибка во время теста.\n\n" + ex.Message);
        }
        finally
        {
            SetTesting(false);
            _testCts.Dispose();
            _testCts = null;
            _zapret.Stop();

            if (wasRunning && !string.IsNullOrEmpty(previous))
            {
                var restore = strategies.FirstOrDefault(s => s.FileName == previous);
                if (restore is not null) await _zapret.StartAsync(restore.FileName);
            }

            RefreshStatus();
        }
    }

    private void FinishTest(List<Strategy> strategies)
    {
        var bestRows = _testRows
            .Where(r => r.SortScore > 0)
            .OrderByDescending(r => r.SortScore)
            .ToList();

        if (bestRows.Count > 0)
        {
            var top = bestRows[0];
            top.IsBest = true;
            _best = strategies.First(s => s.FileName == top.FileName);
            ApplyBestBtn.IsEnabled = true;
            BestText.Text = $"Лучшая: {top.Name} · Discord {top.Discord} · YouTube {top.YouTube}";
        }
        else
        {
            BestText.Text = "Ни одна стратегия не прошла проверку. Возможно, блокировка по IP — тогда нужен VPN.";
        }

        CollectionViewSource.GetDefaultView(_testRows).Refresh();
        TestProgressText.Text = "Тест завершён";
        TestPercentText.Text = "100%";
        TestProgress.Value = 100;
    }

    private void AddTestRow(TestRunner.StrategyResult result)
    {
        var started = result.Started;
        _testRows.Add(new TestRow
        {
            FileName = result.Strategy.FileName,
            Name = result.Strategy.DisplayName,
            Sub = started ? "" : "не запустилась: " + (result.Error ?? ""),
            SubVisibility = started ? Visibility.Collapsed : Visibility.Visible,
            Discord = started ? result.DiscordText : "—",
            YouTube = started ? result.YouTubeText : "—",
            Google = started ? result.GoogleText : "—",
            Cloudflare = started ? result.CloudflareText : "—",
            DiscordBrush = started ? RateBrush(result.DiscordOk, result.DiscordTotal) : BrushFrom("DimBrush"),
            YouTubeBrush = started ? RateBrush(result.YouTubeOk, result.YouTubeTotal) : BrushFrom("DimBrush"),
            GoogleBrush = started ? RateBrush(result.GoogleOk, result.GoogleTotal) : BrushFrom("DimBrush"),
            CloudflareBrush = started ? RateBrush(result.CloudflareOk, result.CloudflareTotal) : BrushFrom("DimBrush"),
            Score = started ? result.Score.ToString() : "—",
            SortScore = result.Score,
            ScoreBrush = started ? RateBrush(result.DiscordOk, result.DiscordTotal) : BrushFrom("DangerBrush"),
        });
    }

    private Brush RateBrush(int ok, int total)
    {
        if (total == 0) return BrushFrom("DimBrush");
        if (ok == total) return BrushFrom("SuccessBrush");
        if (ok == 0) return BrushFrom("DangerBrush");
        return BrushFrom("WarningBrush");
    }

    private void SetTesting(bool running)
    {
        _testRunning = running;
        StartTestBtn.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        CancelTestBtn.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        PowerToggle.IsEnabled = !running && _zapret.IsInstalled;
        ApplyStrategyBtn.IsEnabled = !running && _zapret.IsInstalled;
        StopBtn.IsEnabled = !running && _zapret.IsRunning;
    }

    private async void ApplyBest_Click(object sender, RoutedEventArgs e)
    {
        if (_best is null) return;

        _settings.Current.SelectedStrategy = _best.FileName;
        _settings.Save();
        ReloadStrategies();
        ShowPage("home");
        await StartSelectedAsync();
    }

    // ---------- Tray ----------

    private void InitTray()
    {
        if (_tray is not null) return;

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Открыть Zalt", null, (_, _) => Dispatcher.Invoke(ShowFromTray));

        _trayToggle = new System.Windows.Forms.ToolStripMenuItem("Включить обход");
        _trayToggle.Click += (_, _) => Dispatcher.Invoke(() => _ = ToggleFromTrayAsync());
        menu.Items.Add(_trayToggle);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(ExitApp));

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = BuildTrayIcon(),
            Text = "Zalt — обход DPI",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);
    }

    private async Task ToggleFromTrayAsync()
    {
        if (_zapret.IsRunning)
        {
            _zapret.Stop();
            RefreshStatus();
        }
        else
        {
            await StartSelectedAsync();
        }
    }

    private void HideToTray()
    {
        InitTray();
        ShowInTaskbar = false;
        Hide();

        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _tray?.ShowBalloonTip(2500, "Zalt", "Обход продолжает работать. Открыть — двойной клик по иконке.", System.Windows.Forms.ToolTipIcon.Info);
        }
    }

    private void ShowFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        _reallyClose = true;
        _statusTimer.Stop();
        _zapret.Stop();
        _tray?.Dispose();
        _tray = null;
        System.Windows.Application.Current.Shutdown();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_reallyClose && _settings.Current.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _statusTimer.Stop();
        _zapret.Stop();
        _tray?.Dispose();
        _tray = null;
    }

    private static System.Drawing.Icon BuildTrayIcon()
    {
        var bitmap = new System.Drawing.Bitmap(32, 32);
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                new System.Drawing.Rectangle(0, 0, 32, 32),
                System.Drawing.Color.FromArgb(124, 108, 255),
                System.Drawing.Color.FromArgb(78, 199, 240),
                45f);
            g.FillEllipse(brush, 0, 0, 32, 32);
            using var font = new System.Drawing.Font("Segoe UI", 17, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
            using var sf = new System.Drawing.StringFormat
            {
                Alignment = System.Drawing.StringAlignment.Center,
                LineAlignment = System.Drawing.StringAlignment.Center,
            };
            g.DrawString("Z", font, System.Drawing.Brushes.White, new System.Drawing.RectangleF(0, 0, 32, 32), sf);
        }

        return System.Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    // ---------- Dialogs ----------

    private void ShowError(string text) =>
        System.Windows.MessageBox.Show(this, text, "Zalt", MessageBoxButton.OK, MessageBoxImage.Warning);
}

public sealed class TestRow
{
    public string FileName { get; init; } = "";
    public string Name { get; init; } = "";
    public string Sub { get; init; } = "";
    public Visibility SubVisibility { get; init; } = Visibility.Collapsed;
    public string Discord { get; init; } = "";
    public string YouTube { get; init; } = "";
    public string Google { get; init; } = "";
    public string Cloudflare { get; init; } = "";
    public Brush DiscordBrush { get; init; } = Brushes.Gray;
    public Brush YouTubeBrush { get; init; } = Brushes.Gray;
    public Brush GoogleBrush { get; init; } = Brushes.Gray;
    public Brush CloudflareBrush { get; init; } = Brushes.Gray;
    public string Score { get; init; } = "";
    public int SortScore { get; init; }
    public Brush ScoreBrush { get; init; } = Brushes.Gray;
    public bool IsBest { get; set; }
}
