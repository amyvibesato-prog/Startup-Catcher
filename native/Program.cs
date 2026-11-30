using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace StartupCatcher;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public sealed class MainForm : Form
{
    private readonly WebView2 _webView;
    private readonly string _appDir;
    private readonly string _wwwrootDir;
    private readonly string _dataDir;
    private readonly string _backupStartupDir;

    private const int DWMWA_USE_IMMUTABLE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int WM_NCHITTEST = 0x84;
    private const int HTCAPTION = 0x2;
    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;
    private const int ResizeBorder = 6;
    private readonly string _boundsPath;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    public MainForm()
    {
        _appDir = AppContext.BaseDirectory;
        _wwwrootDir = Path.Combine(_appDir, "wwwroot");
        _dataDir = Path.Combine(_appDir, "data");
        _backupStartupDir = Path.Combine(_dataDir, "startup_backup");
        _boundsPath = Path.Combine(_dataDir, "window_bounds.json");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_backupStartupDir);

        Text = "Startup Catcher";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.None;
        Padding = new Padding(ResizeBorder);
        Width = 640;
        Height = 680;
        MinimumSize = new Size(480, 500);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(40, 46, 54);
        RestoreWindowBounds();

        ApplyWindows11GlassStyle();

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Transparent
        };
        Controls.Add(_webView);

        Resize += (_, _) =>
        {
            Padding = WindowState == FormWindowState.Maximized
                ? Padding.Empty
                : new Padding(ResizeBorder);
        };
        ResizeEnd += (_, _) => SaveWindowBounds();
        FormClosing += (_, _) => SaveWindowBounds();

        Load += async (_, _) => await InitializeWebViewAsync();
    }

    private void RestoreWindowBounds()
    {
        try
        {
            if (!File.Exists(_boundsPath)) return;
            var json = File.ReadAllText(_boundsPath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            if (root.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var w))
                Width = Math.Clamp(w, MinimumSize.Width, wa.Width);
            if (root.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var h))
                Height = Math.Clamp(h, MinimumSize.Height, wa.Height);
            if (root.TryGetProperty("maximized", out var mEl) && mEl.ValueKind == JsonValueKind.True)
            {
                WindowState = FormWindowState.Maximized;
                Padding = Padding.Empty;
            }
        }
        catch { /* ignore corrupted bounds */ }
    }

    private void SaveWindowBounds()
    {
        try
        {
            var isMax = WindowState == FormWindowState.Maximized;
            var bounds = isMax ? RestoreBounds : Bounds;
            var data = new
            {
                width = Math.Max(MinimumSize.Width, bounds.Width),
                height = Math.Max(MinimumSize.Height, bounds.Height),
                maximized = isMax
            };
            File.WriteAllText(_boundsPath, JsonSerializer.Serialize(data));
        }
        catch { /* ignore */ }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
        {
            var screenPoint = new Point(
                (short)(m.LParam.ToInt64() & 0xFFFF),
                (short)((m.LParam.ToInt64() >> 16) & 0xFFFF));
            var clientPoint = PointToClient(screenPoint);

            bool left = clientPoint.X <= ResizeBorder;
            bool right = clientPoint.X >= ClientSize.Width - ResizeBorder;
            bool top = clientPoint.Y <= ResizeBorder;
            bool bottom = clientPoint.Y >= ClientSize.Height - ResizeBorder;

            if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
            if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
            if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
            if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
            if (left) { m.Result = (IntPtr)HTLEFT; return; }
            if (right) { m.Result = (IntPtr)HTRIGHT; return; }
            if (top) { m.Result = (IntPtr)HTTOP; return; }
            if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
        }
        base.WndProc(ref m);
    }

    private void ApplyWindows11GlassStyle()
    {
        if (!IsHandleCreated) return;

        var darkMode = 1;
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMUTABLE_DARK_MODE, ref darkMode, sizeof(int));

        var cornerPref = DWMWCP_ROUND;
        DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        var margins = new MARGINS { cxLeftWidth = 1, cxRightWidth = 1, cyTopHeight = 1, cyBottomHeight = 1 };
        DwmExtendFrameIntoClientArea(Handle, ref margins);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyWindows11GlassStyle();
    }

    private async Task InitializeWebViewAsync()
    {
        var userDataFolder = Path.Combine(_dataDir, "webview2");
        Directory.CreateDirectory(userDataFolder);

        var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await _webView.EnsureCoreWebView2Async(env);

        _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;

        _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "startupcatcher.local",
            _wwwrootDir,
            CoreWebView2HostResourceAccessKind.Allow);

        _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
        _webView.Source = new Uri("https://startupcatcher.local/index.html");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var requestId = root.GetProperty("requestId").GetString() ?? "";
            var action = root.GetProperty("action").GetString() ?? "";
            var payload = root.TryGetProperty("payload", out var p) ? p.Clone() : default;

            if (action is "checkForUpdates" or "installUpdate")
            {
                _ = HandleAsyncActionAsync(requestId, action, payload);
                return;
            }

            object result = action switch
            {
                "windowMinimize" => WindowMinimize(),
                "windowMaximize" => WindowMaximize(),
                "windowClose" => WindowClose(),
                "windowDrag" => WindowDrag(),
                "setWindowOpacity" => SetWindowOpacity(payload),
                "launchApps" => LaunchApps(payload),
                "skipSession" => SkipSession(),
                "scanAutostart" => ScanAutostart(),
                "interceptEntry" => InterceptEntry(payload),
                "restoreEntry" => RestoreEntry(payload),
                "pickExe" => PickExe(),
                _ => new { ok = false, error = $"Unknown action: {action}" }
            };

            var response = JsonSerializer.Serialize(new { requestId, result });
            _webView.CoreWebView2.PostWebMessageAsJson(response);
        }
        catch (Exception ex)
        {
            try
            {
                var err = JsonSerializer.Serialize(new { error = ex.Message });
                _webView.CoreWebView2.PostWebMessageAsJson(err);
            }
            catch { /* ignore */ }
        }
    }

    private static string GetCurrentAppVersion()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.2";
    }

    private async Task HandleAsyncActionAsync(string requestId, string action, JsonElement payload)
    {
        object result;
        try
        {
            result = action switch
            {
                "checkForUpdates" => await CheckForUpdatesAsync(),
                "installUpdate" => await InstallUpdateAsync(payload),
                _ => new { ok = false, error = $"Unknown async action: {action}" }
            };
        }
        catch (Exception ex)
        {
            result = new { ok = false, error = ex.Message };
        }

        var response = JsonSerializer.Serialize(new { requestId, result });
        BeginInvoke(() =>
        {
            try
            {
                _webView.CoreWebView2?.PostWebMessageAsJson(response);
            }
            catch { /* ignore */ }
        });
    }

    private static async Task<object> CheckForUpdatesAsync()
    {
        var currentVersion = GetCurrentAppVersion();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("StartupCatcher/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        var json = await http.GetStringAsync("https://api.github.com/repos/amyvibesato-prog/Startup-Catcher/releases/latest");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
        var availableVersion = tag.TrimStart('v', 'V');
        var releaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "";

        string? downloadUrl = null;
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                    asset.TryGetProperty("browser_download_url", out var urlEl))
                {
                    downloadUrl = urlEl.GetString();
                    break;
                }
            }
        }

        var updateAvailable =
            Version.TryParse(currentVersion, out var curVer) &&
            Version.TryParse(availableVersion, out var newVer) &&
            newVer > curVer &&
            !string.IsNullOrWhiteSpace(downloadUrl);

        return new
        {
            ok = true,
            currentVersion,
            availableVersion,
            updateAvailable,
            downloadUrl,
            releaseNotes
        };
    }

    private async Task<object> InstallUpdateAsync(JsonElement payload)
    {
        var downloadUrl = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("downloadUrl", out var u)
            ? u.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return new { ok = false, error = "Не вказано посилання на оновлення." };
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "StartupCatcherUpdate");
        if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        Directory.CreateDirectory(tempRoot);

        var zipPath = Path.Combine(tempRoot, "update.zip");
        var extractDir = Path.Combine(tempRoot, "extracted");

        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("StartupCatcher/1.0");
            await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await using var stream = await http.GetStreamAsync(downloadUrl);
            await stream.CopyToAsync(fs);
        }

        ZipFile.ExtractToDirectory(zipPath, extractDir, true);

        // Find directory containing StartupCatcher.exe inside extracted archive
        var exeMatch = Directory.GetFiles(extractDir, "StartupCatcher.exe", SearchOption.AllDirectories).FirstOrDefault();
        var sourceDir = exeMatch is not null ? Path.GetDirectoryName(exeMatch)! : extractDir;
        var targetDir = _appDir.TrimEnd('\\', '/');
        var exePath = Path.Combine(targetDir, "StartupCatcher.exe");
        var pid = Environment.ProcessId;

        var cmdPath = Path.Combine(tempRoot, "apply_update.cmd");
        var script = string.Join("\r\n", new[]
        {
            "@echo off",
            "chcp 65001 >nul",
            ":waitloop",
            $"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul",
            "if not errorlevel 1 (",
            "  timeout /t 1 /nobreak >nul",
            "  goto waitloop",
            ")",
            $"robocopy \"{sourceDir}\" \"{targetDir}\" /E /XD data /NFL /NDL /NJH /NJS /NC /NS /NP >nul",
            $"start \"\" \"{exePath}\"",
            $"rmdir /s /q \"{tempRoot}\"",
            "exit"
        });
        await File.WriteAllTextAsync(cmdPath, script);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{cmdPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });

        BeginInvoke(() => Application.Exit());
        return new { ok = true };
    }

    private object WindowMinimize()
    {
        BeginInvoke(() => WindowState = FormWindowState.Minimized);
        return new { ok = true };
    }

    private object WindowMaximize()
    {
        BeginInvoke(() =>
        {
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
        });
        return new { ok = true };
    }

    private object WindowClose()
    {
        BeginInvoke(() => Application.Exit());
        return new { ok = true };
    }

    private object WindowDrag()
    {
        BeginInvoke(() =>
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        });
        return new { ok = true };
    }

    private object SetWindowOpacity(JsonElement payload)
    {
        double percent = 85;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("opacity", out var opEl))
        {
            if (opEl.ValueKind == JsonValueKind.Number && opEl.TryGetDouble(out var val))
            {
                percent = val;
            }
        }
        var clamped = Math.Clamp(percent / 100.0, 0.35, 1.0);
        BeginInvoke(() => Opacity = clamped);
        return new { ok = true, opacity = clamped };
    }

    private object LaunchApps(JsonElement payload)
    {
        var launched = new List<string>();
        var errors = new List<string>();

        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("apps", out var appsEl))
        {
            foreach (var item in appsEl.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var command = item.TryGetProperty("command", out var c) ? c.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(command))
                {
                    errors.Add($"{name}: немає команди/шляху");
                    continue;
                }

                try
                {
                    StartCommand(command);
                    launched.Add(name);
                }
                catch (Exception ex)
                {
                    errors.Add($"{name}: {ex.Message}");
                }
            }
        }

        if (launched.Count > 0 && errors.Count == 0)
        {
            _ = Task.Delay(900).ContinueWith(_ => BeginInvoke(() => Application.Exit()));
        }

        return new { launchedNames = launched, errors, skipped = false };
    }

    private static void StartCommand(string rawCommand)
    {
        var trimmed = rawCommand.Trim();
        string fileName;
        string arguments = "";

        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                fileName = trimmed[1..endQuote];
                arguments = trimmed[(endQuote + 1)..].Trim();
            }
            else
            {
                fileName = trimmed.Trim('"');
            }
        }
        else if (File.Exists(trimmed))
        {
            fileName = trimmed;
        }
        else
        {
            var exeIdx = trimmed.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                fileName = trimmed[..(exeIdx + 4)];
                arguments = trimmed[(exeIdx + 5)..].Trim();
            }
            else
            {
                fileName = trimmed;
            }
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = true
        });
    }

    private object SkipSession()
    {
        _ = Task.Delay(450).ContinueWith(_ => BeginInvoke(() => Application.Exit()));
        return new { launchedNames = Array.Empty<string>(), skipped = true };
    }

    private static bool IsSelfAutostartEntry(string name, string command)
    {
        var n = name.Trim();
        var c = command.Trim();
        return n.Contains("Startup Catcher", StringComparison.OrdinalIgnoreCase)
            || n.Contains("StartupCatcher", StringComparison.OrdinalIgnoreCase)
            || c.Contains("StartupCatcher.exe", StringComparison.OrdinalIgnoreCase)
            || c.Contains("Startup Catcher.lnk", StringComparison.OrdinalIgnoreCase);
    }

    private List<AutostartCandidate> ScanAutostart()
    {
        var activeById = new Dictionary<string, AutostartCandidate>(StringComparer.OrdinalIgnoreCase);

        using (var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
        {
            if (runKey != null)
            {
                foreach (var valueName in runKey.GetValueNames())
                {
                    var cmd = runKey.GetValue(valueName)?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(cmd)) continue;
                    if (IsSelfAutostartEntry(valueName, cmd)) continue;
                    var id = $"hkcu:{valueName}";
                    activeById[id] = new AutostartCandidate(
                        id,
                        valueName,
                        "Реєстр Run",
                        cmd,
                        false,
                        false
                    );
                }
            }
        }

        var startupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (Directory.Exists(startupFolder))
        {
            foreach (var file in Directory.GetFiles(startupFolder))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var displayName = Path.GetFileNameWithoutExtension(file);
                if (IsSelfAutostartEntry(displayName, file)) continue;
                var id = $"startup:{fileName}";
                activeById[id] = new AutostartCandidate(
                    id,
                    displayName,
                    "Startup",
                    file,
                    false,
                    false
                );
            }
        }

        var backups = LoadInterceptedBackups();
        var list = new List<AutostartCandidate>();

        foreach (var active in activeById.Values)
        {
            var reappeared = backups.ContainsKey(active.Id);
            list.Add(active with { Reappeared = reappeared });
        }

        foreach (var (id, record) in backups)
        {
            if (activeById.ContainsKey(id)) continue;
            if (id.StartsWith("startup:", StringComparison.Ordinal))
            {
                var fileName = id[8..];
                var backupPath = Path.Combine(_backupStartupDir, fileName);
                if (!File.Exists(backupPath)) continue;
                list.Add(new AutostartCandidate(
                    id,
                    record.Name,
                    "Startup",
                    backupPath,
                    true,
                    false
                ));
            }
            else
            {
                list.Add(new AutostartCandidate(
                    id,
                    record.Name,
                    string.IsNullOrWhiteSpace(record.Source) ? "Реєстр Run" : record.Source,
                    record.Command,
                    true,
                    false
                ));
            }
        }

        return list;
    }

    private object InterceptEntry(JsonElement payload)
    {
        try
        {
            var id = payload.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            if (id.StartsWith("hkcu:", StringComparison.Ordinal))
            {
                var keyName = id[5..];
                using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                var cmd = runKey?.GetValue(keyName)?.ToString();
                if (runKey != null && cmd != null)
                {
                    SaveInterceptedBackup(id, keyName, "Реєстр Run", cmd);
                    runKey.DeleteValue(keyName, false);
                    return new { ok = true, id, name = keyName, source = "Реєстр Run", command = cmd };
                }
                return new { ok = false, error = $"Запис «{keyName}» не знайдено у реєстрі Run." };
            }

            if (id.StartsWith("startup:", StringComparison.Ordinal))
            {
                var fileName = id[8..];
                var src = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), fileName);
                var dst = Path.Combine(_backupStartupDir, fileName);
                if (File.Exists(src))
                {
                    Directory.CreateDirectory(_backupStartupDir);
                    File.Move(src, dst, true);
                    var displayName = Path.GetFileNameWithoutExtension(fileName);
                    SaveInterceptedBackup(id, displayName, "Startup", dst);
                    return new { ok = true, id, name = displayName, source = "Startup", command = dst };
                }
                return new { ok = false, error = $"Файл «{fileName}» не знайдено в папці Startup." };
            }

            return new { ok = false, error = "Непідтримуваний тип запису автозапуску." };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message };
        }
    }

    private object RestoreEntry(JsonElement payload)
    {
        try
        {
            var id = payload.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            var name = payload.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
            var command = payload.TryGetProperty("command", out var cEl) ? cEl.GetString() ?? "" : "";
            var backups = LoadInterceptedBackups();

            if (id.StartsWith("hkcu:", StringComparison.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(command) && backups.TryGetValue(id, out var rec))
                {
                    command = rec.Command;
                }
                if (string.IsNullOrWhiteSpace(command))
                {
                    return new { ok = false, error = "Не знайдено збережену команду для відновлення в реєстрі." };
                }
                var keyName = id[5..];
                using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                runKey?.SetValue(keyName, command);
                RemoveInterceptedBackup(id);
                return new { ok = true };
            }

            if (id.StartsWith("startup:", StringComparison.Ordinal))
            {
                var fileName = id[8..];
                var src = Path.Combine(_backupStartupDir, fileName);
                var dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), fileName);
                if (File.Exists(src))
                {
                    File.Move(src, dst, true);
                    RemoveInterceptedBackup(id);
                    return new { ok = true };
                }
                RemoveInterceptedBackup(id);
                return new { ok = false, error = $"Резервну копію «{fileName}» не знайдено." };
            }

            return new { ok = false, name, error = "Непідтримуваний тип запису." };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message };
        }
    }

    private object PickExe()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Оберіть програму або ярлик",
            Filter = "Програми та ярлики (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|Усі файли (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            return new
            {
                ok = true,
                name = Path.GetFileNameWithoutExtension(dialog.FileName),
                command = dialog.FileName
            };
        }
        return new { ok = false };
    }

    private Dictionary<string, InterceptedBackupRecord> LoadInterceptedBackups()
    {
        var backupFile = Path.Combine(_dataDir, "intercepted_backup.json");
        var result = new Dictionary<string, InterceptedBackupRecord>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(backupFile)) return result;

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, InterceptedBackupRecord>>(File.ReadAllText(backupFile));
            if (parsed != null)
            {
                foreach (var (k, v) in parsed)
                {
                    result[k] = v;
                }
            }
        }
        catch { /* ignore corrupted backup */ }

        return result;
    }

    private void SaveInterceptedBackup(string id, string name, string source, string command)
    {
        var backupFile = Path.Combine(_dataDir, "intercepted_backup.json");
        var dict = LoadInterceptedBackups();
        dict[id] = new InterceptedBackupRecord(name, source, command, DateTimeOffset.Now);
        File.WriteAllText(backupFile, JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void RemoveInterceptedBackup(string id)
    {
        var backupFile = Path.Combine(_dataDir, "intercepted_backup.json");
        var dict = LoadInterceptedBackups();
        if (dict.Remove(id))
        {
            File.WriteAllText(backupFile, JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private sealed record InterceptedBackupRecord(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("source")] string Source,
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("interceptedAt")] DateTimeOffset InterceptedAt
    );

    private sealed record AutostartCandidate(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("source")] string Source,
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("isIntercepted")] bool IsIntercepted,
        [property: JsonPropertyName("reappeared")] bool Reappeared
    );
}
