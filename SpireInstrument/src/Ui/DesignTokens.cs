using Godot;

namespace SpireInstrument.Ui;

/// <summary>配色方案（对应 ui-prototype.html 的 data-theme）。</summary>
public enum UiPalette
{
    /// <summary>暗木鎏金：深胡桃木 + 老金。最贴近尖塔的木/石质感（原型默认）。</summary>
    DarkWood,

    /// <summary>玄石冷金：青灰石板 + 亮金。偏冷、偏克制。</summary>
    ColdStone,

    /// <summary>烛影暖铜：炉火边的暖铜色。最暖、最亲密。</summary>
    Ember,
}

/// <summary>一套完整配色。字段与原型里的 CSS 变量**一一对应**。</summary>
public sealed class UiColors
{
    // 场景底（面板外的雾光，仅全屏界面用）
    public Color Page1 { get; init; }
    public Color Page2 { get; init; }

    // 表面三层
    public Color Panel { get; init; }
    public Color PanelHi { get; init; }
    public Color PanelLo { get; init; }

    // 凹陷（侧栏木槽 / 卡片内底）与抬起
    public Color Recess { get; init; }
    public Color Raised { get; init; }

    // 琴键上方的毛毡压条
    public Color Felt1 { get; init; }
    public Color Felt2 { get; init; }

    // 描边两档
    public Color Line { get; init; }
    public Color Line2 { get; init; }

    // 金色三档
    public Color Gold { get; init; }
    public Color GoldHi { get; init; }
    public Color GoldLo { get; init; }

    // 文字三档
    public Color Ink { get; init; }
    public Color InkDim { get; init; }
    public Color InkFaint { get; init; }

    // 白键（顶 → 底 → 底边）
    public Color Key1 { get; init; }
    public Color Key2 { get; init; }
    public Color Key3 { get; init; }
    public Color KeyEdge { get; init; }

    // 黑键（顶 → 底 → 底边）
    public Color Kb1 { get; init; }
    public Color Kb2 { get; init; }
    public Color Kb3 { get; init; }
}

/// <summary>
/// **设计令牌** —— 面板所有颜色与结构尺寸的唯一来源。
///
/// 约定：这里的每一项都对应 ui-prototype.html 里的一个 CSS 变量，
/// 所以"换外观"＝改这里的常量，**不需要碰任何布局代码**。
///
/// 尺寸类令牌（字号、键高）走面板自己的 <c>Fs()</c> 缩放体系，不放在这里，
/// 因为那些要随「UI 缩放」设置实时变化。
/// </summary>
public static class DesignTokens
{
    /// <summary>当前配色。切换后调用 <c>InstrumentPanel.RebuildUi()</c> 生效。</summary>
    public static UiPalette Palette { get; set; } = UiPalette.DarkWood;

    /// <summary>当前生效的配色表。</summary>
    public static UiColors C => Palette switch
    {
        UiPalette.ColdStone => Stone,
        UiPalette.Ember => Ember,
        _ => Wood,
    };

    /// <summary>按配色 id 取配色（设置页用）。</summary>
    public static UiPalette ById(string id) => id switch
    {
        "stone" => UiPalette.ColdStone,
        "ember" => UiPalette.Ember,
        _ => UiPalette.DarkWood,
    };

    /// <summary>配色 id（落盘用）。</summary>
    public static string IdOf(UiPalette p) => p switch
    {
        UiPalette.ColdStone => "stone",
        UiPalette.Ember => "ember",
        _ => "wood",
    };

    // ── 结构常量（与原型一致；不随 UI 缩放变化的部分）──────────────
    /// <summary>面板圆角。</summary>
    public const int RadiusPanel = 5;

    /// <summary>卡片圆角。</summary>
    public const int RadiusCard = 3;

    /// <summary>面板三层边框：外暗边 / 金线 / 内斜面。</summary>
    public const int BorderOuter = 1;
    public const int BorderGold = 1;
    public const int BorderInner = 1;

    /// <summary>四角鎏金包边的边长。</summary>
    public const int CornerSize = 24;

    /// <summary>琴键上方毛毡压条的高度。</summary>
    public const int FeltHeight = 8;

    /// <summary>琴键与毛毡之间的缝隙。</summary>
    public const int FeltGap = 6;

    /// <summary>大字号音名用的衬线字体（原型 --font-dp）。</summary>
    public static readonly string DisplayFont = "Georgia, Songti SC, SimSun, serif";

    // ── 三套配色 ─────────────────────────────────────────────────
    /// <summary>#231B14 深胡桃木 + #C6A358 老金。</summary>
    private static readonly UiColors Wood = new()
    {
        Page1 = H(0x1C1610), Page2 = H(0x0A0806),
        Panel = H(0x231B14), PanelHi = H(0x2B2219), PanelLo = H(0x171009),
        Recess = H(0x100B07), Raised = H(0x2A2119),
        Felt1 = H(0x93301E), Felt2 = H(0x4A1209),
        Line = H(0xC6A358, .18f), Line2 = H(0xD2B066, .46f),
        Gold = H(0xC6A358), GoldHi = H(0xF6E0A4), GoldLo = H(0x6F5628),
        Ink = H(0xEEE3CE), InkDim = H(0xA4957C), InkFaint = H(0x6B6052),
        Key1 = H(0xFBF2E0), Key2 = H(0xECDCBE), Key3 = H(0xD5C09B), KeyEdge = H(0x8A774F),
        Kb1 = H(0x4C4238), Kb2 = H(0x211C18), Kb3 = H(0x120F0C),
    };

    /// <summary>#1B1F26 青灰石 + #D8B464 亮金。</summary>
    private static readonly UiColors Stone = new()
    {
        Page1 = H(0x14171C), Page2 = H(0x07080A),
        Panel = H(0x1B1F26), PanelHi = H(0x222732), PanelLo = H(0x0F1216),
        Recess = H(0x0A0C10), Raised = H(0x212630),
        Felt1 = H(0x1F4A63), Felt2 = H(0x0C1E2B),
        Line = H(0xAABEDC, .16f), Line2 = H(0xD8B462, .46f),
        Gold = H(0xD8B464), GoldHi = H(0xFAE7AC), GoldLo = H(0x776334),
        Ink = H(0xE6EAF1), InkDim = H(0x93A0B2), InkFaint = H(0x5F6A7A),
        Key1 = H(0xF7F8FA), Key2 = H(0xE2E6EC), Key3 = H(0xC6CCD6), KeyEdge = H(0x7C8593),
        Kb1 = H(0x3F454E), Kb2 = H(0x1C2026), Kb3 = H(0x0E1114),
    };

    /// <summary>#2C1D12 暖铜 + #DC9C56 烛金。</summary>
    private static readonly UiColors Ember = new()
    {
        Page1 = H(0x24160D), Page2 = H(0x0C0604),
        Panel = H(0x2C1D12), PanelHi = H(0x372518), PanelLo = H(0x1A1009),
        Recess = H(0x130B06), Raised = H(0x332315),
        Felt1 = H(0x8A3418), Felt2 = H(0x421508),
        Line = H(0xD89658, .20f), Line2 = H(0xECAC66, .50f),
        Gold = H(0xDC9C56), GoldHi = H(0xFFDCA6), GoldLo = H(0x8A5A2A),
        Ink = H(0xF5E6D2), InkDim = H(0xB89A7C), InkFaint = H(0x806851),
        Key1 = H(0xFEF4E2), Key2 = H(0xF0DCBC), Key3 = H(0xDBC096), KeyEdge = H(0x94714B),
        Kb1 = H(0x503C2B), Kb2 = H(0x251A12), Kb3 = H(0x150E08),
    };

    /// <summary>0xRRGGBB → Color（可带 alpha）。</summary>
    private static Color H(uint rgb, float a = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        a);

    /// <summary>自检用：当前配色的关键色摘要。</summary>
    public static string Describe() =>
        $"{IdOf(Palette)} panel={C.Panel.ToHtml(false)} gold={C.Gold.ToHtml(false)} " +
        $"ink={C.Ink.ToHtml(false)} key={C.Key1.ToHtml(false)} felt={C.Felt1.ToHtml(false)}";
}
