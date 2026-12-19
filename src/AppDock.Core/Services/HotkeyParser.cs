namespace AppDock.Core.Services;

public readonly record struct ParsedHotkey(uint Modifiers, uint VirtualKey, string NormalizedGesture);

// Mem-parse kombinasi tombol hotkey global (contoh: "Alt+Space", "Ctrl+Shift+L") menjadi flag Win32 RegisterHotKey
public static class HotkeyParser
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    public static IReadOnlyList<string> RecommendedPresets { get; } =
    [
        "Alt+Space",
        "Ctrl+Alt+Space",
        "Ctrl+Shift+Space",
        "Alt+Q",
        "Ctrl+Alt+D",
        "Ctrl+Shift+L"
    ];

    public static bool TryParse(string? gesture, out ParsedHotkey parsed, out string error)
    {
        parsed = default;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            error = "Hotkey gesture cannot be empty.";
            return false;
        }

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            error = "Global hotkey must include at least one modifier (Ctrl, Alt, Shift, or Win) plus a key.";
            return false;
        }

        uint modifiers = 0;
        var keyToken = string.Empty;
        var normalizedParts = new List<string>();

        foreach (var raw in parts)
        {
            var token = raw.Trim();
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & ModControl) == 0)
                {
                    modifiers |= ModControl;
                    normalizedParts.Add("Ctrl");
                }
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & ModAlt) == 0)
                {
                    modifiers |= ModAlt;
                    normalizedParts.Add("Alt");
                }
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & ModShift) == 0)
                {
                    modifiers |= ModShift;
                    normalizedParts.Add("Shift");
                }
            }
            else if (token.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("Windows", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("Meta", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & ModWin) == 0)
                {
                    modifiers |= ModWin;
                    normalizedParts.Add("Win");
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(keyToken))
                {
                    error = $"Multiple main keys detected ('{keyToken}' and '{token}').";
                    return false;
                }
                keyToken = token;
            }
        }

        if (modifiers == 0)
        {
            error = "Global hotkey requires at least one modifier key (Ctrl, Alt, Shift, or Win).";
            return false;
        }

        if (!TryMapVirtualKey(keyToken, out var vk, out var normalizedKey))
        {
            error = $"Unsupported key '{keyToken}'. Use A-Z, 0-9, F1-F12, Space, Tab, or Oem3 (`).";
            return false;
        }

        normalizedParts.Add(normalizedKey);
        parsed = new ParsedHotkey(modifiers | ModNoRepeat, vk, string.Join("+", normalizedParts));
        return true;
    }

    private static bool TryMapVirtualKey(string token, out uint vk, out string normalized)
    {
        vk = 0;
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (token.Equals("Space", StringComparison.OrdinalIgnoreCase))
        {
            vk = 0x20;
            normalized = "Space";
            return true;
        }

        if (token.Equals("Tab", StringComparison.OrdinalIgnoreCase))
        {
            vk = 0x09;
            normalized = "Tab";
            return true;
        }

        if (token.Equals("`", StringComparison.Ordinal) ||
            token.Equals("Oem3", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("Backtick", StringComparison.OrdinalIgnoreCase))
        {
            vk = 0xC0;
            normalized = "Backtick";
            return true;
        }

        if (token.Length == 1)
        {
            var ch = char.ToUpperInvariant(token[0]);
            if (ch is >= 'A' and <= 'Z')
            {
                vk = ch;
                normalized = ch.ToString();
                return true;
            }

            if (ch is >= '0' and <= '9')
            {
                vk = ch;
                normalized = ch.ToString();
                return true;
            }
        }

        if (token.StartsWith("F", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(token[1..], out var fNum) &&
            fNum is >= 1 and <= 12)
        {
            vk = (uint)(0x6F + fNum);
            normalized = $"F{fNum}";
            return true;
        }

        return false;
    }
}
