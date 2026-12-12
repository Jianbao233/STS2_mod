using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// **面板底板着色器** —— 路线 B 的核心。
///
/// 为什么需要它：Godot 的 <c>StyleBoxFlat</c> 只能画**纯色 + 单色描边 + 圆角**，
/// 而原型的 CSS 用了垂直渐变、渐变描边、内阴影、顶部高光 —— 这些 StyleBoxFlat 全做不到。
/// 但 Godot **支持着色器**，这些在 fragment shader 里都是几行的事。
///
/// 对应原型 CSS：
///   background: linear-gradient(180deg, panel-hi, panel, panel-lo)
///   border: 1px solid line-2          （带渐变）
///   box-shadow: inset 0 1px 0 rgba(255,255,255,.045)   （顶部高光）
///   border-radius: 5px
/// </summary>
public static class PanelShader
{
    private static Shader? _controlGradientShader;   // 所有控件渐变共享同一个编译结果

    /// <summary>面板底板着色器（SDF 圆角 + 垂直渐变 + 渐变描边 + 内高光 + 外投影）。</summary>
    public const string Source = @"
shader_type canvas_item;

// values copied from ui-prototype.html [data-theme=wood] + .panel
uniform vec4  col_top     : source_color = vec4(0.169, 0.133, 0.098, 1.0);  // #2b2219
uniform vec4  col_mid     : source_color = vec4(0.137, 0.106, 0.078, 1.0);  // #231b14
uniform vec4  col_bottom  : source_color = vec4(0.090, 0.063, 0.035, 1.0);  // #171009
uniform vec4  glow_color  : source_color = vec4(0.788, 0.663, 0.380, 1.0);  // #c9a961
uniform vec4  border_col  : source_color = vec4(0.824, 0.690, 0.400, 0.46); // rgba(210,176,102,.46)
uniform vec2  panel_size  = vec2(800.0, 600.0);
uniform float corner_r    = 5.0;
uniform float border_w    = 1.0;
uniform float mid_at      = 0.46;    // prototype gradient stop
uniform float glow_px     = 120.0;   // prototype: transparent by 120px
uniform float glow_amt    = 0.055;   // prototype: rgba(201,169,97,.055)
uniform float top_line    = 0.045;   // prototype: inset 0 1px 0 rgba(255,255,255,.045)
uniform float bottom_line = 0.60;    // prototype: inset 0 -1px 0 rgba(0,0,0,.6)

void fragment() {
    vec2 hs = panel_size * 0.5;
    vec2 p  = UV * panel_size - hs;
    vec2 q  = abs(p) - hs + vec2(corner_r);
    float d  = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - corner_r;
    float aa = max(fwidth(d), 0.0001);
    float inside = 1.0 - smoothstep(-aa, aa, d);

    // three-stop gradient (0 -> 46% -> 100%), matching the prototype
    vec3 col = mix(col_top.rgb, col_mid.rgb, smoothstep(0.0, mid_at, UV.y));
    col = mix(col, col_bottom.rgb, smoothstep(mid_at, 1.0, UV.y));

    // warm light from above, gone by 120px
    float py = UV.y * panel_size.y;
    float glow = (1.0 - smoothstep(0.0, glow_px, py)) * glow_amt;
    col += glow_color.rgb * glow;

    // 1px white inset at top / 1px black inset at bottom (prototype's inset lines)
    float top1 = 1.0 - smoothstep(0.0, 1.5, py);
    col = mix(col, vec3(1.0), top1 * top_line);
    float bot1 = 1.0 - smoothstep(0.0, 1.5, panel_size.y - py);
    col = mix(col, vec3(0.0), bot1 * bottom_line);

    // single-colour border ring
    float outer = 1.0 - smoothstep(-aa, aa, d);
    float inner = 1.0 - smoothstep(-border_w - aa, -border_w + aa, d);
    float ring  = clamp(inner - outer, 0.0, 1.0);
    col = mix(col, border_col.rgb, ring * border_col.a);

    COLOR = vec4(col, inside);
}
";

    /// <summary>
    /// 建一个**跟着尺寸走**的着色器底板。
    /// 关键：Godot 4 的 canvas_item 的 fragment() **没有 SIZE 内建**（只在 vertex() 里有），
    /// 所以圆角 SDF 需要的尺寸必须由 C# 通过 uniform 传进去，并在尺寸变化时更新。
    /// </summary>
    public static ColorRect MakeBackdrop(float radius = 5f, float borderWidth = 1f)
    {
        var m = MakePanelMaterial(radius, borderWidth);
        var rect = new ColorRect
        {
            Name = "ShadedBackdrop",
            Color = Colors.White,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = m,
        };

        void Sync() => m.SetShaderParameter("panel_size", rect.Size);
        rect.Resized += Sync;
        Sync();
        return rect;
    }
    /// <summary>
    /// **控件渐变调制着色器** —— 保留 StyleBoxFlat 管状态（normal/hover/pressed），
    /// 在它的输出上叠一层垂直渐变 + 顶部高光。
    ///
    /// 为什么这样做：StyleBoxFlat 不支持渐变，但**状态切换**（悬停/按下）又只有它最方便。
    /// 把材质挂在 Control 上，`COLOR` 就是 stylebox 画出来的结果 —— 在它上面做渐变调制，
    /// 就能同时拿到"状态正确"和"CSS 级渐变" ✓
    ///
    /// 对应原型琴键：
    ///   background: linear-gradient(180deg, #fff 0%, key-1 7%, key-2 58%, key-3 100%)
    ///   box-shadow: inset 1px 0 0 rgba(255,255,255,.55)
    /// </summary>
    public const string ControlGradientSource = @"
shader_type canvas_item;
uniform float top_boost   = 1.20;
uniform float bottom_drop = 0.86;
uniform float sheen       = 0.30;   // top 2px highlight
uniform float sheen_h     = 0.05;
uniform float mid_at      = 0.58;   // where the mid tone sits

void fragment() {
    vec4 c = COLOR;
    float t = UV.y;
    float f = mix(top_boost, bottom_drop, smoothstep(0.0, mid_at, t));
    f = mix(f, bottom_drop, smoothstep(mid_at, 1.0, t));
    c.rgb *= f;
    float s = (1.0 - smoothstep(0.0, sheen_h, t)) * sheen;
    c.rgb = mix(c.rgb, vec3(1.0), s * c.a);
    COLOR = c;
}
";

    /// <summary>
    /// 给整棵 UI 树上的**交互控件**统一挂渐变材质（滑块 / 按钮 / 开关）。
    /// 已经自带材质的（比如琴键）跳过，避免覆盖。
    /// </summary>
    public static int ApplyToTree(Node root, int depth = 0)
    {
        if (depth > 14) return 0;
        int n = 0;
        foreach (var child in root.GetChildren())
        {
            if (child is Control ctl && ctl.Material == null)
            {
                if (ctl is HSlider or VSlider or Slider)
                {
                    ctl.Material = MakeControlGradient(1.18f, 0.84f, 0.18f);
                    n++;
                }
                else if (ctl is Button btn and not CheckButton)
                {
                    ctl.Material = MakeControlGradient(1.13f, 0.88f, 0.20f);
                    n++;
                }
                else if (ctl is CheckButton)
                {
                    ctl.Material = MakeControlGradient(1.10f, 0.92f, 0.12f);
                    n++;
                }
            }
            n += ApplyToTree(child, depth + 1);
        }
        return n;
    }
    /// <summary>
    /// **琴键专用 4 档渐变着色器** —— 原型 .wk 的
    ///   linear-gradient(180deg, #fff 0%, key-1 7%, key-2 58%, key-3 100%)
    /// 之前我用"乘法调制"近似，结果琴键偏灰 ✗ 这里用真正的 4 档色标 ✓
    /// </summary>
    public const string KeyGradientSource = @"
shader_type canvas_item;
uniform vec4 c0 : source_color = vec4(1,1,1,1);        // 0%   #fff
uniform vec4 c1 : source_color = vec4(0.98,0.95,0.88,1);// 7%   key-1
uniform vec4 c2 : source_color = vec4(0.93,0.86,0.75,1);// 58%  key-2
uniform vec4 c3 : source_color = vec4(0.84,0.75,0.61,1);// 100% key-3
uniform float sheen = 0.55;                             // 顶部 2px 高光
uniform float sheen_h = 0.045;

void fragment() {
    float t = UV.y;
    vec3 col = mix(c0.rgb, c1.rgb, smoothstep(0.0, 0.07, t));
    col = mix(col, c2.rgb, smoothstep(0.07, 0.58, t));
    col = mix(col, c3.rgb, smoothstep(0.58, 1.0, t));
    float s = (1.0 - smoothstep(0.0, sheen_h, t)) * sheen;
    col = mix(col, vec3(1.0), s);
    COLOR = vec4(col, 1.0);
}
";

    /// <summary>白键材质：4 档渐变，颜色取自 DesignTokens。</summary>
    public static ShaderMaterial MakeWhiteKeyMaterial()
    {
        var c = DesignTokens.C;
        var m = new ShaderMaterial { Shader = KeyShader() };
        m.SetShaderParameter("c0", new Color(1f, 1f, 1f));
        m.SetShaderParameter("c1", c.Key1);
        m.SetShaderParameter("c2", c.Key2);
        m.SetShaderParameter("c3", c.Key3);
        m.SetShaderParameter("sheen", 0.55f);
        return m;
    }

    private static Shader? _keyShader;
    private static Shader KeyShader() => _keyShader ??= new Shader { Code = KeyGradientSource };
    /// <summary>给一个 Control 挂上渐变调制材质（琴键/按钮/滑块轨道通用）。</summary>
    public static ShaderMaterial MakeControlGradient(float topBoost = 1.20f, float bottomDrop = 0.86f,
                                                     float sheen = 0.30f)
    {
        // ★ 共享同一个 Shader 实例：ShaderMaterial 各自持有 uniform，但 Shader 只需编译一次。
        //   之前每调用一次就 new Shader{} → 36 个控件 = 36 次着色器编译 ✗ 明显浪费。
        _controlGradientShader ??= new Shader { Code = ControlGradientSource };
        var m = new ShaderMaterial { Shader = _controlGradientShader };
        m.SetShaderParameter("top_boost", topBoost);
        m.SetShaderParameter("bottom_drop", bottomDrop);
        m.SetShaderParameter("sheen", sheen);
        return m;
    }
    /// <summary>按配色表建一个面板底板材质。</summary>
    public static ShaderMaterial MakePanelMaterial(float radius = 5f, float borderWidth = 1f)
    {
        var c = DesignTokens.C;
        var sh = new Shader { Code = Source };
        var m = new ShaderMaterial { Shader = sh };

        m.SetShaderParameter("col_top", c.PanelHi);
        m.SetShaderParameter("col_bottom", c.PanelLo);
        m.SetShaderParameter("border_top", new Color(c.Line2.R, c.Line2.G, c.Line2.B, 0.62f));
        m.SetShaderParameter("border_bot", new Color(c.GoldLo.R, c.GoldLo.G, c.GoldLo.B, 0.34f));
        m.SetShaderParameter("radius", radius);
        m.SetShaderParameter("border_w", borderWidth);
        m.SetShaderParameter("highlight", 0.055f);
        m.SetShaderParameter("inner_shade", 0.30f);
        return m;
    }
}
