using System;
using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// Godot <see cref="Key"/> ↔ 琴盘键位字符的互转（**唯一转换点**）。
///
/// 琴盘键位表在 <see cref="Core.LyreLayout"/> 里是字符形式（"Y" / ";" / "," ...），
/// 而 Godot 枚举名是 "Y" / "Semicolon" / "Comma"；两边对不上就会出现"按了没反应"。
/// 集中在这里转换，避免每个调用点各写一份（旧键盘就是散在各处的硬编码）。
///
/// 实现上**不依赖 OS.GetKeycodeString**（GodotSharp 4.5.1 里没核实到），
/// 只用枚举名去前缀 + 显式标点表 —— 与 <c>Core.MusicScale.KeyLabel</c> 的历史先例一致。
/// </summary>
public static class KeyToken
{
    /// <summary>把键值转成琴盘用的键位字符。</summary>
    public static string To(Key key)
    {
        string s = key.ToString();
        if (s.StartsWith("Key", StringComparison.Ordinal)) s = s.Substring(3);

        return s switch
        {
            "Comma" => ",",
            "Period" => ".",
            "Slash" => "/",
            "Semicolon" => ";",
            "Apostrophe" => "'",
            "Minus" => "-",
            "Equal" => "=",
            "Bracketleft" => "[",
            "Bracketright" => "]",
            "Space" => "Space",
            _ => s,
        };
    }

    /// <summary>可读的键位标签（tooltip 里显示"按 P 唤出"）。</summary>
    public static string Label(Key key)
    {
        string t = To(key);
        return string.IsNullOrEmpty(t) ? "?" : t;
    }
}
