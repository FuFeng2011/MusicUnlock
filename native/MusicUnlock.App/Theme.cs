using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace MusicUnlock.App;

/// <summary>Light and dark tokens, shared by every screen. The palette is checked for WCAG AA contrast.</summary>
internal static class Theme
{
    public static bool IsDark { get; private set; }
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static void ApplyInitial() => Apply(DetectDark(), null);

    public static void Refresh(Window? window = null) => Apply(DetectDark(), window);

    private static bool DetectDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static SolidColorBrush Brush(uint rgb, double opacity = 1)
    {
        byte r = (byte)(rgb >> 16), g = (byte)(rgb >> 8), b = (byte)rgb;
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Alpha(byte r, byte g, byte b, byte a)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static void Apply(bool dark, Window? window)
    {
        IsDark = dark;
        var r = Application.Current.Resources;
        if (dark)
        {
            r["WindowBackgroundBrush"] = Gradient(0x1E1E1E, 0x232A33);
            r["CardBrush"] = Brush(0x2B2B2B);
            r["CardBorderBrush"] = Alpha(255,255,255,15);
            r["TxtBrush"] = Brush(0xFFFFFF);
            r["SubBrush"] = Brush(0xC8C8C8);
            r["AccentBrush"] = Brush(0x479EF5);
            r["AccentSoftBrush"] = Alpha(71,158,245,36);
            r["BtnBrush"] = Alpha(255,255,255,15);
            r["BtnHoverBrush"] = Alpha(255,255,255,26);
            r["BtnBorderBrush"] = Alpha(255,255,255,26);
            r["DropBorderBrush"] = Alpha(255,255,255,56);
            r["RowBrush"] = Alpha(255,255,255,11);
            r["BadgeBgBrush"] = Alpha(255,255,255,20);
            r["BadgeTxtBrush"] = Brush(0xD6D6D6);
            r["OkBrush"] = Brush(0x6CCB5F);
            r["ErrBrush"] = Brush(0xFF99A4);
            r["ErrSoftBrush"] = Alpha(255,153,164,20);
            r["RingTrackBrush"] = Alpha(255,255,255,41);
            r["ScrollThumbBrush"] = Alpha(255,255,255,32);
            r["CaptionHoverBrush"] = Alpha(255,255,255,20);
            r["CaptionPressedBrush"] = Alpha(255,255,255,38);
        }
        else
        {
            r["WindowBackgroundBrush"] = Gradient(0xF3F3F3, 0xE8EEF5);
            r["CardBrush"] = Brush(0xFFFFFF);
            r["CardBorderBrush"] = Alpha(0,0,0,18);
            r["TxtBrush"] = Brush(0x1A1A1A);
            r["SubBrush"] = Brush(0x5E5E5E);
            r["AccentBrush"] = Brush(0x0F6CBD);
            r["AccentSoftBrush"] = Alpha(15,108,189,20);
            r["BtnBrush"] = Brush(0xFBFBFB);
            r["BtnHoverBrush"] = Brush(0xF0F0F0);
            r["BtnBorderBrush"] = Alpha(0,0,0,31);
            r["DropBorderBrush"] = Alpha(0,0,0,51);
            r["RowBrush"] = Alpha(0,0,0,9);
            r["BadgeBgBrush"] = Alpha(0,0,0,15);
            r["BadgeTxtBrush"] = Brush(0x3D3D3D);
            r["OkBrush"] = Brush(0x0F7B0F);
            r["ErrBrush"] = Brush(0xB10E1C);
            r["ErrSoftBrush"] = Alpha(177,14,28,15);
            r["RingTrackBrush"] = Alpha(0,0,0,31);
            r["ScrollThumbBrush"] = Alpha(0,0,0,26);
            r["CaptionHoverBrush"] = Alpha(0,0,0,16);
            r["CaptionPressedBrush"] = Alpha(0,0,0,30);
        }
        r["CaptionCloseHoverBrush"] = Brush(0xC42B1C);
        r["CaptionClosePressedBrush"] = Brush(0xA42617);
        r["ScrimBrush"] = Alpha(0,0,0,97);
        if (window is not null) TitleBar.Apply(window, dark);
    }

    private static LinearGradientBrush Gradient(uint from, uint to)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(from >> 16), (byte)(from >> 8), (byte)from), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(to >> 16), (byte)(to >> 8), (byte)to), 1));
        brush.Freeze();
        return brush;
    }
}