using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// **样式层** —— 把 ui-prototype.html 里每个控件的 CSS 翻译成 Godot 的 StyleBox。
/// 预览工程与 mod **共用这一份文件**（见 preview/Preview.csproj 的 Compile Include），
/// 所以预览里调好的观感 = 游戏里跑的观感。
///
/// 数值全部取自原型 CSS，注释里标了对应的 CSS 属性。
/// </summary>
public static class Styles
{
    private static UiColors C => DesignTokens.C;

    // ── 按钮：原型 .ghost / .inst button ────────────────────────────────
    public static void StyleButton(Button b, bool accent = false)
    {
        b.AddThemeColorOverride("font_color", accent ? C.GoldHi : C.InkDim);
        b.AddThemeColorOverride("font_hover_color", accent ? C.GoldHi : C.Ink);
        b.AddThemeColorOverride("font_pressed_color", C.GoldHi);
        b.AddThemeFontSizeOverride("font_size", 12);

        b.AddThemeStyleboxOverride("normal", Flat(
            accent ? Mix(C.Recess, C.Gold, 0.16f) : C.Recess,
            accent ? C.Line2 : C.Line, 1, 3));
        b.AddThemeStyleboxOverride("hover", Flat(Mix(C.Recess, C.Gold, 0.10f), C.Line2, 1, 3));
        b.AddThemeStyleboxOverride("pressed", Flat(Mix(C.Recess, C.Gold, 0.22f), C.Gold, 1, 3));
        b.AddThemeStyleboxOverride("disabled", Flat(C.Recess, C.Line, 1, 3));
    }

    // ── 主按钮：原型 .play（鎏金）────────────────────────────────────────
    public static void StylePlayButton(Button b)
    {
        b.AddThemeColorOverride("font_color", new Color(0.14f, 0.11f, 0.03f));
        b.AddThemeFontSizeOverride("font_size", 12);
        b.AddThemeStyleboxOverride("normal", Flat(C.Gold, C.GoldLo, 1, 3));
        b.AddThemeStyleboxOverride("hover", Flat(C.GoldHi, C.Gold, 1, 3));
        b.AddThemeStyleboxOverride("pressed", Flat(C.GoldLo, C.GoldLo, 1, 3));
        b.Material = PanelShader.MakeControlGradient(1.10f, 0.92f, 0.42f);
    }

    // ── 分段按钮（迷你/标准/大，自由弹/自动/跟弹）────────────────────────
    public static void StyleSegButton(Button b, bool on)
    {
        b.AddThemeColorOverride("font_color", on ? C.GoldHi : C.InkDim);
        b.AddThemeFontSizeOverride("font_size", 12);
        b.AddThemeStyleboxOverride("normal", Flat(on ? Mix(C.Recess, C.Gold, 0.20f) : C.Recess, C.Line, 1, 3));
        b.AddThemeStyleboxOverride("hover", Flat(Mix(C.Recess, C.Gold, 0.12f), C.Line2, 1, 3));
        b.AddThemeStyleboxOverride("pressed", Flat(Mix(C.Recess, C.Gold, 0.26f), C.Gold, 1, 3));
    }

    // ── 滑块：原型 input[type=range] ────────────────────────────────────
    public static void StyleSlider(Slider s)
    {
        var track = Flat(C.Recess.Darkened(0.3f), C.Line, 1, 2);
        track.ContentMarginTop = 3;
        track.ContentMarginBottom = 3;
        s.AddThemeStyleboxOverride("slider", track);

        var grab = Flat(C.Gold, C.GoldLo, 1, 7);
        grab.SetCornerRadiusAll(7);
        grab.ContentMarginTop = 5;
        grab.ContentMarginBottom = 5;
        grab.ContentMarginLeft = 5;
        grab.ContentMarginRight = 5;
        s.AddThemeStyleboxOverride("grabber_area", grab);
        s.AddThemeStyleboxOverride("grabber_area_highlight", Flat(C.GoldHi, C.Gold, 1, 7));
        s.Material = null;   // 滑块用 stylebox，不叠渐变
    }

    // ── 琴键：原型 .wk（4 档渐变 + 顶部高光）────────────────────────────
    public static void StyleWhiteKey(Button b)
    {
        b.AddThemeColorOverride("font_color", new Color(0.42f, 0.37f, 0.27f));
        b.AddThemeColorOverride("font_hover_color", new Color(0.30f, 0.26f, 0.18f));
        b.AddThemeColorOverride("font_pressed_color", new Color(0.16f, 0.12f, 0.03f));
        b.AddThemeFontSizeOverride("font_size", 11);

        b.AddThemeStyleboxOverride("normal", Flat(C.Key2, C.KeyEdge, 1, 4));
        b.AddThemeStyleboxOverride("hover", Flat(C.Key1, C.KeyEdge, 1, 4));
        b.AddThemeStyleboxOverride("pressed", Flat(C.Gold, C.GoldLo, 1, 4));
        b.Material = PanelShader.MakeControlGradient(1.22f, 0.80f, 0.40f);
    }

    // ── 开关：原型 .sw ──────────────────────────────────────────────────
    public static void StyleCheckButton(CheckButton b)
    {
        b.AddThemeColorOverride("font_color", C.InkDim);
        b.AddThemeFontSizeOverride("font_size", 12);
        foreach (var st in new[] { "normal", "hover", "pressed", "disabled" })
            b.AddThemeStyleboxOverride(st, Flat(Colors.Transparent, Colors.Transparent, 0, 0));
    }

    // ── 标签 ────────────────────────────────────────────────────────────
    public static Label Label(string text, Color color, int size)
    {
        var l = new Label { Text = text };
        l.AddThemeColorOverride("font_color", color);
        l.AddThemeFontSizeOverride("font_size", size);
        return l;
    }

    // ── 工具 ────────────────────────────────────────────────────────────
    public static StyleBoxFlat Flat(Color bg, Color border, int bw, int radius)
    {
        var sb = new StyleBoxFlat { BgColor = bg, BorderColor = border };
        sb.SetBorderWidthAll(bw);
        sb.SetCornerRadiusAll(radius);
        return sb;
    }

    private static Color Mix(Color a, Color b, float t) => a.Lerp(b, t);

    /// <summary>
    /// **给整棵 UI 树统一刷样式** —— 一个插入点就能让所有控件吃到原型的观感，
    /// 不必去改几百处控件创建代码。
    /// </summary>
    public static int ApplyToTree(Node root, int depth = 0)
    {
        if (depth > 14) return 0;
        int n = 0;
        foreach (var child in root.GetChildren())
        {
            switch (child)
            {
                case CheckButton cb: StyleCheckButton(cb); n++; break;
                case OptionButton ob: StyleButton(ob); n++; break;
                case Button b: StyleButton(b); n++; break;
                case Slider sl: StyleSlider(sl); n++; break;
                // ★ 文字行距：多行 Label（状态/联机信息）原来行贴行，太挤 ✗
                //   加 line_spacing 让每行之间有呼吸（原型 CSS 的 line-height 同理）
                case Label lb: lb.AddThemeConstantOverride("line_spacing", 6); n++; break;
            }
            n += ApplyToTree(child, depth + 1);
        }
        return n;
    }
}
