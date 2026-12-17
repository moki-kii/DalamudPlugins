namespace WeiyueSearch.Core;

/// <summary>Persisted, human-editable description of the global summon chord.</summary>
public sealed class HotkeyConfig
{
    /// <summary>Windows virtual-key code (for example 0x49 for I, or 0x05 for mouse side button 1).</summary>
    public int KeyCode { get; set; } = 0x49;

    public bool Ctrl { get; set; }

    public bool Alt { get; set; } = true;

    public bool Shift { get; set; }

    public bool Win { get; set; }

    public HotkeyConfig Clone() => new()
    {
        KeyCode = this.KeyCode,
        Ctrl = this.Ctrl,
        Alt = this.Alt,
        Shift = this.Shift,
        Win = this.Win,
    };
}

/// <summary>
/// Platform-neutral hotkey parsing, capture, formatting and matching.
/// Input is a Windows virtual-key callback, so this logic stays independent of the game runtime.
/// </summary>
public static class HotkeyLogic
{
    public const int FirstKeyCode = 1;
    public const int LastKeyCode = 254;

    // General modifier aliases, reported alongside the left/right-specific keys.
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    public static HotkeyConfig Default => new();

    public static bool IsModifier(int keyCode) =>
        keyCode is VkShift or VkControl or VkMenu or
            VkLShift or VkRShift or VkLControl or VkRControl or VkLMenu or VkRMenu or VkLWin or VkRWin;

    public static bool IsAllowedTrigger(int keyCode) =>
        keyCode >= FirstKeyCode && keyCode <= LastKeyCode && !IsModifier(keyCode);

    /// <summary>
    /// Keeps a saved chord only when its trigger can actually be read in this environment.
    /// Pass the readable keys reported by Dalamud; a known general virtual key may still be untracked.
    /// </summary>
    public static HotkeyConfig Sanitize(HotkeyConfig? config, IReadOnlySet<int>? readableKeys = null)
    {
        if (config == null || !IsAllowedTrigger(config.KeyCode) ||
            (readableKeys != null && !readableKeys.Contains(config.KeyCode)))
            return Default;
        return config.Clone();
    }

    /// <summary>Matches a chord using the modifiers that are physically held at the same time.</summary>
    public static bool IsPressed(HotkeyConfig? config, Func<int, bool> isDown)
    {
        if (config == null || !IsAllowedTrigger(config.KeyCode))
            return false;

        var ctrl = isDown(VkControl) || isDown(VkLControl) || isDown(VkRControl);
        var alt = isDown(VkMenu) || isDown(VkLMenu) || isDown(VkRMenu);
        var shift = isDown(VkShift) || isDown(VkLShift) || isDown(VkRShift);
        var win = isDown(VkLWin) || isDown(VkRWin);
        return ctrl == config.Ctrl && alt == config.Alt && shift == config.Shift && win == config.Win &&
               isDown(config.KeyCode);
    }

    /// <summary>True while any assignable, non-modifier key is held.</summary>
    public static bool AnyTriggerDown(Func<int, bool> isDown)
    {
        for (var code = FirstKeyCode; code <= LastKeyCode; code++)
        {
            if (IsAllowedTrigger(code) && isDown(code))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns the first assignable key currently held, together with the held modifiers,
    /// or null when only modifiers (or nothing) are down.
    /// </summary>
    public static HotkeyConfig? TryCapture(Func<int, bool> isDown)
    {
        for (var code = FirstKeyCode; code <= LastKeyCode; code++)
        {
            if (!IsAllowedTrigger(code) || !isDown(code))
                continue;

            return new HotkeyConfig
            {
                KeyCode = code,
                Ctrl = isDown(VkControl) || isDown(VkLControl) || isDown(VkRControl),
                Alt = isDown(VkMenu) || isDown(VkLMenu) || isDown(VkRMenu),
                Shift = isDown(VkShift) || isDown(VkLShift) || isDown(VkRShift),
                Win = isDown(VkLWin) || isDown(VkRWin),
            };
        }
        return null;
    }

    public static string Format(HotkeyConfig? config)
    {
        if (config == null || !IsAllowedTrigger(config.KeyCode))
            return "未设置";

        var parts = new List<string>(5);
        if (config.Ctrl)
            parts.Add("Ctrl");
        if (config.Alt)
            parts.Add("Alt");
        if (config.Shift)
            parts.Add("Shift");
        if (config.Win)
            parts.Add("Win");
        parts.Add(KeyName(config.KeyCode));
        return string.Join(" + ", parts);
    }

    public static string KeyName(int keyCode) => keyCode switch
    {
        0x01 => "鼠标左键",
        0x02 => "鼠标右键",
        0x03 => "Cancel",
        0x04 => "鼠标中键",
        0x05 => "鼠标侧键 1",
        0x06 => "鼠标侧键 2",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0C => "Clear",
        0x0D => "Enter",
        0x13 => "Pause",
        0x14 => "Caps Lock",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "Page Up",
        0x22 => "Page Down",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2C => "Print Screen",
        0x2D => "Insert",
        0x2E => "Delete",
        0x5D => "菜单键",
        0x90 => "Num Lock",
        0x91 => "Scroll Lock",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        >= 0x30 and <= 0x39 => ((char)keyCode).ToString(),
        >= 0x41 and <= 0x5A => ((char)keyCode).ToString(),
        >= 0x60 and <= 0x69 => $"小键盘 {keyCode - 0x60}",
        0x6A => "小键盘 *",
        0x6B => "小键盘 +",
        0x6C => "小键盘 Enter",
        0x6D => "小键盘 -",
        0x6E => "小键盘 .",
        0x6F => "小键盘 /",
        >= 0x70 and <= 0x87 => $"F{keyCode - 0x70 + 1}",
        _ => $"按键 {keyCode}",
    };
}
