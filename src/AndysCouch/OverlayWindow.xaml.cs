using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AndysCouch.Core;
using AndysCouch.Platform;

namespace AndysCouch;

/// <summary>
/// The hidden menu that floats over a running app or game. It never takes focus from the app.
/// Mouse movement shows it briefly; the PS / Home button, holding View + Start, or Ctrl+Alt+Home
/// open it until you pick something.
/// </summary>
public partial class OverlayWindow : Window
{
    readonly List<SettingsItem> _items = new();
    readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromSeconds(3) };
    int _selected;

    /// <summary>Hide the app (it keeps running) and show the couch.</summary>
    public event Action? BackToCouch;

    /// <summary>Close the app or game and show the couch.</summary>
    public event Action? CloseApp;

    /// <summary>True when opened from the controller or hotkey: stays until you choose something.</summary>
    public bool Sticky { get; private set; }

    public bool IsOpen => IsVisible;

    public OverlayWindow()
    {
        InitializeComponent();
        _autoHide.Tick += (_, _) =>
        {
            if (Sticky) return;
            if (IsMouseOver) { _autoHide.Stop(); _autoHide.Start(); return; }
            HideMenu();
        };
    }

    void Window_SourceInitialized(object? sender, EventArgs e) =>
        AppWindows.MakeNoActivate(new WindowInteropHelper(this).Handle);

    bool _forGame;

    /// <summary>Shows the menu for the running app. sticky = opened deliberately (controller or hotkey).</summary>
    public void ShowFor(string title, bool isGame, bool sticky)
    {
        _forGame = isGame; // the controller belongs to the game, so the menu takes keys, a remote or the mouse
        if (IsOpen)
        {
            // Already showing: a deliberate open upgrades a mouse peek to sticky.
            if (sticky && !Sticky) { Sticky = true; _autoHide.Stop(); UpdateHint(); }
            else NoteMouseActivity();
            return;
        }

        Sticky = sticky;
        TitleText.Text = title;
        _items.Clear();
        _items.Add(new SettingsItem { Label = "Back to Andy's Couch", Value = "\uE80F", Invoke = Fire(() => BackToCouch?.Invoke()) });
        _items.Add(new SettingsItem { Label = $"Close {Shorten(title)}", Value = "\uE711", Invoke = Fire(() => CloseApp?.Invoke()) });
        _items.Add(new SettingsItem { Label = isGame ? "Keep playing" : "Keep watching", Value = "\uE768", Invoke = Fire(HideMenu) });
        Items.ItemsSource = null;
        Items.ItemsSource = _items;
        Select(0);
        UpdateHint();

        var area = SystemParameters.WorkArea;
        Left = area.Left + (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = 24;

        Show();
        // Fullscreen apps can push topmost windows down; reassert it.
        Topmost = false;
        Topmost = true;

        MenuPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(-30, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        if (!Sticky) { _autoHide.Stop(); _autoHide.Start(); }
    }

    /// <summary>The mouse moved again: keep a peeking menu up a little longer.</summary>
    public void NoteMouseActivity()
    {
        if (!IsOpen || Sticky) return;
        _autoHide.Stop();
        _autoHide.Start();
    }

    public void HideMenu()
    {
        _autoHide.Stop();
        Sticky = false;
        if (IsVisible) Hide();
    }

    /// <summary>Controller input while the menu is open.</summary>
    public void HandlePad(PadAction action)
    {
        switch (action)
        {
            case PadAction.Up: Select(_selected - 1); break;
            case PadAction.Down: Select(_selected + 1); break;
            case PadAction.Select: _ = _items[_selected].Invoke(); break;
            case PadAction.Back:
            case PadAction.Menu: HideMenu(); break;
        }
    }

    void UpdateHint() =>
        HintText.Text = Sticky ? (_forGame ? "Enter  Select      Esc  Hide" : "A  Select      B  Hide") : "Click an option, or move away to hide";

    void Select(int index)
    {
        if (_items.Count == 0) return;
        _selected = Math.Clamp(index, 0, _items.Count - 1);
        for (int i = 0; i < _items.Count; i++) _items[i].IsSelected = i == _selected;
    }

    Func<Task> Fire(Action action) => () =>
    {
        HideMenu();
        action();
        return Task.CompletedTask;
    };

    static string Shorten(string title) => title.Length > 28 ? title[..27] + "…" : title;

    void Item_MouseEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SettingsItem item) Select(_items.IndexOf(item));
        NoteMouseActivity();
    }

    void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SettingsItem item) _ = item.Invoke();
    }
}
