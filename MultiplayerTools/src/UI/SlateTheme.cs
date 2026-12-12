using Godot;
using UiFont = MultiplayerTools.Panel.UiFont;
namespace MultiplayerTools.UI;

internal static class SlateTheme
{
    internal static readonly Color Background = new("121F26"), Surface = new("19262D"), Raised = new("203039"), Line = new("34434A"),
        Text = new("E6E3D9"), Muted = new("91A1A3"), Accent = new("85B9B7"), Gold = new("C9B182"), Green = new("91C1A5"), Red = new("D7A095");
    internal static readonly Font Font = new SystemFont { FontNames = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Noto Sans CJK SC" }, AllowSystemFallback = true };
    internal static readonly Font HeadingFont = new SystemFont { FontNames = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Noto Sans CJK SC" }, FontWeight = 600, AllowSystemFallback = true };
    internal static StyleBoxFlat Box(Color fill, Color? border = null, int radius = 8, int padding = 12)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = border ?? Line };
        box.SetBorderWidthAll(1); box.SetCornerRadiusAll(radius); box.SetContentMarginAll(padding); return box;
    }
    internal static Theme Create()
    {
        var t = new Theme { DefaultFont = Font, DefaultFontSize = UiFont.Scaled(16) };
        foreach (string type in new[] { "Label", "RichTextLabel", "Button", "OptionButton", "LineEdit", "PopupMenu", "LinkButton" })
            t.SetColor(type == "RichTextLabel" ? "default_color" : "font_color", type, Text);
        foreach (string type in new[] { "Button", "OptionButton" })
        {
            t.SetStylebox("normal", type, Box(Raised, Line, 5)); t.SetStylebox("hover", type, Box(new Color("293E47"), Accent, 5));
            t.SetStylebox("pressed", type, Box(new Color("29434A"), Accent, 5)); t.SetStylebox("disabled", type, Box(Surface, Line, 5));
            t.SetStylebox("focus", type, Box(Colors.Transparent, Accent, 5, 0));
            t.SetColor("font_hover_color", type, Text); t.SetColor("font_pressed_color", type, Text); t.SetColor("font_disabled_color", type, Muted);
            t.SetConstant("outline_size", type, 0); t.SetColor("font_outline_color", type, Colors.Transparent); t.SetConstant("h_separation", type, 10);
        }
        t.SetStylebox("normal", "LineEdit", Box(new Color("132129"), Line, 5)); t.SetStylebox("focus", "LineEdit", Box(Colors.Transparent, Accent, 5, 0));
        t.SetStylebox("read_only", "LineEdit", Box(Surface, Line, 5)); t.SetColor("caret_color", "LineEdit", Accent);
        t.SetColor("font_placeholder_color", "LineEdit", Muted); t.SetColor("selection_color", "LineEdit", new Color("355B63"));
        t.SetStylebox("panel", "PopupMenu", Box(Surface, Line, 6, 8)); t.SetStylebox("hover", "PopupMenu", Box(Raised, Accent, 4, 6));
        t.SetColor("font_hover_color", "PopupMenu", Text); t.SetConstant("v_separation", "PopupMenu", 12);
        t.SetStylebox("panel", "TooltipPanel", Box(Raised, Line, 5)); t.SetColor("font_color", "TooltipLabel", Text);
        foreach (string type in new[] { "VScrollBar", "HScrollBar" })
        {
            t.SetStylebox("scroll", type, Box(new Color("101A20"), Colors.Transparent, 3, 2));
            t.SetStylebox("grabber", type, Box(new Color("4B626A"), Colors.Transparent, 3, 2));
            t.SetStylebox("grabber_highlight", type, Box(Accent, Colors.Transparent, 3, 2)); t.SetStylebox("grabber_pressed", type, Box(Accent, Colors.Transparent, 3, 2));
        }
        t.SetStylebox("slider", "HSlider", Box(Line, Colors.Transparent, 3, 2)); t.SetStylebox("grabber_area", "HSlider", Box(Accent, Colors.Transparent, 3, 2));
        t.SetStylebox("grabber_area_highlight", "HSlider", Box(Accent, Colors.Transparent, 3, 2)); return t;
    }
    internal static void Button(Button b, bool primary = false, bool danger = false)
    {
        b.Theme = Create(); b.CustomMinimumSize = new Vector2(0, 42); UiFont.ApplyTo(b, 16);
        if (!primary && !danger) return;
        Color fill = new(danger ? "663B38" : "326169"), border = new(danger ? "A36C60" : "598B8E");
        b.AddThemeStyleboxOverride("normal", Box(fill, border, 5)); b.AddThemeStyleboxOverride("hover", Box(fill.Lightened(.12f), danger ? Red : Accent, 5));
        b.AddThemeStyleboxOverride("pressed", Box(fill.Darkened(.12f), border, 5));
    }
    private static readonly Dictionary<string, Texture2D> Icons = new();
    internal static Texture2D Icon(string name)
    {
        if (Icons.TryGetValue(name, out var icon)) return icon;
        string path = name switch
        {
            "save" => "M3 6h7l2 2h9v12H3z", "takeover" => "M4 7h15m-4-4 4 4-4 4M20 17H5m4-4-4 4 4 4",
            "add" => "M12 5v14M5 12h14", "remove" => "M5 12h14", "backup" => "M3 4h18v4H3zM5 8v12h14V8M10 12h4",
            "settings" => "M9 3h6l1 3 3 1 2 5-2 5-3 1-1 3H9l-1-3-3-1-2-5 2-5 3-1zM15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0",
            "shield" => "M12 3 3 6v6c0 5 9 9 9 9s9-4 9-9V6zM8 12l3 3 5-6", "lock" => "M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3",
            "check" => "m5 12 4 4L19 6", "crest" => "m12 2 8 10-8 10-8-10zM12 6v12M7 12h10", _ => "M6 6l12 12M18 6 6 18"
        };
        using var image = new Image();
        image.LoadSvgFromString($"<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24'><path d='{path}' fill='none' stroke='#d8e3df' stroke-width='1.5' stroke-linecap='round' stroke-linejoin='round'/></svg>");
        return Icons[name] = ImageTexture.CreateFromImage(image);
    }
}
