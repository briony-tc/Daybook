using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Daybook;

public partial class App : Application
{
    private const int WmHotkey = 0x0312;

    private Mutex? _instance;
    private EventWaitHandle? _showSignal;
    private HwndSource? _hotkeyWindow;
    private Forms.NotifyIcon? _tray;
    private PageStore _store = null!;
    private MainWindow _window = null!;
    private QuickAddWindow? _quickAdd;
    private AgentApi? _agent;

    public bool IsQuitting { get; private set; }

    /// <summary>False if another app already uses Ctrl+Alt+T.</summary>
    public bool HasQuickAddKey { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // DAYBOOK_DATA lets you run against a scratch folder instead of your real pages.
        var custom = Environment.GetEnvironmentVariable("DAYBOOK_DATA");
        var dataDir = custom ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Daybook");
        var cacheDir = custom is not null
            ? Path.Combine(custom, "webview")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daybook", "WebView2");

        // One copy at a time, so two can't overwrite each other's edits.
        if (custom is null)
        {
            _instance = new Mutex(true, "Daybook", out var first);
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Daybook-show");
            if (!first)
            {
                _showSignal.Set();
                Shutdown();
                return;
            }
        }

        _store = new PageStore(Path.Combine(dataDir, "pages"), () => DateOnly.FromDateTime(DateTime.Now));
        _window = new MainWindow(_store, dataDir, cacheDir);
        MainWindow = _window;

        // Agents come in through here, and leave by it too: Daybook stays the one that writes, so nothing
        // can be changed behind its back. Null if no port could be had - Daybook carries on regardless.
        var feed = new ChangeFeed();
        _store.Changed += change => feed.Publish(change.What, change.Date);
        _agent = AgentApi.Start(feed, dataDir, _window.HandleAgent);
        if (_showSignal is not null)
            ThreadPool.RegisterWaitForSingleObject(_showSignal,
                (_, _) => Dispatcher.BeginInvoke(_window.BringToFront), null, Timeout.Infinite, executeOnlyOnce: false);

        RegisterQuickAddKey();
        AddTrayIcon();
        _window.Show();
    }

    public void Quit()
    {
        IsQuitting = true;
        _agent?.DisposeAsync();
        _tray?.Dispose();
        _hotkeyWindow?.Dispose();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        IsQuitting = true;
        base.OnSessionEnding(e);
    }

    public void ShowTrayTip() => _tray?.ShowBalloonTip(6000, "Daybook is still here",
        "It stays by the clock so quick add works. Right-click the icon to quit.", Forms.ToolTipIcon.None);

    public void ShowPomodoroFinished(bool focus) => _tray?.ShowBalloonTip(6000, "Daybook",
        focus ? "Focus session complete." : "Break complete.", Forms.ToolTipIcon.None);

    private void QuickAdd()
    {
        _quickAdd ??= new QuickAddWindow(_store, () => _window.PageChanged());
        _quickAdd.Open();
    }

    private void RegisterQuickAddKey()
    {
        _hotkeyWindow = new HwndSource(new HwndSourceParameters("DaybookHotkey") { ParentWindow = new IntPtr(-3) /* message-only */ });
        _hotkeyWindow.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (message == WmHotkey)
            {
                handled = true;
                QuickAdd();
            }
            return IntPtr.Zero;
        });
        const uint alt = 1, control = 2, noRepeat = 0x4000;
        HasQuickAddKey = RegisterHotKey(_hotkeyWindow.Handle, 1, alt | control | noRepeat, 'T');
    }

    private void AddTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Daybook", null, (_, _) => _window.BringToFront());
        menu.Items.Add("Open Tasks", null, (_, _) => _window.ShowTasks());
        menu.Items.Add(HasQuickAddKey ? "Quick add (Ctrl+Alt+T)" : "Quick add", null, (_, _) => QuickAdd());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var startup = new Forms.ToolStripMenuItem("Open when Windows starts") { CheckOnClick = true };
        startup.Click += (_, _) => OpenAtStartup.Set(startup.Checked);
        menu.Items.Add(startup);
        menu.Items.Add("Quit", null, (_, _) => Quit());
        menu.Opening += (_, _) => startup.Checked = OpenAtStartup.IsOn;

        using var icon = GetResourceStream(new Uri("pack://application:,,,/daybook.ico"))!.Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(icon), Text = "Daybook", ContextMenuStrip = menu, Visible = true,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) _window.BringToFront();
        };
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
}
