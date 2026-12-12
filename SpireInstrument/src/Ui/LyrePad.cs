using System;
using System.Collections.Generic;
using Godot;
using SpireInstrument.Core;

namespace SpireInstrument.Ui;

/// <summary>琴盘上单个键的绘制状态（含悬停 / 按下 / 远端 / 跟弹提示）。</summary>
public enum LyreKeyState
{
    Idle,
    Hover,
    Down,
    Remote,
    HintNow,
    HintNext,
    Hit,
    Miss,
}

/// <summary>
/// **琴盘控件**（自绘）：3×5《光遇》/ 3×7《原神》两种布局，键位与音高全部来自
/// <see cref="LyreLayout"/>（**不在这里复制任何键位映射**）。
///
/// 为什么自绘而不是拼 15/21 个 Button：
///  * 琴盘要表达 5 种状态叠加（按下 / 悬停 / 远端演奏 / 跟弹当前 / 跟弹下一），
///    用 Button 的 4 个 stylebox 表达不了，只能靠 Modulate 硬凑（旧键盘就是这么干的）；
///  * 键位数量随时切换（15 ↔ 21），节点数少一半、切换不需要重建整棵子树；
///  * 状态是**数据**（HashSet），跟弹提示/远端高亮直接改数据 + QueueRedraw，
///    不需要去遍历、查找、修改一堆按钮节点。
///
/// 外观仍然遵循面板的配色令牌（<see cref="DesignTokens"/>），保持"尖塔暗木 + 鎏金"的氛围。
/// </summary>
public partial class LyrePad : Control
{
    private static UiColors C => DesignTokens.C;

    // ---- 布局 / 尺寸（由面板设置）----

    /// <summary>当前布局。</summary>
    public LyreKind Kind { get; private set; } = LyreKind.Sky15;

    /// <summary>布局最低那个 do 的音高（MIDI）。</summary>
    public int BaseMidi { get; private set; } = 60;

    /// <summary>键名字号（已含 UI 缩放）。</summary>
    public int KeyFont { get; set; } = 13;

    /// <summary>音名字号（已含 UI 缩放）。</summary>
    public int NoteFont { get; set; } = 11;

    /// <summary>键间距（已含 UI 缩放）。</summary>
    public float Gap { get; set; } = 6f;

    /// <summary>圆角半径（已含 UI 缩放）。</summary>
    public int Radius { get; set; } = 6;

    /// <summary>是否画第二行的音名（迷你档仍画，只是更小）。</summary>
    public bool ShowNoteName { get; set; } = true;

    // ---- 事件：鼠标与键盘最终都汇到面板的同一条 NoteOn/NoteOff 路径 ----

    public event Action<int>? SlotDown;      // 鼠标按下某个槽位
    public event Action<int>? SlotUp;        // 鼠标松开
    public event Action<int>? SlotHovered;   // 悬停变化（-1 = 离开琴盘）

    // ---- 状态 ----

    private readonly HashSet<int> _down = new();
    private readonly HashSet<int> _remote = new();
    private readonly Dictionary<int, double> _flashUntil = new();
    private readonly Dictionary<int, bool> _flashGood = new();
    private int _hintNow = -1;
    private int _hintNext = -1;
    private double _timeToHint = double.PositiveInfinity;
    private int _hover = -1;
    private int _mouseHeld = -1;

    private readonly Dictionary<LyreKeyState, StyleBoxFlat> _boxes = new();
    private int _boxRadius = -1;

    /// <summary>槽位总数（15 或 21）。</summary>
    public int SlotCount => LyreLayout.SlotCount(Kind);

    /// <summary>当前悬停槽位（-1 = 无）。</summary>
    public int HoverSlot => _hover;

    /// <summary>当前按下的槽位数（自检用）。</summary>
    public int DownCount => _down.Count;

    // A purely visual rebuild transfers the outstanding mouse release to the new pad.
    internal int MouseHeldSlot { get => _mouseHeld; set => _mouseHeld = value; }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseExited += OnMouseExited;
        FocusMode = FocusModeEnum.None;
    }

    /// <summary>换布局 / 换基准音高：清空所有瞬时状态，避免残留卡音或残留高亮。</summary>
    public void Configure(LyreKind kind, int baseMidi)
    {
        Kind = kind;
        BaseMidi = baseMidi;
        ClearAll();
    }

    /// <summary>清空全部瞬时状态（切布局 / 收起面板 / 失焦时调用）。</summary>
    public void ClearAll()
    {
        _down.Clear();
        _remote.Clear();
        _flashUntil.Clear();
        _flashGood.Clear();
        _hintNow = -1;
        _hintNext = -1;
        _timeToHint = double.PositiveInfinity;
        _hover = -1;
        _mouseHeld = -1;
        QueueRedraw();
    }

    /// <summary>某个槽位（行优先，0 = 屏幕左上）。</summary>
    public LyreSlot SlotAt(int index) => LyreLayout.Slot(Kind, index, BaseMidi);

    /// <summary>某个槽位的 MIDI（越界夹取）。</summary>
    public int MidiAt(int index) => LyreLayout.SlotToMidi(Kind, index, BaseMidi);

    // ---- 状态写入 ----

    /// <summary>本机按下 / 松开（键盘与鼠标共用）。</summary>
    public void SetDown(int slot, bool down)
    {
        if (slot < 0 || slot >= SlotCount) return;
        bool changed = down ? _down.Add(slot) : _down.Remove(slot);
        if (changed) QueueRedraw();
    }

    /// <summary>远端队友在这个键上演奏（高亮一会儿）。</summary>
    public void FlashRemote(int slot, double seconds = 0.22)
    {
        if (slot < 0 || slot >= SlotCount) return;
        _remote.Add(slot);
        QueueRedraw();

        var tree = GetTree();
        if (tree == null) return;
        var timer = tree.CreateTimer(seconds);
        if (timer == null) return;
        timer.Timeout += () =>
        {
            _remote.Remove(slot);
            if (GodotObject.IsInstanceValid(this)) QueueRedraw();
        };
    }

    /// <summary>跟弹提示：当前该按的键 + 下一个键（-1 = 无）。</summary>
    public void SetHints(int nowSlot, int nextSlot)
    {
        if (_hintNow == nowSlot && _hintNext == nextSlot && !double.IsFinite(_timeToHint)) return;
        _hintNow = nowSlot;
        _hintNext = nextSlot;
        _timeToHint = double.PositiveInfinity;
        QueueRedraw();
    }

    public void SetTimedHints(int nowSlot, int nextSlot, double secondsUntil)
    {
        _hintNow = nowSlot; _hintNext = nextSlot; _timeToHint = secondsUntil;
        QueueRedraw();
    }

    /// <summary>跟弹判定反馈：按中（绿）/ 失手（红）。</summary>
    public void FlashJudge(int slot, bool good, double seconds = 0.28)
    {
        if (slot < 0 || slot >= SlotCount) return;
        _flashUntil[slot] = NowSeconds() + seconds;
        _flashGood[slot] = good;
        QueueRedraw();
    }

    // ---- 命中测试 ----

    /// <summary>槽位矩形（绘制与命中测试共用同一套几何）。</summary>
    public Rect2 SlotRect(int index)
    {
        int cols = LyreLayout.Cols(Kind);
        int rows = LyreLayout.Rows(Kind);
        if (index < 0 || index >= cols * rows) return new Rect2();

        int row = index / cols;
        int col = index % cols;

        float gap = Gap;
        float cw = Mathf.Max(8f, (Size.X - gap * (cols - 1)) / cols);
        float rh = Mathf.Max(8f, (Size.Y - gap * (rows - 1)) / rows);
        return new Rect2(col * (cw + gap), row * (rh + gap), cw, rh);
    }

    /// <summary>坐标 → 槽位（-1 = 不在任何键上）。</summary>
    public int SlotAtPoint(Vector2 p)
    {
        for (int i = 0; i < SlotCount; i++)
            if (SlotRect(i).HasPoint(p)) return i;
        return -1;
    }

    // ---- 输入 ----

    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseMotion motion:
            {
                int s = SlotAtPoint(motion.Position);
                if (s != _hover)
                {
                    _hover = s;
                    SlotHovered?.Invoke(s);
                    QueueRedraw();
                }
                break;
            }
            case InputEventMouseButton mb when mb.ButtonIndex == MouseButton.Left:
            {
                int s = SlotAtPoint(mb.Position);
                if (mb.Pressed)
                {
                    if (s < 0) return;
                    _mouseHeld = s;     // 记住"按下的那个键"，松开时按它收尾（拖出去松开也不会卡音）
                    SlotDown?.Invoke(s);
                }
                else
                {
                    // _Input 可能已在 GUI 分发前处理了同一次释放，避免误松开别的键。
                    if (_mouseHeld < 0) return;
                    s = _mouseHeld;
                    _mouseHeld = -1;
                    SlotUp?.Invoke(s);
                }
                AcceptEvent();
                break;
            }
        }
    }

    /// <summary>
    /// 鼠标在琴盘外松开（或输入被别的控件吃掉）时兜底收尾。
    /// 没有这一步，拖出琴盘再松手会残留按下状态 → 卡音。
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (_mouseHeld < 0) return;
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && !mb.Pressed)
        {
            int s = _mouseHeld;
            _mouseHeld = -1;
            SlotUp?.Invoke(s);
        }
    }

    private void OnMouseExited()
    {
        if (_hover == -1) return;
        _hover = -1;
        SlotHovered?.Invoke(-1);
        QueueRedraw();
    }

    /// <summary>仅在跟弹提示或判定动画期间逐帧重绘；空闲琴盘由状态变化触发重绘。</summary>
    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        if (!double.IsFinite(_timeToHint) && _flashUntil.Count == 0) return;
        if (_flashUntil.Count > 0)
        {
            double now = NowSeconds();
            foreach (int slot in new List<int>(_flashUntil.Keys))
            {
                if (_flashUntil[slot] > now) continue;
                _flashUntil.Remove(slot);
                _flashGood.Remove(slot);
            }
        }
        QueueRedraw();
    }

    // ---- 绘制 ----

    public override void _Draw()
    {
        if (Size.X < 12f || Size.Y < 12f) return;

        var font = GetThemeDefaultFont();
        int textFont = GetThemeDefaultFontSize();

        for (int i = 0; i < SlotCount; i++)
        {
            var cell = SlotRect(i);
            var rect = KeycapRect(cell);
            var state = StateOf(i);
            if (Kind == LyreKind.Genshin21)
            {
                // 原神布局用七列圆形音符；整格仍是热区，鼠标命中保持宽松。
                var box = Box(state);
                float radius = Mathf.Min(rect.Size.X, rect.Size.Y) * 0.5f;
                DrawCircle(rect.GetCenter(), radius + 2f, box.BorderColor, true, -1, true);
                DrawCircle(rect.GetCenter(), radius, box.BgColor, true, -1, true);
            }
            else
            {
                // 光遇布局用留白更大的圆角琴键，便于一眼识别三行五列。
                DrawStyleBox(Box(state), rect);
            }
            DrawPulse(i, rect, state);
            if (font != null) DrawLabels(i, rect, font, textFont, state);
        }
    }

    private Rect2 KeycapRect(Rect2 cell)
    {
        float h = Mathf.Max(18f, cell.Size.Y - Gap * 1.4f);
        float w = Kind == LyreKind.Genshin21
            ? Mathf.Min(cell.Size.X - Gap, h)
            : Mathf.Min(cell.Size.X - Gap, h * 1.75f);
        var size = new Vector2(Mathf.Max(18f, w), h);
        return new Rect2(cell.GetCenter() - size * 0.5f, size);
    }

    /// <summary>当前状态（状态优先级 = 绘制优先级）。</summary>
    public LyreKeyState StateOf(int index)
    {
        if (_down.Contains(index)) return LyreKeyState.Down;
        if (_hintNow == index) return LyreKeyState.HintNow;
        if (_flashUntil.TryGetValue(index, out double until) && NowSeconds() < until)
            return (_flashGood.TryGetValue(index, out bool good) && good) ? LyreKeyState.Hit : LyreKeyState.Miss;
        if (_remote.Contains(index)) return LyreKeyState.Remote;
        if (_hintNext == index) return LyreKeyState.HintNext;
        if (_hover == index) return LyreKeyState.Hover;
        return LyreKeyState.Idle;
    }

    private static double NowSeconds() => Time.GetTicksMsec() / 1000.0;

    private void DrawLabels(int index, Rect2 rect, Font font, int defaultFont, LyreKeyState state)
    {
        var slot = SlotAt(index);
        float kf = Mathf.Max(9f, KeyFont);
        float nf = Mathf.Max(8f, NoteFont);

        bool lit = state == LyreKeyState.Down;
        Color keyColor = lit ? new Color(0.16f, 0.12f, 0.03f)
                             : state is LyreKeyState.HintNow ? C.GoldHi
                             : state is LyreKeyState.Remote ? new Color(0.80f, 0.90f, 1.0f)
                             : C.Ink;
        Color noteColor = lit ? new Color(0.24f, 0.18f, 0.05f)
                              : state is LyreKeyState.HintNow ? C.Gold
                              : C.InkDim;

        if (kf < 9f) kf = Mathf.Max(9f, defaultFont * 0.7f);
        var center = rect.Position + rect.Size * 0.5f;
        float y = ShowNoteName ? center.Y - kf * 0.15f : center.Y + kf * 0.35f;

        DrawString(font, new Vector2(rect.Position.X, y), slot.Key, HorizontalAlignment.Center,
                   rect.Size.X, (int)kf, keyColor);

        if (!ShowNoteName) return;
        // 音名（唱名）+ 简谱/光遇记法（简谱带上/下标，光遇是 A1/B3 这种）
        string note = slot.Label;
        DrawString(font, new Vector2(rect.Position.X, y + nf * 1.5f), note, HorizontalAlignment.Center,
                   rect.Size.X, (int)nf, noteColor);
    }

    /// <summary>跟弹提示的呼吸光晕：当前键实心外扩 + 亮边，下一键细边（自绘，不依赖材质）。</summary>
    private void DrawPulse(int index, Rect2 rect, LyreKeyState state)
    {
        if (state == LyreKeyState.HintNow)
        {
            float approach = double.IsFinite(_timeToHint) ? Mathf.Clamp((float)(_timeToHint / 1.4), 0, 1) : 0;
            float expansion = 2f + approach * Mathf.Min(rect.Size.X, rect.Size.Y) * 0.35f;
            var glow = new Color(C.GoldHi.R, C.GoldHi.G, C.GoldHi.B, 0.9f - 0.4f * approach);
            if (!double.IsFinite(_timeToHint)) return;
            if (Kind == LyreKind.Genshin21)
                DrawArc(rect.GetCenter(), rect.Size.X * 0.5f + expansion, 0f, Mathf.Tau, 48, glow, 2f, true);
            else
                DrawRect(rect.Grow(expansion), glow, false, 2f);
            // 目标键上方的小落点标记（对齐音游"落点"的直觉）
            var c = rect.Position + new Vector2(rect.Size.X * 0.5f, -1f);
            DrawCircle(c, _timeToHint <= 0.10 ? 3.5f : 2.0f, C.GoldHi);
        }
        else if (state == LyreKeyState.HintNext)
        {
            var edge = new Color(C.Gold.R, C.Gold.G, C.Gold.B, 0.55f);
            if (Kind == LyreKind.Genshin21)
                DrawArc(rect.GetCenter(), rect.Size.X * 0.5f + 2f, 0f, Mathf.Tau, 48, edge, 1f, true);
            else
                DrawRect(rect.Grow(1f), edge, false, 1f);
        }
    }

    // ---- 样式表（缓存；配色/圆角变化时重建）----

    private StyleBoxFlat Box(LyreKeyState state)
    {
        if (_boxRadius != Radius)
        {
            _boxes.Clear();
            _boxRadius = Radius;
        }
        if (_boxes.TryGetValue(state, out var cached)) return cached;

        var box = new StyleBoxFlat();
        box.SetCornerRadiusAll(Mathf.Max(10, Radius * 2));
        box.SetBorderWidthAll(1);
        box.ContentMarginLeft = 0;
        box.ContentMarginRight = 0;
        box.ContentMarginTop = 0;
        box.ContentMarginBottom = 0;

        switch (state)
        {
            case LyreKeyState.Down:
                box.BgColor = C.Gold;
                box.BorderColor = C.GoldHi;
                box.SetBorderWidthAll(2);
                break;
            case LyreKeyState.Hover:
                box.BgColor = Mix(C.PanelHi, C.Gold, 0.16f);
                box.BorderColor = C.Line2;
                break;
            case LyreKeyState.Remote:
                box.BgColor = Mix(C.PanelHi, new Color(0.62f, 0.80f, 1.0f), 0.42f);
                box.BorderColor = new Color(0.78f, 0.90f, 1.0f, 0.85f);
                box.SetBorderWidthAll(2);
                break;
            case LyreKeyState.HintNow:
                box.BgColor = Mix(C.PanelHi, C.Gold, 0.34f);
                box.BorderColor = C.GoldHi;
                box.SetBorderWidthAll(2);
                break;
            case LyreKeyState.HintNext:
                box.BgColor = Mix(C.PanelHi, C.Gold, 0.14f);
                box.BorderColor = new Color(C.Gold.R, C.Gold.G, C.Gold.B, 0.70f);
                break;
            case LyreKeyState.Hit:
                box.BgColor = Mix(C.PanelHi, new Color(0.45f, 0.85f, 0.55f), 0.40f);
                box.BorderColor = new Color(0.65f, 0.95f, 0.72f, 0.95f);
                box.SetBorderWidthAll(2);
                break;
            case LyreKeyState.Miss:
                box.BgColor = Mix(C.PanelHi, new Color(0.85f, 0.35f, 0.30f), 0.40f);
                box.BorderColor = new Color(0.95f, 0.60f, 0.55f, 0.95f);
                box.SetBorderWidthAll(2);
                break;
            default:
                // 空闲键：比面板底稍亮一点点，靠金线勾出格子（羊皮纸 + 黄铜的观感）
                box.BgColor = Mix(C.PanelHi, C.PanelLo, 0.25f);
                box.BorderColor = new Color(C.Line2.R, C.Line2.G, C.Line2.B, 0.55f);
                break;
        }

        _boxes[state] = box;
        return box;
    }

    private static Color Mix(Color a, Color b, float t) => a.Lerp(b, t);
}
