using System;
using System.Collections.Generic;
using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Tests;

/// <summary>
/// [F] 快速开始（「第一分钟成功」）领域模型的离线断言。
///
/// 为什么值得单独一组：这一层决定"新手第一次打开面板先看到什么、点什么"，
/// 出错的形态往往不是崩，而是**安静地退化**——推荐动作永远停在听示范、
/// 卡片指向一首被删掉的曲目、布局回退后卡片还在推荐 21 键。这些都不会抛异常，
/// 只能靠断言钉住，所以全部走 <c>Check</c> 计入最终 PASS/FAIL。
///
/// 断言分组与任务要求一一对应：
/// F1 首次推荐 / F2 非首次推荐 / F3 非法布局回退 / F4 卡片曲目真实存在 /
/// F5 卡片时长范围（含一首 10–20 秒短旋律）/ F6 状态转换幂等 / F7 三种动作都有可用卡片 /
/// F8 卡片文案有英文（工坊英文玩家不该看到中文）。
/// </summary>
public static class QuickStartFlowAssertions
{
    /// <summary>任务约定的"短旋律"窗口（秒）：第一分钟里能完整弹完。</summary>
    private const double ShortMinSeconds = 10.0;

    /// <summary>同上，上界。</summary>
    private const double ShortMaxSeconds = 20.0;

    /// <summary>
    /// 跑完全部 [F] 断言。<paramref name="check"/> 即 Program.Check，直接计入总 PASS/FAIL 计数。
    /// </summary>
    public static void Run(Action<bool, string> check)
    {
        // ── F1 首次推荐 ────────────────────────────────────────────────
        var fresh = new QuickStartState();
        check(!fresh.SeenWelcome && !fresh.FirstNotePlayed && !fresh.CompletedQuickStart,
            "[F1] 全新状态三个标记都应为 false");
        check(QuickStartFlow.RecommendedAction(null) == QuickStartAction.Demo,
            "[F1] 没有状态（等同首次）时应推荐听示范");
        check(QuickStartFlow.RecommendedAction(fresh) == QuickStartAction.Demo,
            "[F1] 全新状态应推荐听示范（零输入也能成功）");

        var firstCards = QuickStartFlow.GetCards(isFirstRun: true, layout: QuickStartFlow.LayoutSky15);
        check(firstCards.Count == 3, $"[F1] 首次应给出 3 张卡片，实际 {firstCards.Count}");
        check(firstCards[0].Action == QuickStartAction.Demo,
            "[F1] 首次卡片顺序应把听示范放最前");
        check(firstCards[1].Action == QuickStartAction.Guided,
            "[F1] 首次第二张应为跟弹引导");
        check(firstCards[2].Action == QuickStartAction.Free,
            "[F1] 首次第三张应为自由弹");

        // ── F2 非首次推荐 ──────────────────────────────────────────────
        var done = fresh.MarkCompleted();
        check(QuickStartFlow.RecommendedAction(done) == QuickStartAction.Free,
            "[F2] 走完快速开始后应推荐自由弹（引导退场）");
        var sawNote = fresh.MarkFirstNote();
        check(QuickStartFlow.RecommendedAction(sawNote) == QuickStartAction.Guided,
            "[F2] 只弹过首音、没走完时应推荐跟弹引导");
        check(QuickStartFlow.RecommendedAction(fresh.MarkWelcomeSeen()) == QuickStartAction.Demo,
            "[F2] 只看了欢迎页仍应推荐听示范（还没听过声音）");

        var repeatCards = QuickStartFlow.GetCards(isFirstRun: false, layout: QuickStartFlow.LayoutSky15);
        check(repeatCards.Count == 3, $"[F2] 非首次应给出 3 张卡片，实际 {repeatCards.Count}");
        check(repeatCards[0].Action == QuickStartAction.Free,
            "[F2] 非首次卡片顺序应把自由弹放最前");
        check(repeatCards[2].Action == QuickStartAction.Demo,
            "[F2] 非首次听示范应退到最后");

        // 推荐卡片必须与推荐动作一致（界面高亮和文案不能各说各话）。
        foreach (var state in new[] { fresh, sawNote, done })
        {
            var card = QuickStartFlow.RecommendedCard(isFirstRun: false, layout: QuickStartFlow.LayoutSky15, state);
            check(card != null && card.Action == QuickStartFlow.RecommendedAction(state),
                $"[F2] RecommendedCard 应与 RecommendedAction 一致（状态 {QuickStartFlow.RecommendedAction(state)}）");
        }

        // ── F3 非法布局回退 Sky15 ─────────────────────────────────────
        var badLayouts = new string?[] { null, "", "   ", "Bogus", "Genshin 21", "sky16", "0" };
        foreach (var bad in badLayouts)
        {
            string label = bad == null ? "null" : $"\"{bad}\"";
            var cards = QuickStartFlow.GetCards(true, bad);
            check(cards.Count == 3, $"[F3] 非法布局 {label} 仍应给出 3 张卡片");
            bool allSky = true;
            foreach (var card in cards)
                if (card.LayoutHint != QuickStartFlow.LayoutSky15) allSky = false;
            check(allSky, $"[F3] 非法布局 {label} 的所有卡片都应回退 Sky15");
        }

        check(QuickStartFlow.NormalizeLayout(null) == QuickStartFlow.LayoutSky15,
            "[F3] NormalizeLayout(null) 应回退 Sky15");
        check(QuickStartFlow.NormalizeLayout("  Genshin21 ") == QuickStartFlow.LayoutGenshin21,
            "[F3] NormalizeLayout 应去空白且大小写不敏感");

        var genshinCards = QuickStartFlow.GetCards(true, QuickStartFlow.LayoutGenshin21);
        bool all21 = true;
        foreach (var card in genshinCards)
            if (card.LayoutHint != QuickStartFlow.LayoutGenshin21) all21 = false;
        check(all21, "[F3] 合法布局 Genshin21 的卡片应保留 21 键建议");

        // 回退不只是标签对：卡片内容必须和显式传 Sky15 完全一致。
        var fallback = QuickStartFlow.GetCards(true, "Bogus");
        bool sameAsSky = true;
        for (int i = 0; i < fallback.Count; i++)
        {
            if (fallback[i].Action != firstCards[i].Action) sameAsSky = false;
            if (fallback[i].SongId != firstCards[i].SongId) sameAsSky = false;
            if (Math.Abs(fallback[i].EstimatedSeconds - firstCards[i].EstimatedSeconds) > 1e-9) sameAsSky = false;
        }
        check(sameAsSky, "[F3] 非法布局回退后的卡片应与显式 Sky15 完全一致");

        // ── F4 卡片曲目真实存在 ────────────────────────────────────────
        foreach (var card in firstCards)
        {
            check(!string.IsNullOrWhiteSpace(card.Title),
                $"[F4] {card.Action} 卡片标题不应为空");
            check(!string.IsNullOrWhiteSpace(card.Description),
                $"[F4] {card.Action} 卡片说明不应为空");

            if (!card.HasSong)
            {
                check(card.Action == QuickStartAction.Free,
                    $"[F4] 只有自由弹可以不带曲目，实际 {card.Action} 没曲目");
                check(card.EstimatedSeconds == 0,
                    $"[F4] 不带曲目的卡片预计秒数应为 0，实际 {card.EstimatedSeconds}");
                continue;
            }

            var def = SongLibrary.Get(card.SongId);
            check(def != null, $"[F4] 卡片 {card.Action} 的曲目 id \"{card.SongId}\" 必须存在于 SongLibrary");
            if (def == null) continue;

            check(def.PublicDomain,
                $"[F4] 卡片曲目 \"{card.SongId}\" 必须标注公有领域（工坊版权红线）");
            check(!string.IsNullOrWhiteSpace(def.Credit),
                $"[F4] 卡片曲目 \"{card.SongId}\" 应带 Credit 出处");

            // 预计秒数必须来自曲目数据本身，不能是写死的常量（改 BPM 后卡片要跟着变）。
            double real = SongBuilder.FromDefinition(def, withAccompaniment: false).Duration;
            check(Math.Abs(card.EstimatedSeconds - real) < 1e-6,
                $"[F4] {card.Action} 卡片预计秒数应等于曲目真实时长：卡片 {card.EstimatedSeconds:F2} / 曲目 {real:F2}");
            check(real > 0, $"[F4] 曲目 \"{card.SongId}\" 时长应大于 0");
        }

        // 曲目被删/改 id 时 SongSeconds 应返回 0，而不是伪造一个值。
        check(QuickStartFlow.SongSeconds("__no_such_song__") == 0,
            "[F4] 不存在的曲目 SongSeconds 应返回 0");

        // ── F5 卡片时长范围（至少一首 10–20 秒短旋律）────────────────
        bool anyShort = false;
        foreach (var card in firstCards)
            if (card.HasSong && card.EstimatedSeconds >= ShortMinSeconds && card.EstimatedSeconds <= ShortMaxSeconds)
                anyShort = true;
        check(anyShort, $"[F5] 卡片里必须有一首 {ShortMinSeconds:F0}–{ShortMaxSeconds:F0} 秒能弹完的短旋律");

        double demoSeconds = QuickStartFlow.SongSeconds(QuickStartFlow.DemoSongId);
        check(demoSeconds >= ShortMinSeconds && demoSeconds <= ShortMaxSeconds,
            $"[F5] 听示范曲目 \"{QuickStartFlow.DemoSongId}\" 应在 {ShortMinSeconds:F0}–{ShortMaxSeconds:F0} 秒内，实际 {demoSeconds:F2}");
        double guidedSeconds = QuickStartFlow.SongSeconds(QuickStartFlow.GuidedSongId);
        check(guidedSeconds >= ShortMinSeconds && guidedSeconds <= ShortMaxSeconds,
            $"[F5] 跟弹曲目 \"{QuickStartFlow.GuidedSongId}\" 应在 {ShortMinSeconds:F0}–{ShortMaxSeconds:F0} 秒内，实际 {guidedSeconds:F2}");
        check(guidedSeconds > 0 && demoSeconds > 0,
            "[F5] 两张带曲的卡片都应有时长");

        // ── F6 状态转换幂等 / 单调 / 顺序无关 ─────────────────────────
        var seenOnly = fresh.MarkWelcomeSeen();
        check(seenOnly.SeenWelcome && !seenOnly.FirstNotePlayed && !seenOnly.CompletedQuickStart,
            "[F6] MarkWelcomeSeen 只能置 SeenWelcome");
        check(!fresh.SeenWelcome, "[F6] 状态不可变：原对象不应被 MarkWelcomeSeen 改动");
        check(seenOnly.MarkWelcomeSeen() == seenOnly, "[F6] 重复 MarkWelcomeSeen 应幂等");

        var noteOnly = fresh.MarkFirstNote();
        check(noteOnly.FirstNotePlayed, "[F6] MarkFirstNote 应置 FirstNotePlayed");
        check(noteOnly.SeenWelcome, "[F6] MarkFirstNote 应同时置 SeenWelcome（不可能没看面板就弹）");
        check(!noteOnly.CompletedQuickStart, "[F6] MarkFirstNote 不应顺手置 CompletedQuickStart");
        check(noteOnly.MarkFirstNote() == noteOnly, "[F6] 重复 MarkFirstNote 应幂等");

        var finished = noteOnly.MarkCompleted();
        check(finished.CompletedQuickStart && finished.FirstNotePlayed && finished.SeenWelcome,
            "[F6] MarkCompleted 应补齐 FirstNotePlayed 与 SeenWelcome");
        check(finished.MarkCompleted() == finished, "[F6] 重复 MarkCompleted 应幂等");
        check(finished.MarkFirstNote() == finished, "[F6] 已完成后再 MarkFirstNote 不应回退");
        check(finished.MarkWelcomeSeen() == finished, "[F6] 已完成后再 MarkWelcomeSeen 不应回退");
        check(fresh.MarkCompleted() == finished, "[F6] 从全新直接 MarkCompleted 应与逐步标记殊途同归");
        check(fresh.MarkFirstNote().MarkWelcomeSeen() == fresh.MarkWelcomeSeen().MarkFirstNote(),
            "[F6] 标记顺序不应影响结果");

        // 单调性：任何迁移都不能把已置位的标记清回 false。
        foreach (var start in new[] { fresh, seenOnly, noteOnly, finished })
        {
            foreach (var next in new[] { start.MarkWelcomeSeen(), start.MarkFirstNote(), start.MarkCompleted() })
            {
                check((!start.SeenWelcome || next.SeenWelcome)
                      && (!start.FirstNotePlayed || next.FirstNotePlayed)
                      && (!start.CompletedQuickStart || next.CompletedQuickStart),
                    "[F6] 状态迁移必须单调（已置位的标记不能被清回 false）");
            }
        }

        // ── F7 三种动作都有可用卡片，且推荐动作总能落到一张真实卡片上 ──
        foreach (bool firstRun in new[] { true, false })
        {
            foreach (string layout in new[] { QuickStartFlow.LayoutSky15, QuickStartFlow.LayoutGenshin21 })
            {
                var cards = QuickStartFlow.GetCards(firstRun, layout);
                var seenActions = new HashSet<QuickStartAction>();
                foreach (var card in cards) seenActions.Add(card.Action);
                check(seenActions.Count == 3,
                    $"[F7] 首次={firstRun} 布局={layout} 时三种动作都应出现，实际 {seenActions.Count} 种");

                foreach (var action in new[] { QuickStartAction.Free, QuickStartAction.Guided, QuickStartAction.Demo })
                {
                    check(seenActions.Contains(action),
                        $"[F7] 首次={firstRun} 布局={layout} 时缺少 {action} 卡片");

                    var single = QuickStartFlow.MakeCard(action, layout);
                    check(single.Action == action,
                        $"[F7] MakeCard({action}) 应返回同动作卡片");
                    check(single.LayoutHint == layout,
                        $"[F7] MakeCard({action}, {layout}) 的布局建议不应漂移");
                    check(!string.IsNullOrWhiteSpace(single.Title) && !string.IsNullOrWhiteSpace(single.Description),
                        $"[F7] MakeCard({action}) 的标题与说明都应有内容");
                }

                var recommended = QuickStartFlow.RecommendedCard(firstRun, layout, finished);
                check(recommended.Action == QuickStartAction.Free,
                    $"[F7] 首次={firstRun} 布局={layout} 完成后推荐卡片应为自由弹");
            }
        }

        // 未知枚举值也要给出一张能点的卡片，界面不能空着。
        var unknown = QuickStartFlow.MakeCard((QuickStartAction)99, QuickStartFlow.LayoutSky15);
        check(unknown.Action == QuickStartAction.Free && !string.IsNullOrWhiteSpace(unknown.Title),
            "[F7] 非法动作值应退回一张可用的自由弹卡片");

        // ── F8 卡片文案必须有英文（工坊英文玩家不该看到中文）──────────
        string? previous = Strings.ForcedLanguage;
        Strings.ForcedLanguage = "en_US";
        try
        {
            foreach (var card in firstCards)
            {
                check(Strings.Tr(card.Title) != card.Title,
                    $"[F8] 卡片标题「{card.Title}」缺英文翻译（Strings 表无此 key）");
                check(Strings.Tr(card.Description) != card.Description,
                    $"[F8] 卡片说明「{card.Description}」缺英文翻译（Strings 表无此 key）");
            }
        }
        finally
        {
            Strings.ForcedLanguage = previous;
        }
    }
}
