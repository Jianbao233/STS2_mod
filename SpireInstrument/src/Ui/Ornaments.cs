using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// 菱形装饰 —— 原型里 <c>.sect i</c> 与四角包边端点用的那个小菱形。
/// 用自定义绘制而不是贴图：零素材、任意配色、任意缩放都不糊。
/// </summary>
public partial class Diamond : Control
{
    /// <summary>填充色（一般给 Gold 或 GoldHi）。</summary>
    public Color Fill = Colors.White;

    /// <summary>外接正方形边长（像素）。菱形对角线 = 该值。</summary>
    public float Side = 4f;

    /// <summary>是否画一圈淡光晕（原型里菱形带 glow）。</summary>
    public bool Glow;

    public override void _Draw()
    {
        float s = Side;
        var mid = s / 2f;
        var pts = new Vector2[]
        {
            new(mid, 0f),
            new(s, mid),
            new(mid, s),
            new(0f, mid),
        };

        if (Glow)
        {
            // 外扩一圈低透明度菱形当光晕
            var glow = new Color(Fill.R, Fill.G, Fill.B, Fill.A * 0.28f);
            float e = s * 0.55f;
            DrawColoredPolygon(new Vector2[]
            {
                new(mid, -e), new(s + e, mid), new(mid, s + e), new(-e, mid),
            }, glow);
        }

        DrawColoredPolygon(pts, Fill);
    }
}

/// <summary>
/// 四角鎏金包边：一条 L 形金线 + 角上的小菱形。
/// 原型里 <c>.orn</c> 的等价物 —— 面板"像一只木匣"而不是"一个设置框"的关键细节。
/// </summary>
public partial class CornerOrnament : Control
{
    public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }

    public Corner At = Corner.TopLeft;
    public Color Line = Colors.White;
    public float ArmLength = 24f;
    public float Thickness = 1f;
    public float DiamondSide = 4f;

    /// <summary>线的不透明度（原型是 .7）。</summary>
    public float LineAlpha = 0.7f;

    public override void _Draw()
    {
        float a = ArmLength;
        var c = Line with { A = LineAlpha };

        // L 形：沿两条边各画一段
        switch (At)
        {
            case Corner.TopLeft:
                DrawLine(new Vector2(0f, 0f), new Vector2(a, 0f), c, Thickness);
                DrawLine(new Vector2(0f, 0f), new Vector2(0f, a), c, Thickness);
                break;
            case Corner.TopRight:
                DrawLine(new Vector2(Size.X, 0f), new Vector2(Size.X - a, 0f), c, Thickness);
                DrawLine(new Vector2(Size.X, 0f), new Vector2(Size.X, a), c, Thickness);
                break;
            case Corner.BottomLeft:
                DrawLine(new Vector2(0f, Size.Y), new Vector2(a, Size.Y), c, Thickness);
                DrawLine(new Vector2(0f, Size.Y), new Vector2(0f, Size.Y - a), c, Thickness);
                break;
            default:
                DrawLine(new Vector2(Size.X, Size.Y), new Vector2(Size.X - a, Size.Y), c, Thickness);
                DrawLine(new Vector2(Size.X, Size.Y), new Vector2(Size.X, Size.Y - a), c, Thickness);
                break;
        }

        // 角上的菱形（用同一个 Control 画，省一个节点）
        float s = DiamondSide, mid = s / 2f;
        var origin = At switch
        {
            Corner.TopLeft => new Vector2(-mid, -mid),
            Corner.TopRight => new Vector2(Size.X - mid, -mid),
            Corner.BottomLeft => new Vector2(-mid, Size.Y - mid),
            _ => new Vector2(Size.X - mid, Size.Y - mid),
        };
        var glow = new Color(Line.R, Line.G, Line.B, 0.30f);
        DrawColoredPolygon(new Vector2[]
        {
            origin + new Vector2(mid, -mid * 1.2f),
            origin + new Vector2(s + mid * 0.2f, mid),
            origin + new Vector2(mid, s + mid * 0.2f),
            origin + new Vector2(-mid * 0.2f, mid),
        }, glow);
        DrawColoredPolygon(new Vector2[]
        {
            origin + new Vector2(mid, 0f),
            origin + new Vector2(s, mid),
            origin + new Vector2(mid, s),
            origin + new Vector2(0f, mid),
        }, Line);
    }
}

/// <summary>
/// 一条**渐变金线** —— 原型里 <c>.sect::after</c> 与标题栏下沿的鎏金分隔。
/// Godot 的 StyleBoxFlat 不支持渐变，所以这里自己画。
/// </summary>
public partial class GradientRule : Control
{
    /// <summary>起点色（一般为 Gold 或 GoldLo）。</summary>
    public Color From = Colors.White;

    /// <summary>终点色（一般把 alpha 设 0 做淡出）。</summary>
    public Color To = new(1f, 1f, 1f, 0f);

    /// <summary>是否两端都淡出（原型标题栏那条是两端透明的）。</summary>
    public bool BothEndsFade;

    /// <summary>两端淡出时中间的高光色。</summary>
    public Color Middle = Colors.White;

    public float Thickness = 1f;

    public override void _Draw()
    {
        float w = Size.X;
        if (w <= 0f) return;

        const int steps = 48;
        for (int i = 0; i < steps; i++)
        {
            float t0 = i / (float)steps;
            float t1 = (i + 1) / (float)steps;
            float tm = (t0 + t1) * 0.5f;

            // 两端淡出：0 → 1 → 0 的三角权重，中间取 Middle
            Color col = BothEndsFade
                ? To.Lerp(Middle, 1f - Mathf.Abs(tm - 0.5f) * 2f)
                : From.Lerp(To, tm);

            DrawRect(new Rect2(t0 * w, 0f, (t1 - t0) * w + 0.6f, Thickness), col);
        }
    }
}

/// <summary>
/// 五线谱 —— 对齐原型 <c>.staff</c>：5 条向右淡出的谱线 + 按音高落下的音符圆点。
/// 自绘：零素材、任意配色、任意缩放都不糊。
/// </summary>
public partial class Staff : Control
{
    /// <summary>谱线颜色（一般给 Gold；透明度在绘制时衰减）。</summary>
    public Color LineColor = Colors.White;

    /// <summary>音符圆点颜色（一般给 GoldHi）。</summary>
    public Color NoteColor = Colors.White;

    /// <summary>最多显示多少个音符。</summary>
    public int Capacity = 9;

    /// <summary>圆点半径（像素）。</summary>
    public float DotRadius = 4.5f;

    private readonly System.Collections.Generic.List<int> _notes = new();

    /// <summary>记一个音（MIDI 音高）。越新的越靠右、越亮。</summary>
    public void Push(int midi)
    {
        _notes.Add(midi);
        while (_notes.Count > Capacity) _notes.RemoveAt(0);
        QueueRedraw();
    }

    public void Clear()
    {
        _notes.Clear();
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X, h = Size.Y;
        if (w <= 0f || h <= 0f) return;

        // 5 条谱线，向右淡出（与原型 .staff-lines 一致）
        const int steps = 40;
        for (int line = 0; line < 5; line++)
        {
            float y = h * (line + 1) / 6f;
            for (int i = 0; i < steps; i++)
            {
                float t0 = i / (float)steps;
                float t1 = (i + 1) / (float)steps;
                float a = Mathf.Lerp(0.26f, 0.03f, (t0 + t1) * 0.5f);
                DrawRect(new Rect2(t0 * w, y, (t1 - t0) * w + 0.6f, 1f),
                         new Color(LineColor.R, LineColor.G, LineColor.B, a));
            }
        }

        if (_notes.Count == 0) return;

        // 音高 → 纵向位置：以 C4(60) 为中线，每半音 7% 高度
        for (int i = 0; i < _notes.Count; i++)
        {
            float x = _notes.Count > 1
                ? i / (float)(_notes.Count - 1) * (w * 0.95f) + w * 0.025f
                : w * 0.5f;
            float t = 0.5f + (_notes[i] - 60) * 0.07f;
            float y = Mathf.Clamp(1f - t, 0.06f, 0.94f) * h;
            float fade = 0.45f + 0.55f * (i + 1) / _notes.Count;   // 越新越亮
            DrawCircle(new Vector2(x, y), DotRadius,
                       new Color(NoteColor.R, NoteColor.G, NoteColor.B, fade));
        }
    }
}
