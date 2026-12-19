using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using AndysCouch.Core;
using AndysCouch.Platform;

namespace AndysCouch;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum TileKind { PinnedApp, App, Emulator, Game, Setup }

public sealed class TileVm : Observable
{
    public required TileKind Kind { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required Color Accent { get; init; }
    /// <summary>What the tile is for, to recognise it when the rows are built again.</summary>
    public string Key => $"{Kind}|{System?.Id}|{Rom?.Path ?? App?.Id}|{Title}|{Subtitle}";
    public int Row { get; set; }
    public int Col { get; set; }

    public AppEntry? App { get; init; }

    WindowTarget? _target;
    bool _targetKnown;
    /// <summary>How to recognise the app's windows. Null for games, and for apps Windows can't identify.</summary>
    public WindowTarget? Target
    {
        get
        {
            if (!_targetKnown)
            {
                _target = App is null ? null : Launcher.TargetFor(App);
                _targetKnown = true;
            }
            return _target;
        }
    }

    public PinnedApp? Pin { get; init; }
    public RomEntry? Rom { get; init; }
    public GameSystem? System { get; init; }

    public double IconSize => Kind == TileKind.PinnedApp ? 96 : 64;

    Brush? _fill;
    public Brush Fill
    {
        get { AskForPictures(); return _fill ??= DefaultFill(); }
        private set => Set(ref _fill, value);
    }

    ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set { Set(ref _icon, value); Raise(nameof(IconVisibility)); }
    }

    /// <summary>
    /// Called when the tile's pictures are first needed, because it has come on screen. There can be thousands of
    /// tiles, far too many to load every picture up front.
    /// </summary>
    public Action<TileVm>? PicturesNeeded { get; init; }
    bool _askedForPictures;

    void AskForPictures()
    {
        if (_askedForPictures || PicturesNeeded is null) return;
        _askedForPictures = true;
        PicturesNeeded(this);
    }

    /// <summary>The tile was gone from the screen before its pictures were loaded. Asks again when it's back.</summary>
    public void SkipPictures() => _askedForPictures = false;

    /// <summary>Forgets the box art, to save memory or to look for it again. It's loaded again when it's needed.</summary>
    public void ResetArt()
    {
        _askedForPictures = false;
        _art = null;
        _fill = null;
        Raise(nameof(Fill));
        Raise(nameof(CenterLabelVisibility));
    }

    ImageSource? _art;
    public ImageSource? Art
    {
        get { AskForPictures(); return _art; }
        set
        {
            Set(ref _art, value);
            if (value is not null)
            {
                var brush = new ImageBrush(value) { Stretch = Stretch.UniformToFill };
                brush.Freeze();
                Fill = brush;
            }
            Raise(nameof(CenterLabelVisibility));
        }
    }

    ImageSource? _banner;
    /// <summary>The wide tile logo a Store app ships with. When present it fills the tile instead of icon + name.</summary>
    public ImageSource? Banner
    {
        get => _banner;
        set
        {
            Set(ref _banner, value);
            Raise(nameof(BannerVisibility));
            Raise(nameof(IconVisibility));
            Raise(nameof(AppLabelVisibility));
        }
    }

    /// <summary>Uses the app's own tile colour as the background.</summary>
    public void SetFill(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        Fill = b;
    }

    bool _isFocused;
    public bool IsFocused { get => _isFocused; set => Set(ref _isFocused, value); }

    bool _isOpen;
    /// <summary>The app has a window open, so selecting the tile goes back to it.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value) return;
            Set(ref _isOpen, value);
            Raise(nameof(OpenNoteVisibility));
        }
    }

    public Visibility OpenNoteVisibility => _isOpen ? Visibility.Visible : Visibility.Collapsed;

    bool IsAppTile => Kind is TileKind.PinnedApp or TileKind.App or TileKind.Emulator;

    public Visibility BannerVisibility => _banner is not null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconVisibility => IsAppTile && _icon is not null && _banner is null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>App tiles without a banner show their name in the bottom corner.</summary>
    public Visibility AppLabelVisibility => IsAppTile && _banner is null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Games without box art (and the setup tile) show their name in the middle.</summary>
    public Visibility CenterLabelVisibility => !IsAppTile && _art is null ? Visibility.Visible : Visibility.Collapsed;

    Brush DefaultFill()
    {
        Brush b = Kind switch
        {
            TileKind.App or TileKind.Emulator => new SolidColorBrush(Color.FromRgb(0x26, 0x29, 0x32)),
            TileKind.PinnedApp => new SolidColorBrush(Accent),
            _ => new LinearGradientBrush(Accent, Darken(Accent, 0.45), 45),
        };
        b.Freeze();
        return b;
    }

    static Color Darken(Color c, double f) =>
        Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
}

public sealed class RowVm
{
    public required string Title { get; init; }
    public ObservableCollection<TileVm> Tiles { get; } = new();
}

public sealed class SettingsItem : Observable
{
    public required string Label { get; init; }
    public required Func<Task> Invoke { get; init; }

    string _value = "";
    public string Value { get => _value; set => Set(ref _value, value); }

    bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}
