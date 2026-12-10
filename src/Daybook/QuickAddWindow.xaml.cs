using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Daybook;

/// <summary>The small box that Ctrl+Alt+T opens over whatever you're doing.</summary>
public partial class QuickAddWindow : Window
{
    // Highlighter colours, matching app.css.
    private static readonly Dictionary<string, (string Light, string Dark)> Markers = new()
    {
        ["aqua"] = ("#a5e4ee", "#23697a"), ["yellow"] = ("#fbe784", "#75651b"), ["pink"] = ("#fcc2dd", "#7d3c5e"),
        ["green"] = ("#c3ebaa", "#3f6a31"), ["lilac"] = ("#d8c8fa", "#574591"), ["coral"] = ("#ffc3b0", "#844632"),
    };

    private readonly PageStore _store;
    private readonly Action _added;
    private string _category = "";
    private bool _clientView;

    public QuickAddWindow(PageStore store, Action added)
    {
        InitializeComponent();
        _store = store;
        _added = added;
        // Clicking away hides it but keeps what you'd typed.
        Deactivated += (_, _) => Hide();
    }

    public void Open()
    {
        try
        {
            Prepare();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Daybook couldn't open today's page.\n\n{ex.Message}", "Daybook");
            return;
        }
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + area.Height * 0.22;
        Show();
        Activate();
        Input.Focus();
        Input.SelectAll();
    }

    private void Prepare()
    {
        var dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0;
        Resources["Paper"] = Brush(dark ? "#222c38" : "#fefefe");
        Resources["Ink"] = Brush(dark ? "#e8edf6" : "#2a3052");
        Resources["Pencil"] = Brush(dark ? "#9dabbe" : "#626a86");
        Resources["Rule"] = Brush(dark ? "#4a5a6d" : "#c3cfdd");

        // Don't show a client something half-typed before client view was turned on.
        if (_clientView != _store.IsClientView) Input.Clear();
        _clientView = _store.IsClientView;

        var categories = _store.TodaysCategories();
        if (categories.Count == 0) categories = [new RecentCategory("Misc", "aqua")];
        if (categories.All(c => c.Name != _category)) _category = categories[0].Name;

        Chips.Children.Clear();
        foreach (var category in categories)
        {
            var marker = Markers.GetValueOrDefault(category.Colour, Markers["aqua"]);
            var chip = new RadioButton
            {
                // A TextBlock, so an underscore in a name isn't taken for a shortcut key.
                Content = new TextBlock { Text = category.Name }, Tag = category.Name,
                Style = (Style)Resources["Chip"], Background = Brush(dark ? marker.Dark : marker.Light),
                IsChecked = category.Name == _category,
            };
            chip.SetResourceReference(ForegroundProperty, "Ink");
            chip.Checked += (_, _) => _category = category.Name;
            Chips.Children.Add(chip);
        }
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private void OnTextChanged(object sender, TextChangedEventArgs e) =>
        Placeholder.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Input.Clear();
                Hide();
                break;
            case Key.Enter:
                Add();
                break;
            case Key.Up or Key.Down:
                var chips = Chips.Children.OfType<RadioButton>().ToList();
                var at = chips.FindIndex(c => c.IsChecked == true);
                chips[(at + (e.Key == Key.Down ? 1 : chips.Count - 1)) % chips.Count].IsChecked = true;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Add()
    {
        if (string.IsNullOrWhiteSpace(Input.Text)) return;
        try
        {
            _store.QuickAdd(Input.Text, _category);
        }
        catch (Exception ex)
        {
            // Leave the text where it is so it can be tried again.
            Placeholder.Visibility = Visibility.Hidden;
            MessageBox.Show(this, $"That wasn't saved.\n\n{ex.Message}", "Daybook");
            return;
        }
        Input.Clear();
        Hide();
        _added();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (((App)Application.Current).IsQuitting) return;
        e.Cancel = true;
        Hide();
    }
}
