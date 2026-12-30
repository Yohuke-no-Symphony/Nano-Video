using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ColorEditing;

internal sealed class ColorDraft : ObservableObject
{
    private readonly Color original;
    private HsvColor hsv;
    private string red = "";
    private string green = "";
    private string blue = "";
    private string alpha = "";
    private string hex = "";
    private string error = "";

    public ColorDraft(Color initial, bool allowAlpha)
    {
        AllowAlpha = allowAlpha;
        original = allowAlpha ? initial : Color.FromRgb(initial.R, initial.G, initial.B);
        Restore();
    }

    public event Action<string>? Preview;
    public bool AllowAlpha { get; }
    public HsvColor Original => original.ToHsv();
    public double WheelShade => 1 - hsv.V;
    public string Format => AllowAlpha ? "ARGB" : "RGB";
    public string Result { get; private set; } = "";
    public string Error => error;
    public bool IsValid => error.Length == 0;
    public string Red { get => red; set => EditChannel(ref red, value); }
    public string Green { get => green; set => EditChannel(ref green, value); }
    public string Blue { get => blue; set => EditChannel(ref blue, value); }
    public string Alpha { get => alpha; set => EditChannel(ref alpha, value); }

    public string Hex
    {
        get => hex;
        set
        {
            if (!SetProperty(ref hex, value))
            {
                return;
            }
            var token = value.Trim();
            var digits = token.StartsWith('#') ? token.AsSpan(1) : token.AsSpan();
            if ((digits.Length != 6 && !(AllowAlpha && digits.Length == 8))
                || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var raw))
            {
                SetError(UiLanguage.Get(AllowAlpha ? "ColorInvalidArgb" : "ColorInvalidRgb"));
                return;
            }
            var color = Color.FromUInt32(digits.Length == 6 ? raw | 0xFF000000 : raw);
            Update(color, color.ToHsv(), writeHex: false);
        }
    }

    public HsvColor Hsv
    {
        get => hsv;
        set
        {
            var next = AllowAlpha ? value : new HsvColor(1, value.H, value.S, value.V);
            if (next != hsv)
            {
                // Retain the wheel position because gray and black RGB values lose the previous hue.
                Update(next.ToRgb(), next);
            }
        }
    }

    public void Restore() => Update(original, Original);

    public void SelectSwatch(Color color)
    {
        var chosen = Color.FromArgb(hsv.ToRgb().A, color.R, color.G, color.B);
        Update(chosen, chosen.ToHsv());
    }

    private void EditChannel(ref string field, string text, [CallerMemberName] string? property = null)
    {
        if (!SetProperty(ref field, text, property))
        {
            return;
        }
        if (!TryByte(red, out var r) || !TryByte(green, out var g) || !TryByte(blue, out var b)
            || !TryByte(alpha, out var a))
        {
            SetError(UiLanguage.Get("ColorInvalidChannel"));
            return;
        }
        var color = Color.FromArgb(AllowAlpha ? a : byte.MaxValue, r, g, b);
        var next = property == nameof(Alpha) ? new HsvColor(color.A / 255d, hsv.H, hsv.S, hsv.V) : color.ToHsv();
        Update(color, next, writeChannels: false);

        static bool TryByte(string input, out byte value) =>
            byte.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private void Update(Color color, HsvColor coordinates, bool writeChannels = true, bool writeHex = true)
    {
        Result = AllowAlpha ? $"#{color.ToUInt32():X8}" : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        if (writeChannels)
        {
            SetProperty(ref red, color.R.ToString(CultureInfo.InvariantCulture), nameof(Red));
            SetProperty(ref green, color.G.ToString(CultureInfo.InvariantCulture), nameof(Green));
            SetProperty(ref blue, color.B.ToString(CultureInfo.InvariantCulture), nameof(Blue));
            SetProperty(ref alpha, color.A.ToString(CultureInfo.InvariantCulture), nameof(Alpha));
        }
        if (writeHex)
        {
            SetProperty(ref hex, Result, nameof(Hex));
        }
        if (SetProperty(ref hsv, coordinates, nameof(Hsv)))
        {
            OnPropertyChanged(nameof(WheelShade));
        }
        SetError("");
        Preview?.Invoke(Result);
    }

    private void SetError(string message)
    {
        if (SetProperty(ref error, message, nameof(Error)))
        {
            OnPropertyChanged(nameof(IsValid));
        }
    }
}
