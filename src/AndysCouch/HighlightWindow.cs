using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using AndysCouch.Core;
using AndysCouch.Platform;

namespace AndysCouch;

/// <summary>The box around whatever the remote has selected in an app. Clicks go through it and it never takes focus.</summary>
public sealed class HighlightWindow : Window
{
    const int Space = 8;
    readonly IntPtr _handle;

    public HighlightWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Left = Top = -10000;
        Width = Height = 10;
        Content = new Border
        {
            // White on black, so it shows on any picture.
            BorderBrush = Brushes.Black, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(9),
            Child = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(8) },
        };
        _handle = new WindowInteropHelper(this).EnsureHandle();
        AppWindows.MakeNoActivate(_handle);
        AppWindows.MakeClickThrough(_handle);
    }

    public void ShowAround(ScreenRect r)
    {
        if (!IsVisible) Show();
        AppWindows.PlaceOnTop(_handle, (int)r.Left - Space, (int)r.Top - Space, (int)r.Width + 2 * Space, (int)r.Height + 2 * Space);
    }
}
