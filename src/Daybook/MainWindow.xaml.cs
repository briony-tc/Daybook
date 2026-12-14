using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace Daybook;

public partial class MainWindow : Window
{
    // .example never resolves on a real network, so this can only ever mean our own files.
    private const string Host = "daybook.example";

    private readonly PageStore _store;
    private readonly string _cacheDir;
    private readonly string _windowFile;
    private readonly TeamsCapture _teams;
    private readonly Dictionary<string, TeamsAssignment> _pendingTeamsAssignments = [];
    private readonly Dictionary<string, TeamsCommand> _pendingTeamsCommands = [];
    private readonly DispatcherTimer _teamsTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    public MainWindow(PageStore store, string dataDir, string cacheDir)
    {
        InitializeComponent();
        _store = store;
        _cacheDir = cacheDir;
        _teams = new TeamsCapture(dataDir);
        _teamsTimer.Tick += async (_, _) => await PollTeamsAsync();
        _windowFile = Path.Combine(dataDir, "window.json");
        RestorePosition();
        Loaded += async (_, _) => await StartAsync();
    }

    public void BringToFront()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>
    /// Puts the window where an agent's change can be seen. Windows won't hand the foreground to a
    /// program you aren't typing into, so this raises the window to the top of the pile and takes
    /// focus only when it's allowed to - the point is watching the to-do write itself out, not
    /// stealing the caret from whatever you're in the middle of.
    /// </summary>
    public void Reveal()
    {
        BringToFront();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || GetForegroundWindow() == handle) return;
        Topmost = true;
        Topmost = false;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    public void ShowTasks()
    {
        BringToFront();
        if (!_store.IsClientView)
            Web.CoreWebView2?.PostWebMessageAsJson("""{"event":"tasks"}""");
    }

    /// <summary>
    /// Tells the UI to look at the page again, and who changed it: an agent's edits are written out
    /// on the page so it's obvious where they came from, quick add's aren't.
    /// </summary>
    public void PageChanged(string by = "ui") => Web.CoreWebView2?.PostWebMessageAsJson(
        by == "ui" ? """{"event":"changed"}""" : $$"""{"event":"changed","by":"{{by}}"}""");

    /// <summary>
    /// An agent's request, run on the UI thread next to the window's own commands. Daybook stays the only
    /// thing that writes your pages, so the window can simply redraw whatever the agent did.
    /// </summary>
    internal Task<object?> HandleAgent(string method, JsonElement args) => Dispatcher.InvokeAsync(() =>
    {
        var result = Handle(new Request(0, method, args));
        // The agent changed the page, not the window, so the window has to be told to look again.
        if (AgentEdits.Contains(method))
        {
            Reveal();
            PageChanged("agent");
        }
        return result;
    }).Task;

    /// <summary>The requests that change what's on show, so the window redraws after one of them.</summary>
    private static readonly HashSet<string> AgentEdits = new(StringComparer.OrdinalIgnoreCase)
    {
        "save", "postpone", "bringBack", "setRepeat", "stopRepeat", "setClientView", "teamsApply", "teamsDecision",
    };

    private async Task StartAsync()
    {
        try
        {
            Web.CreationProperties = new() { UserDataFolder = _cacheDir };
            await Web.EnsureCoreWebView2Async();
            var core = Web.CoreWebView2;

            // The UI's file names don't change between builds, so drop any cached copy.
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);

            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif
            core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "wwwroot"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, e) => e.Cancel = !IsOurs(e.Uri);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += OnMessage;
            core.Navigate($"https://{Host}/index.html");
            _teamsTimer.Start();
            _ = PollTeamsAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Daybook couldn't start.\n\n{ex.Message}", "Daybook", MessageBoxButton.OK, MessageBoxImage.Error);
            ((App)Application.Current).Quit();
        }
    }

    private static bool IsOurs(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Host == Host;

    private sealed record Request(int Id, string Method, JsonElement Args);

    private async Task PollTeamsAsync()
    {
        var before = (_teams.Account, _teams.Status);
        if (await _teams.PollAsync() is { } batch)
        {
            foreach (var item in batch.Assignments) _pendingTeamsAssignments[item.Key] = item;
            foreach (var item in batch.Commands) _pendingTeamsCommands[item.Key] = item;
            if (_pendingTeamsAssignments.Count > 0 || _pendingTeamsCommands.Count > 0)
                Web.CoreWebView2?.PostWebMessageAsJson("""{"event":"teamsReady"}""");
        }
        if (before != (_teams.Account, _teams.Status))
            Web.CoreWebView2?.PostWebMessageAsJson("""{"event":"teamsChanged"}""");
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsOurs(e.Source)) return;
        var request = JsonSerializer.Deserialize<Request>(e.WebMessageAsJson, PageStore.Json)!;
        object reply;
        try
        {
            var result = request.Method switch
            {
                "teamsConnect" => await SetTeamsConnectionAsync(Args<OnArgs>(request).On),
                "teamsSync" => await SyncTeamsAsync(),
                _ => Handle(request),
            };
            reply = new { request.Id, Result = result };
        }
        catch (Exception ex)
        {
            reply = new { request.Id, Error = ex.Message };
        }
        Web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(reply, PageStore.Json));
    }

    private object TeamsView() => new { _teams.Account, _teams.Status, Inbox = _store.OpenTeamsInbox() };

    private async Task<object> SetTeamsConnectionAsync(bool connect)
    {
        _store.OpenTeamsInbox();
        await _teams.SetConnectionAsync(connect);
        if (connect) _ = PollTeamsAsync();
        return TeamsView();
    }

    private async Task<object> SyncTeamsAsync()
    {
        _store.OpenTeamsInbox();
        await PollTeamsAsync();
        return TeamsView();
    }

    private object? Handle(Request request)
    {
        switch (request.Method)
        {
            case "teamsApply":
                var (inboxChanged, pageChanged) = _store.CaptureTeamsMessages(
                    _pendingTeamsAssignments.Values, _pendingTeamsCommands.Values);
                _pendingTeamsAssignments.Clear();
                _pendingTeamsCommands.Clear();
                if (inboxChanged) Web.CoreWebView2.PostWebMessageAsJson("""{"event":"teamsChanged"}""");
                var date = Args<OpenArgs>(request).Date;
                return pageChanged ? _store.Open(date) : null;
            case "teamsView":
                return TeamsView();
            case "pomodoroFinished":
                if (!IsActive && !_store.IsClientView)
                    ((App)Application.Current).ShowPomodoroFinished(Args<PomodoroArgs>(request).Focus);
                return null;
            case "teamsCount":
                return _store.CountPendingTeamsAssignments();
            case "teamsDecision":
                var decision = Args<TeamsDecisionArgs>(request);
                var updated = _store.DecideTeamsAssignment(decision.Key, decision.Decision);
                Web.CoreWebView2.PostWebMessageAsJson("""{"event":"teamsChanged"}""");
                return updated;
            case "teamsOpen":
                var key = Args<IdArgs>(request).Id;
                var inbox = _store.OpenTeamsInbox();
                var assignment = inbox.Pending.Concat(inbox.Muted).FirstOrDefault(item => item.Key == key)
                    ?? throw new InvalidOperationException("That assignment is no longer in the inbox.");
                Process.Start(new ProcessStartInfo(assignment.Link) { UseShellExecute = true });
                return null;
            case "open":
                return _store.Open(Args<OpenArgs>(request).Date);
            case "save":
                // The window sends the page itself. An agent sends { page, ifMatch }, so a save based on a
                // stale read is refused instead of quietly landing on top of your edit.
                if (request.Args.ValueKind is JsonValueKind.Object && request.Args.TryGetProperty("page", out _))
                {
                    var guarded = Args<GuardedSave>(request);
                    _store.Save(guarded.Page, guarded.IfMatch);
                }
                else
                {
                    _store.Save(Args<DayPage>(request));
                }
                return null;
            case "postpone":
                var p = Args<PostponeArgs>(request);
                return _store.Postpone(p.Page, p.ItemId, p.Date, p.EntryId);
            case "bringBack":
                return _store.BringBack(Args<IdArgs>(request).Id);
            case "setRepeat":
                var r = Args<RepeatArgs>(request);
                return _store.SetRepeat(r.Page, r.ItemId, r.Kind, r.Day);
            case "stopRepeat":
                return _store.StopRepeat(Args<IdArgs>(request).Id);
            case "setClientView":
                var c = Args<ClientViewArgs>(request);
                return _store.SetClientView(c.On, c.Page);
            case "search":
                return _store.Search(Args<SearchArgs>(request).Query);
            case "history":
                return _store.History(Args<HistoryArgs>(request).Month);
            case "standup":
                var text = _store.Standup();
                if (text.Length > 0) Clipboard.SetDataObject(text.Replace("\n", Environment.NewLine), copy: true);
                return text;
            case "getOpenAtStartup":
                return OpenAtStartup.IsOn;
            case "setOpenAtStartup":
                OpenAtStartup.Set(Args<OnArgs>(request).On);
                return OpenAtStartup.IsOn;
            case "hasQuickAddKey":
                return ((App)Application.Current).HasQuickAddKey;
            case "theme":
                ApplyTheme(Args<ThemeArgs>(request));
                return null;
            default:
                throw new InvalidOperationException($"Unknown request '{request.Method}'.");
        }
    }

    private static T Args<T>(Request request) => request.Args.Deserialize<T>(PageStore.Json)!;

    private sealed record OnArgs(bool On);
    private sealed record PomodoroArgs(bool Focus);
    private sealed record TeamsDecisionArgs(string Key, string Decision);
    private sealed record ClientViewArgs(bool On, DayPage? Page);
    private sealed record GuardedSave(DayPage Page, string? IfMatch);
    private sealed record HistoryArgs(DateOnly Month);
    private sealed record IdArgs(string Id);
    private sealed record SearchArgs(string Query);
    private sealed record PostponeArgs(DayPage Page, string ItemId, DateOnly Date, string EntryId);
    private sealed record RepeatArgs(DayPage Page, string ItemId, RepeatKind? Kind, DayOfWeek Day);
    private sealed record OpenArgs(DateOnly? Date);
    private sealed record ThemeArgs(string Background, bool Dark);

    /// <summary>Matches the title bar to the page behind it.</summary>
    private void ApplyTheme(ThemeArgs theme)
    {
        var colour = (Color)ColorConverter.ConvertFromString(theme.Background);
        Background = new SolidColorBrush(colour);
        Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(colour.R, colour.G, colour.B);
        var handle = new WindowInteropHelper(this).Handle;
        var dark = theme.Dark ? 1 : 0;
        var caption = colour.R | colour.G << 8 | colour.B << 16;
        DwmSetWindowAttribute(handle, 20 /* dark mode */, ref dark, sizeof(int));
        DwmSetWindowAttribute(handle, 35 /* caption colour */, ref caption, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private sealed record WindowBounds(double Left, double Top, double Width, double Height, bool Maximized, bool TrayTipShown = false);

    private bool _trayTipShown;

    private void RestorePosition()
    {
        try
        {
            if (!File.Exists(_windowFile)) return;
            var b = JsonSerializer.Deserialize<WindowBounds>(File.ReadAllText(_windowFile))!;
            _trayTipShown = b.TrayTipShown;
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            // Ignore a position on a monitor that's no longer plugged in.
            if (!screen.Contains(new Point(b.Left + b.Width / 2, b.Top + 20))) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top, Width, Height) = (b.Left, b.Top, b.Width, b.Height);
            if (b.Maximized) WindowState = WindowState.Maximized;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // Closing tucks it away by the clock, so quick add keeps working. Quit is on the tray icon.
        if (!((App)Application.Current).IsQuitting)
        {
            e.Cancel = true;
            if (!_trayTipShown) ((App)Application.Current).ShowTrayTip();
            _trayTipShown = true;
            SavePosition();
            Hide();
            return;
        }
        SavePosition();
    }

    protected override void OnClosed(EventArgs e)
    {
        _teamsTimer.Stop();
        base.OnClosed(e);
    }

    private void SavePosition()
    {
        try
        {
            var b = RestoreBounds;
            if (b.IsEmpty) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_windowFile)!);
            File.WriteAllText(_windowFile, JsonSerializer.Serialize(
                new WindowBounds(b.Left, b.Top, b.Width, b.Height, WindowState == WindowState.Maximized, _trayTipShown)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
