using System.Collections.Generic;
using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// 复用**游戏自己的 UI 贴图**做样式 —— 这是"去违和"最有效的一招。
///
/// 依据（游戏内实测，非猜测）：游戏的界面**不用 Godot Theme**（探针 themed=0）、
/// 也**不用 NinePatchRect**（ninepatch=0），视觉完全来自**贴图**（texture=28）。
/// 因此想"像游戏的一部分"，唯一正解就是**用它的美术资源**。
///
/// 所有方法在加载失败时返回 null，调用方保留自绘样式 —— 换皮失败也不会把面板弄坏。
/// </summary>
public static class GameTheme
{
    // 游戏素材路径（探针列出的真实路径）
    public const string PanelPatch = "res://images/ui/dialogue_nine_patch.png";
    public const string TinyPatch = "res://images/ui/tiny_nine_patch.png";
    public const string SubmenuPanel = "res://images/packed/common_ui/submenu_panel.png";
    public const string Button = "res://images/packed/common_ui/event_button.png";
    public const string ButtonOutline = "res://images/packed/common_ui/event_button_outline.png";
    public const string TabSelected = "res://images/packed/common_ui/settings_tab_selected.png";
    public const string HoverTip = "res://images/ui/hover_tip.png";
    public const string KeyboardIcon = "res://images/ui/keyboard_icon_ninepatch.png";

    private static readonly Dictionary<string, Texture2D?> Cache = new();

    /// <summary>加载游戏贴图（带缓存；失败返回 null）。</summary>
    public static Texture2D? Tex(string path)
    {
        if (Cache.TryGetValue(path, out var cached)) return cached;
        Texture2D? t = null;
        try
        {
            if (ResourceLoader.Exists(path)) t = GD.Load<Texture2D>(path);
        }
        catch { /* 加载失败 → null，调用方回退 */ }
        Cache[path] = t;
        return t;
    }

    /// <summary>把游戏贴图包成九宫格样式；失败返回 null。</summary>
    public static StyleBoxTexture? Patch(string path, float? margin = null, Color? modulate = null)
    {
        var t = Tex(path);
        if (t == null) return null;

        var sb = new StyleBoxTexture { Texture = t };
        // 没给 margin 就按贴图尺寸推断（最多取 1/4 边），避免拉伸时把边角拉花
        float m = margin ?? Mathf.Min(24f, Mathf.Min(t.GetWidth(), t.GetHeight()) / 4f);
        sb.TextureMarginLeft = m;
        sb.TextureMarginRight = m;
        sb.TextureMarginTop = m;
        sb.TextureMarginBottom = m;
        if (modulate.HasValue) sb.ModulateColor = modulate.Value;
        return sb;
    }

    /// <summary>诊断用：报告各素材是否可用（自检打印）。</summary>
    public static string Describe()
    {
        var parts = new List<string>();
        foreach (var p in new[] { PanelPatch, SubmenuPanel, Button, ButtonOutline, TabSelected, HoverTip, KeyboardIcon })
        {
            var t = Tex(p);
            parts.Add($"{System.IO.Path.GetFileNameWithoutExtension(p)}={(t == null ? "无" : $"{t.GetWidth()}x{t.GetHeight()}")}");
        }
        return string.Join(" ", parts);
    }
}
