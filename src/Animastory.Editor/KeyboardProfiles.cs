using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;

namespace Animastory;

public enum KeyboardGeometry { Ansi, Iso, Jis, Abnt2 }

public static class KeyboardProfiles
{
    public const string Auto = "Auto";
    public const string Us = "US (ANSI)";

    // Positions are in the same order as the original Unity legend tables.
    private static readonly string[] Positions =
    [
        "OemTilde", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8",
        "D9", "D0", "OemMinus", "OemPlus", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P",
        "OemOpenBrackets", "OemCloseBrackets", "A", "S", "D", "F", "G", "H", "J", "K", "L", "OemSemicolon", "OemQuotes",
        "Z", "X", "C", "V", "B", "N", "M", "OemComma", "OemPeriod", "OemQuestion", "OemPipe"
    ];

    public static IReadOnlyList<string> Names { get; } =
        new[] { Auto }.Concat(KeyboardLayoutData.Labels.Keys).ToArray();

    public static KeyboardGeometry Geometry(string profile) => profile switch
    {
        "Japanese (JIS)" => KeyboardGeometry.Jis,
        "Brazilian ABNT2" => KeyboardGeometry.Abnt2,
        _ when profile.EndsWith("(ISO)", StringComparison.Ordinal) => KeyboardGeometry.Iso,
        _ => KeyboardGeometry.Ansi
    };

    public static (string Primary, string? Secondary) Legends(string profile, string position, string fallback)
    {
        var index = Array.IndexOf(Positions, position);
        if (index < 0 || !KeyboardLayoutData.Labels.TryGetValue(profile, out var labels))
            return (fallback, null);
        var secondary = labels[index];
        return (fallback, secondary.Length > 0 && secondary != fallback ? secondary : null);
    }

    public static string LogicalKey(string profile, string position)
    {
        if (position == "NumPadEnter") return "Enter";
        var (_, secondary) = Legends(profile, position, position);
        return secondary?.Length == 1 && char.IsAsciiLetterUpper(secondary[0]) ? secondary : position;
    }

    internal static string ShortcutLabel(string position)
    {
        if (position == "OemPlus") return "+";
        if (position == "OemMinus") return "−";
        var index = Array.IndexOf(Positions, position);
        return index >= 0 ? KeyboardLayoutData.Labels[Us][index] : position;
    }

    public static string Detect(string? layoutId, string culture) => layoutId?.ToUpperInvariant() switch
    {
        "0000080C" or "0001080C" or "00000813" => "Belgian AZERTY (ISO)",
        "00000416" or "00010416" => "Brazilian ABNT2",
        "00000405" => "Czech QWERTZ (ISO)",
        "00000406" => "Danish (ISO)",
        "0000040C" => "French AZERTY, Legacy (ISO)",
        "0001040C" => "French AZERTY, Standard (ISO)",
        "00000407" or "00010407" => "German QWERTZ (ISO)",
        "0000040E" => "Hungarian QWERTZ (ISO)",
        "00000410" => "Italian (ISO)",
        "00000411" => "Japanese (JIS)",
        "0000080A" => "Latin American (ISO)",
        "00000414" => "Norwegian (ISO)",
        "00000415" => "Polish Programmers (ANSI)",
        "00000816" => "Portuguese (ISO)",
        "00000419" => "Russian (ANSI)",
        "0000040A" => "Spanish (ISO)",
        "0000040B" or "0000041D" => "Swedish / Finnish (ISO)",
        "0000100C" => "Swiss French QWERTZ (ISO)",
        "00000807" => "Swiss German QWERTZ (ISO)",
        "0000041F" => "Turkish Q (ISO)",
        "00000422" or "00020422" => "Ukrainian Enhanced (ANSI)",
        "00000809" or "00000452" => "United Kingdom (ISO)",
        "00010409" => "US Dvorak (ANSI)",
        "00000409" or "00020409" => Us,
        _ => DetectCulture(culture)
    };

    private static string DetectCulture(string culture) => culture switch
    {
        "fr-BE" or "nl-BE" => "Belgian AZERTY (ISO)",
        "pt-BR" => "Brazilian ABNT2",
        "cs-CZ" => "Czech QWERTZ (ISO)",
        "da-DK" => "Danish (ISO)",
        "fr-CH" => "Swiss French QWERTZ (ISO)",
        "fr-FR" => "French AZERTY, Legacy (ISO)",
        "de-CH" => "Swiss German QWERTZ (ISO)",
        "de-DE" or "de-AT" => "German QWERTZ (ISO)",
        "hu-HU" => "Hungarian QWERTZ (ISO)",
        "it-IT" => "Italian (ISO)",
        "ja-JP" => "Japanese (JIS)",
        "es-419" or "es-MX" => "Latin American (ISO)",
        "nb-NO" or "nn-NO" => "Norwegian (ISO)",
        "pl-PL" => "Polish Programmers (ANSI)",
        "pt-PT" => "Portuguese (ISO)",
        "ru-RU" => "Russian (ANSI)",
        "es-ES" => "Spanish (ISO)",
        "sv-SE" or "fi-FI" => "Swedish / Finnish (ISO)",
        "tr-TR" => "Turkish Q (ISO)",
        "uk-UA" => "Ukrainian Enhanced (ANSI)",
        "en-GB" => "United Kingdom (ISO)",
        _ => Us
    };

    internal static (string Profile, string Name) Current()
    {
        var culture = CultureInfo.CurrentCulture;
        string? layoutId = null;
        if (OperatingSystem.IsWindows())
        {
            var identifier = (int)(GetKeyboardLayout(0) & 0xFFFF);
            try { culture = CultureInfo.GetCultureInfo(identifier); }
            catch (CultureNotFoundException) { }
            var name = new StringBuilder(9);
            if (GetKeyboardLayoutName(name))
                layoutId = name.ToString();
        }
        return (Detect(layoutId, culture.Name), culture.DisplayName);
    }

    internal static string Position(KeyEventArgs args) => args.PhysicalKey switch
    {
        >= PhysicalKey.A and <= PhysicalKey.Z => args.PhysicalKey.ToString(),
        >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => "D" + args.PhysicalKey.ToString()[^1],
        >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9 => args.PhysicalKey.ToString(),
        >= PhysicalKey.F1 and <= PhysicalKey.F24 => args.PhysicalKey.ToString(),
        PhysicalKey.Backquote => "OemTilde",
        PhysicalKey.Minus => "OemMinus",
        PhysicalKey.Equal => "OemPlus",
        PhysicalKey.BracketLeft => "OemOpenBrackets",
        PhysicalKey.BracketRight => "OemCloseBrackets",
        PhysicalKey.Backslash => "OemPipe",
        PhysicalKey.IntlBackslash => "OemBackslash",
        PhysicalKey.Semicolon => "OemSemicolon",
        PhysicalKey.Quote => "OemQuotes",
        PhysicalKey.Comma => "OemComma",
        PhysicalKey.Period => "OemPeriod",
        PhysicalKey.Slash => "OemQuestion",
        PhysicalKey.IntlRo => "IntlRo",
        PhysicalKey.IntlYen => "IntlYen",
        PhysicalKey.NumPadAdd => "Add",
        PhysicalKey.NumPadSubtract => "Subtract",
        PhysicalKey.NumPadMultiply => "Multiply",
        PhysicalKey.NumPadDivide => "Divide",
        PhysicalKey.NumPadDecimal => "Decimal",
        PhysicalKey.NumPadEnter => "NumPadEnter",
        PhysicalKey.Backspace => "Back",
        PhysicalKey.CapsLock => "Capital",
        PhysicalKey.ContextMenu => "Apps",
        PhysicalKey.ScrollLock => "Scroll",
        PhysicalKey.ArrowLeft => "Left",
        PhysicalKey.ArrowUp => "Up",
        PhysicalKey.ArrowRight => "Right",
        PhysicalKey.ArrowDown => "Down",
        PhysicalKey.Enter or PhysicalKey.Escape or PhysicalKey.Tab or PhysicalKey.Space or
        PhysicalKey.Delete or PhysicalKey.End or PhysicalKey.Home or PhysicalKey.Insert or
        PhysicalKey.PageDown or PhysicalKey.PageUp or PhysicalKey.NumLock or
        PhysicalKey.Pause or PhysicalKey.PrintScreen => args.PhysicalKey.ToString(),
        PhysicalKey.Convert => "ImeConvert",
        PhysicalKey.NonConvert => "ImeNonConvert",
        PhysicalKey.KanaMode => "KanaMode",
        _ => args.Key.ToString()
    };

    [DllImport("user32.dll")]
    private static extern nint GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll", EntryPoint = "GetKeyboardLayoutNameW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardLayoutName(StringBuilder name);
}
