using System;
using Godot;
using MegaCrit.Sts2.Core.Modding;

namespace SpireInstrument;

/// <summary>
/// 尖塔乐器 / Spire Instrument —— 多人可听的游戏内演奏浮窗。
///
/// 第一阶段（M1）目标：证明工具链与运行时挂载可行 —— 进游戏后按 P 唤出浮窗，
/// 用键盘/鼠标在浮窗上演奏，能出声。
/// </summary>
[ModInitializer(nameof(Init))]
public static class SpireInstrumentMod
{
    public const string ModId = "SpireInstrument";
    public const string ModVersion = "0.5.0";
    public const string LogTag = "[SpireInstrument]";

    private static bool _initialized;

    /// <summary>游戏加载 mod 时调用（见 ModInitializerAttribute 约定）。</summary>
    public static void Init()
    {
        if (_initialized) return;
        _initialized = true;

        try
        {
            Ui.RitsuThemeInstaller.Install();   // 先把主题装进 RitsuLib 的 shell_themes
            // （WRY 网页内嵌已废弃并清理：它是原生子窗口，会被游戏的 flip 链盖住却仍吃鼠标输入 ✗）
            Ui.PanelHost.Install();
            // RitsuLib 路线的演示面板：按 O 唤出（供对比观感）
            // （RitsuLib 控件演示面板已废弃并清理：用户评价它"设置页用还行，业务场景不够看" ✗）
            Settings.SettingsPage.Register();   // 注册进 RitsuLib 原生 mod 设置页
            SelfTest.Install();                 // 默认惰性：仅当存在标记文件时才跑
            Net.MpTestDriver.Install();         // 默认惰性：仅当命令行有 --mp-driver 时才跑（双进程验收驱动）
            GD.Print($"{LogTag} v{ModVersion} initialized.");
        }
        catch (Exception ex)
        {
            GD.PushError($"{LogTag} init failed: {ex}");
        }
    }
}
