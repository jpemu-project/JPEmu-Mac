// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Input;
using JPEmuRenamer.Platform;

namespace JPEmuRenamer.Emulation;

/// <summary>
/// Windows の仮想キー（VK）と libretro のキー番号（RETROK_*）の対応。パソコン系の機種でキーボードをそのまま使うときに使う。
/// 記号のキーは配列で位置が違うので、日本語キーボード（106/109）と英語キーボード（101/104）で対応を変える。
/// </summary>
public static class KeyboardMap
{
    // libretro の修飾キーの印（retro_mod）
    public const ushort ModShift = 0x01, ModCtrl = 0x02, ModAlt = 0x04, ModMeta = 0x08,
                        ModNumLock = 0x10, ModCapsLock = 0x20, ModScrollLock = 0x40;

    /// <summary>日本語配列のキーボードか（記号のキーの対応を変える。起動したときに1回だけ調べる）</summary>
    private static readonly bool IsJapaneseLayout = OperatingSystem.IsMacOS() && MacNative.IsJisKeyboard();

    private static readonly Dictionary<int, uint> vkToRetro = Build();
    private static readonly Dictionary<uint, int> retroToVk = vkToRetro.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.First().Key);

    /// <summary>VK → RETROK（対応が無ければ 0 = RETROK_UNKNOWN）</summary>
    public static uint ToRetro(int vk) => vkToRetro.TryGetValue(vk, out var r) ? r : 0;

    /// <summary>RETROK → VK（対応が無ければ 0）</summary>
    public static int ToVk(uint retro) => retroToVk.TryGetValue(retro, out var v) ? v : 0;

    /// <summary>キーボードの対応表に載っている VK（押された・離されたを調べる対象）</summary>
    public static IEnumerable<int> MappedKeys => vkToRetro.Keys;

    // ---------- キーの番号 ----------

    // 記号のキーは、キーの位置で決める（Windows の VK と同じ割り当て）。日本語配列では、同じ位置でも記号が違う
    private static int OemVk(PhysicalKey k) => k switch
    {
        PhysicalKey.Comma => 0xBC, PhysicalKey.Minus => 0xBD, PhysicalKey.Period => 0xBE, PhysicalKey.Slash => 0xBF,
        PhysicalKey.Semicolon => IsJapaneseLayout ? 0xBB : 0xBA,
        PhysicalKey.Quote => IsJapaneseLayout ? 0xBA : 0xDE,
        PhysicalKey.Equal => IsJapaneseLayout ? 0xDE : 0xBB,
        PhysicalKey.BracketLeft => IsJapaneseLayout ? 0xC0 : 0xDB,
        PhysicalKey.BracketRight => IsJapaneseLayout ? 0xDB : 0xDD,
        PhysicalKey.Backslash => IsJapaneseLayout ? 0xDD : 0xDC,
        PhysicalKey.Backquote => 0xC0,
        PhysicalKey.IntlYen => 0xDC,
        PhysicalKey.IntlRo or PhysicalKey.IntlBackslash => 0xE2,
        _ => 0
    };

    /// <summary>
    /// Avalonia のキーから、Windows の仮想キーの番号（VK）にする。対応が無ければ 0。
    /// 文字のキーは打てる文字で、日本語入力などで文字が分からないときと記号は、キーの位置で決める
    /// </summary>
    public static int VkOf(Key key, PhysicalKey physical)
    {
        if (key is >= Key.A and <= Key.Z) return 'A' + (key - Key.A);
        if (OemVk(physical) is > 0 and var oem) return oem;
        if (physical is >= PhysicalKey.A and <= PhysicalKey.Z) return 'A' + (physical - PhysicalKey.A);
        if (physical is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9) return '0' + (physical - PhysicalKey.Digit0);
        if (key is >= Key.D0 and <= Key.D9) return '0' + (key - Key.D0);
        if (physical is >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9) return 0x60 + (physical - PhysicalKey.NumPad0);
        if (key is >= Key.F1 and <= Key.F24) return 0x70 + (key - Key.F1);
        if (physical == PhysicalKey.NumPadEnter) return 0x0D;
        return key switch
        {
            Key.Back => 0x08, Key.Tab => 0x09, Key.Clear => 0x0C, Key.Return => 0x0D, Key.Pause => 0x13, Key.CapsLock => 0x14,
            Key.Escape => 0x1B, Key.Space => 0x20, Key.PageUp => 0x21, Key.PageDown => 0x22, Key.End => 0x23, Key.Home => 0x24,
            Key.Left => 0x25, Key.Up => 0x26, Key.Right => 0x27, Key.Down => 0x28, Key.PrintScreen => 0x2C, Key.Insert => 0x2D, Key.Delete => 0x2E,
            Key.LWin => 0x5B, Key.RWin => 0x5C, Key.Apps => 0x5D,
            Key.Multiply => 0x6A, Key.Add => 0x6B, Key.Subtract => 0x6D, Key.Decimal => 0x6E, Key.Divide => 0x6F,
            Key.NumLock => 0x90, Key.Scroll => 0x91,
            Key.LeftShift => 0xA0, Key.RightShift => 0xA1, Key.LeftCtrl => 0xA2, Key.RightCtrl => 0xA3, Key.LeftAlt => 0xA4, Key.RightAlt => 0xA5,
            _ => 0
        };
    }

    /// <summary>キーの名前（割り当ての画面に出す）。Mac のキーボードに書いてある名前にする</summary>
    public static string NameOf(int vk)
    {
        if (vk is >= 'A' and <= 'Z' or >= '0' and <= '9') return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return "Num " + (vk - 0x60);
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        return vk switch
        {
            0x01 => "🖱 L", 0x02 => "🖱 R", 0x04 => "🖱 M",
            0x08 => "⌫", 0x09 => "Tab", 0x0C => "Clear", 0x0D => "Enter", 0x13 => "Pause", 0x14 => "Caps Lock", 0x1B => "Esc", 0x20 => "Space",
            0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home", 0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓",
            0x2C => "Print Screen", 0x2D => "Insert", 0x2E => "Delete", 0x5B => "⌘", 0x5C => Services.Loc.F("KeyRight", "⌘"), 0x5D => "Menu",
            0x6A => "Num *", 0x6B => "Num +", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /", 0x90 => "Num Lock", 0x91 => "Scroll Lock",
            0x10 => "Shift", 0x11 => "Ctrl", 0x12 or 0xA4 => "Option",
            0xA0 => Services.Loc.F("KeyLeft", "Shift"), 0xA1 => Services.Loc.F("KeyRight", "Shift"),
            0xA2 => Services.Loc.F("KeyLeft", "Ctrl"), 0xA3 => Services.Loc.F("KeyRight", "Ctrl"),
            0xA5 => Services.Loc.F("KeyRight", "Option"),
            0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xDB => "[", 0xDD => "]",
            0xBA => IsJapaneseLayout ? ":" : ";", 0xBB => IsJapaneseLayout ? ";" : "=", 0xC0 => IsJapaneseLayout ? "@" : "`",
            0xDE => IsJapaneseLayout ? "^" : "'", 0xDC => IsJapaneseLayout ? "¥" : "\\", 0xE2 => IsJapaneseLayout ? "_" : "§",
            _ => "VK" + vk
        };
    }

    private static Dictionary<int, uint> Build()
    {
        var m = new Dictionary<int, uint>
        {
            [0x08] = 8,   // Backspace
            [0x09] = 9,   // Tab
            [0x0C] = 12,  // Clear
            [0x0D] = 13,  // Enter
            [0x13] = 19,  // Pause
            [0x1B] = 27,  // Esc
            [0x20] = 32,  // Space
            [0x2E] = 127, // Delete
            [0x26] = 273, [0x28] = 274, [0x27] = 275, [0x25] = 276, // ↑ ↓ → ←
            [0x2D] = 277, [0x24] = 278, [0x23] = 279, [0x21] = 280, [0x22] = 281, // Insert Home End PageUp PageDown
            [0x6E] = 266, [0x6F] = 267, [0x6A] = 268, [0x6D] = 269, [0x6B] = 270, // テンキーの . / * - +
            [0x90] = 300, [0x14] = 301, [0x91] = 302, // NumLock CapsLock ScrollLock
            [0xA1] = 303, [0xA0] = 304, [0xA3] = 305, [0xA2] = 306, [0xA5] = 307, [0xA4] = 308, // 右左 Shift Ctrl Alt
            [0x5B] = 311, [0x5C] = 312, [0x5D] = 319, // 左右 Windows、アプリケーション
            [0x2C] = 316, // PrintScreen
            [0xBC] = 44, [0xBD] = 45, [0xBE] = 46, [0xBF] = 47, // , - . /
            [0xDB] = 91, [0xDD] = 93, // [ ]
        };
        for (int i = 0; i < 26; i++) m['A' + i] = (uint)('a' + i);
        for (int i = 0; i < 10; i++) m['0' + i] = (uint)('0' + i);
        for (int i = 0; i < 10; i++) m[0x60 + i] = (uint)(256 + i);   // テンキーの 0〜9
        for (int i = 0; i < 15; i++) m[0x70 + i] = (uint)(282 + i);   // F1〜F15

        if (IsJapaneseLayout)
        {
            m[0xBA] = 58;  // :（＊）
            m[0xBB] = 59;  // ;（＋）
            m[0xC0] = 64;  // @（｀）
            m[0xDE] = 94;  // ^（～）
            m[0xDC] = 92;  // ￥（｜）
            m[0xE2] = 95;  // ＼（＿）ろ
        }
        else
        {
            m[0xBA] = 59;  // ;
            m[0xBB] = 61;  // =
            m[0xC0] = 96;  // `
            m[0xDE] = 39;  // '
            m[0xDC] = 92;  // \
            m[0xE2] = 92;  // 102キーの \
        }
        return m;
    }

    /// <summary>いま押されているキー（keys[vk]）から、libretro の修飾キーの印を作る</summary>
    public static ushort Modifiers(Func<int, bool> down)
    {
        ushort mods = 0;
        if (down(0xA0) || down(0xA1)) mods |= ModShift;
        if (down(0xA2) || down(0xA3)) mods |= ModCtrl;
        if (down(0xA4) || down(0xA5)) mods |= ModAlt;
        if (down(0x5B) || down(0x5C)) mods |= ModMeta;
        // Mac のテンキーには NumLock が無く、いつも数字になる
        mods |= ModNumLock;
        if (OperatingSystem.IsMacOS() && MacNative.CapsLockOn) mods |= ModCapsLock;
        return mods;
    }

    /// <summary>押されたキーが打つ文字（Shift などを考えた Unicode。文字にならないキーは 0）</summary>
    public static uint Character(int vk) => InputManager.Instance.Symbol(vk);
}
