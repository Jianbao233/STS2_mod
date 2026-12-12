using System;
using System.Collections.Generic;
using SpireInstrument.Songs;

namespace SpireInstrument.Core;

/// <summary>首次体验的三种动作。</summary>
public enum QuickStartAction
{
    /// <summary>自由演奏 —— 随便按。门槛最低的"我弹出声了"。</summary>
    Free,

    /// <summary>跟弹引导 —— 照下落的方块按，漏按由辅助补音兜底。</summary>
    Guided,

    /// <summary>听示范 —— 一键自动演奏。**零输入也能成功**，所以是首次进入的首选。</summary>
    Demo,
}

/// <summary>
/// 一张"第一分钟"卡片：告诉玩家**现在点哪里、会发生什么、要花多久**。
/// 纯数据，不含任何 UI 引用（面板只负责画）。
/// </summary>
public sealed class QuickStartCard
{
    /// <summary>这张卡片对应的动作。</summary>
    public QuickStartAction Action { get; init; }

    /// <summary>曲目 id（<see cref="SongLibrary"/> 里的真实 id）；自由演奏没有曲目，为空串。</summary>
    public string SongId { get; init; } = "";

    /// <summary>标题（写成 <see cref="Strings"/> 表的 key，英文由 <see cref="Strings.Tr"/> 查表）。</summary>
    public string Title { get; init; } = "";

    /// <summary>一句说明（同上，是 Strings 表的 key）。</summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// 预计秒数。**从曲目数据算出来，不写死常量** —— 改 BPM 后卡片自动跟着变。
    /// 自由演奏没有曲目，固定为 0。
    /// </summary>
    public double EstimatedSeconds { get; init; }

    /// <summary>布局建议：已归一化的布局 id（<see cref="QuickStartFlow.LayoutSky15"/> / <see cref="QuickStartFlow.LayoutGenshin21"/>）。</summary>
    public string LayoutHint { get; init; } = QuickStartFlow.LayoutSky15;

    /// <summary>这张卡片是否会播/弹某首曲子。</summary>
    public bool HasSong => !string.IsNullOrEmpty(SongId);

    public override string ToString() =>
        $"{Action}({(HasSong ? SongId : "no song")}) {Title} ~{EstimatedSeconds:F1}s @{LayoutHint}";
}

/// <summary>
/// 快速开始的进度状态。**不可变**：每个 Mark* 都返回一份新状态，原对象永远不变。
///
/// 三个标记都是**单调置位**（只置 true，永不清回 false），且 <c>MarkFirstNote</c> / <c>MarkCompleted</c>
/// 会自动补上前置标记 —— 于是迁移**幂等且与顺序无关**：
/// <c>MarkFirstNote().MarkWelcomeSeen()</c> 与 <c>MarkWelcomeSeen().MarkFirstNote()</c> 结果完全相同，
/// 上层不必记录玩家到底走了哪条路径，也不会出现"漏弹一次首音就永远卡在欢迎页"的脏状态。
///
/// 用 <c>record</c> 是为了让"幂等"可以用值相等断言（<c>==</c>），也便于落进存档后往返比较。
/// </summary>
public sealed record QuickStartState
{
    /// <summary>欢迎/引导文案是否出现过（玩家见过面板就置位）。</summary>
    public bool SeenWelcome { get; init; }

    /// <summary>是否在面板上真的弹出过第一个音。</summary>
    public bool FirstNotePlayed { get; init; }

    /// <summary>是否走完整个快速开始（听到示范 / 跟弹完成 / 明确选了自由弹都算）。</summary>
    public bool CompletedQuickStart { get; init; }

    /// <summary>标记"欢迎已看过"。</summary>
    public QuickStartState MarkWelcomeSeen() => this with { SeenWelcome = true };

    /// <summary>标记"弹出过第一个音"。**同时补上 SeenWelcome**（不可能没看到面板就弹）。</summary>
    public QuickStartState MarkFirstNote() => this with { FirstNotePlayed = true, SeenWelcome = true };

    /// <summary>标记"快速开始走完了"。**同时补上两个前置标记**。</summary>
    public QuickStartState MarkCompleted() => this with
    {
        CompletedQuickStart = true,
        FirstNotePlayed = true,
        SeenWelcome = true,
    };
}

/// <summary>
/// 「第一分钟成功」的快速开始领域模型（**纯逻辑，不引用 Godot / 游戏 API**，可离线自检）。
///
/// 为什么单独一层：新手第一次打开面板面对 15/21 个键、十几首曲目和三种模式，
/// 最常见的结局是"不知道先干什么"就关掉。这里把"第一次该点哪里"收敛成
/// **一组卡片 + 一个推荐动作**，判定全在纯函数里，于是"第一分钟体验"能离线断言，
/// 不必靠游戏内截图判断。
///
/// 三条硬约定（改这里之前先看）：
/// 1. <see cref="QuickStartCard.SongId"/> 必须是 <see cref="SongLibrary"/> 里**真实存在**的 id，
///    且该曲目必须标注公有领域（工坊版权红线，见 SongLibrary 的头注释）—— 自检逐条核对；
/// 2. 预计秒数从曲目记谱算（<see cref="SongSeconds"/>），不写死常量，
///    避免"卡片说 13 秒、实际弹 40 秒"这种漂移；
/// 3. 卡片文案写成 <see cref="Strings"/> 表的 key（中文原文），英文由 <c>Strings.Tr</c> 查表，
///    与面板其余文案同一套本地化机制。
/// </summary>
public static class QuickStartFlow
{
    /// <summary>光遇 15 键布局 id（与 <see cref="SpireInstrumentSettings.Layout"/> 同值）。</summary>
    public const string LayoutSky15 = "Sky15";

    /// <summary>原神 21 键布局 id（与 <see cref="SpireInstrumentSettings.Layout"/> 同值）。</summary>
    public const string LayoutGenshin21 = "Genshin21";

    /// <summary>
    /// 听示范用的曲目：<c>ode</c>《欢乐颂》(112 BPM, 32 拍 ≈ 17.7s)。
    /// 选它的理由：旋律几乎人人认识（"听出来了"比"好听"更有正反馈），公有领域，且短到不用等。
    /// </summary>
    public const string DemoSongId = "ode";

    /// <summary>
    /// 跟弹用的曲目：<c>scale</c>《音阶练习（五声）》(100 BPM, 20 拍 ≈ 12.6s)。
    /// 选它的理由：本来就是为默认五声吸附写的练习句，音符全在 C4–C5（两套琴盘都不用来回移八度），
    /// 且是全库最短的一首 —— 新手 10 秒内能弹完，不会中途放弃。
    /// </summary>
    public const string GuidedSongId = "scale";

    // 卡片文案 = Strings 表 key。注意：新增/改这里的字面量后，必须在 Strings.cs 补对应英文，
    // 否则英文玩家会看到中文（离线自检 [F] 组会把这条钉住）。
    /// <summary>自由演奏卡片标题（Strings key）。</summary>
    public const string FreeTitle = "自由弹：随便按";
    /// <summary>自由演奏卡片说明（Strings key）。</summary>
    public const string FreeDescription = "五声音阶：怎么按都不会难听";

    /// <summary>跟弹卡片标题（Strings key）。</summary>
    public const string GuidedTitle = "跟弹引导";
    /// <summary>跟弹卡片说明（Strings key）。</summary>
    public const string GuidedDescription = "跟弹引导：照着下落的方块按键，漏按会由辅助补音兜底";

    /// <summary>听示范卡片标题（Strings key）。</summary>
    public const string DemoTitle = "听示范";
    /// <summary>听示范卡片说明（Strings key）。</summary>
    public const string DemoDescription = "听示范：点 ▶ 就自动弹给你听，一句都不用按";

    // 曲目时长只算一次（FromDefinition 会展开整段记谱，卡片是热路径上的常驻 UI 数据）。
    private static readonly double DemoSongSeconds = SongSeconds(DemoSongId);
    private static readonly double GuidedSongSeconds = SongSeconds(GuidedSongId);

    /// <summary>
    /// 把布局 id 归一：空 / 空白 / 无法识别的值**一律回退光遇 15 键**（与
    /// <see cref="SpireInstrumentSettings.Normalize"/> 的兜底一致，但不区分大小写，容忍手改存档与旧设置）。
    /// </summary>
    public static string NormalizeLayout(string? layout)
    {
        if (string.IsNullOrWhiteSpace(layout)) return LayoutSky15;
        string s = layout.Trim();
        return string.Equals(s, LayoutGenshin21, StringComparison.OrdinalIgnoreCase) ? LayoutGenshin21 : LayoutSky15;
    }

    /// <summary>
    /// 曲目的真实时长（秒）：从 <see cref="SongLibrary"/> 的记谱展开后取 <see cref="Song.Duration"/>。
    /// 曲目被删/改 id 时返回 0，调用方与自检都能立刻看出问题，而不是拿到一个假的固定值。
    /// </summary>
    public static double SongSeconds(string songId)
    {
        if (string.IsNullOrWhiteSpace(songId)) return 0;
        var def = SongLibrary.Get(songId);
        if (def == null) return 0;
        return SongBuilder.FromDefinition(def, withAccompaniment: false).Duration;
    }

    /// <summary>按动作造一张卡片；<paramref name="layout"/> 非法时按 <see cref="NormalizeLayout"/> 回退。</summary>
    public static QuickStartCard MakeCard(QuickStartAction action, string? layout)
    {
        string hint = NormalizeLayout(layout);
        switch (action)
        {
            case QuickStartAction.Demo:
                return new QuickStartCard
                {
                    Action = QuickStartAction.Demo,
                    SongId = DemoSongId,
                    Title = DemoTitle,
                    Description = DemoDescription,
                    EstimatedSeconds = DemoSongSeconds,
                    LayoutHint = hint,
                };

            case QuickStartAction.Guided:
                return new QuickStartCard
                {
                    Action = QuickStartAction.Guided,
                    SongId = GuidedSongId,
                    Title = GuidedTitle,
                    Description = GuidedDescription,
                    EstimatedSeconds = GuidedSongSeconds,
                    LayoutHint = hint,
                };

            // 自由演奏（以及任何非法枚举值）都落到这条路：永远有一张能点的卡片，界面不会空着。
            default:
                return new QuickStartCard
                {
                    Action = QuickStartAction.Free,
                    SongId = "",
                    Title = FreeTitle,
                    Description = FreeDescription,
                    EstimatedSeconds = 0,
                    LayoutHint = hint,
                };
        }
    }

    /// <summary>
    /// 取本次要展示的卡片（每次都返回同一批三张，只是顺序不同）。
    ///
    /// 首次进入把"听示范"放最前 —— 新手不用先搞懂键位就能听到琴声，
    /// 这是"第一分钟成功"的最小闭环；老玩家不该被再教一遍，自由弹直接给到手上。
    /// </summary>
    public static IReadOnlyList<QuickStartCard> GetCards(bool isFirstRun, string? layout)
    {
        var free = MakeCard(QuickStartAction.Free, layout);
        var guided = MakeCard(QuickStartAction.Guided, layout);
        var demo = MakeCard(QuickStartAction.Demo, layout);

        if (isFirstRun) return new[] { demo, guided, free };
        return new[] { free, guided, demo };
    }

    /// <summary>
    /// 当前该推荐哪一步（用于高亮 / 默认焦点）。
    ///
    /// 看完就一路往上抬，不会退回去：
    /// 全新 → 听示范（零输入也能成功）；听过/已出声但没走完 → 跟弹（把"成功"变成"我弹对了"）；
    /// 走完了 → 自由弹（引导退场，别再挡着玩）。
    /// </summary>
    public static QuickStartAction RecommendedAction(QuickStartState? state)
    {
        if (state == null) return QuickStartAction.Demo;
        if (state.CompletedQuickStart) return QuickStartAction.Free;
        if (state.FirstNotePlayed) return QuickStartAction.Guided;
        return QuickStartAction.Demo;
    }

    /// <summary>
    /// 推荐的那张卡片（界面拿来高亮/自动聚焦）。卡片集合里必然含三种动作，
    /// 所以永远能取到 —— 取不到时退回一张合法的自由演奏卡片，绝不返回 null。
    /// </summary>
    public static QuickStartCard RecommendedCard(bool isFirstRun, string? layout, QuickStartState? state)
    {
        var action = RecommendedAction(state);
        foreach (var card in GetCards(isFirstRun, layout))
            if (card.Action == action) return card;
        return MakeCard(action, layout);
    }
}
