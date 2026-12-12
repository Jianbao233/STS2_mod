using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// RitsuLib 主题系统探针（自检用）。
///
/// 用**反射**而不是直接引用：主题 API 的签名还没摸清，直接引用一旦猜错就把编译搞挂；
/// 反射能在运行时把真实签名打出来，且**编译期零依赖**。
///
/// 要拿到的三件事：
///   ① 主题目录的实际路径（GetShellThemesDirectoryVirtual 是运行时算的，DLL 里没有字面量）
///   ② 已注册的主题 id 列表
///   ③ 我们自己的主题（spireinstrument-darkwood）能否被扫到
/// </summary>
public static class RitsuThemeProbe
{
    private const string Tag = SpireInstrumentMod.LogTag;

    public static void Run()
    {
        var asms = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name is "STS2-RitsuLib.Ui" or "STS2-RitsuLib.Settings" or "STS2-RitsuLib.Shared")
            .ToList();

        GD.Print($"{Tag} [SELFTEST] ritsu-theme asms=[{string.Join(", ", asms.Select(a => a.GetName().Name))}]");
        if (asms.Count == 0) { GD.Print($"{Tag} [SELFTEST]   （RitsuLib UI 程序集未加载）"); return; }

        var types = new List<Type>();
        foreach (var a in asms)
        {
            try { types.AddRange(a.GetTypes().Where(t => t.Name.Contains("Theme"))); }
            catch (ReflectionTypeLoadException e) { types.AddRange(e.Types.Where(t => t != null && t.Name.Contains("Theme"))!); }
            catch { /* 忽略 */ }
        }

        GD.Print($"{Tag} [SELFTEST]   themeTypes={types.Count}");
        foreach (var t in types.Where(t => t.Name.StartsWith("RitsuShellTheme")).Take(14))
            GD.Print($"{Tag} [SELFTEST]     {t.FullName}");

        // ── 找"目录路径"这类无参静态成员并直接取值 ──
        foreach (var t in types)
        {
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.GetParameters().Length != 0 || m.ReturnType != typeof(string)) continue;
                if (!m.Name.Contains("Directory") && !m.Name.Contains("Path")) continue;
                string val;
                try { val = (string?)m.Invoke(null, null) ?? "<null>"; }
                catch (Exception ex) { val = $"<异常: {ex.InnerException?.Message ?? ex.Message}>"; }
                GD.Print($"{Tag} [SELFTEST]   {t.Name}.{m.Name}() = {val}");
            }
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Static))
            {
                if (p.PropertyType != typeof(string)) continue;
                if (!p.Name.Contains("Directory") && !p.Name.Contains("Path")) continue;
                string val;
                try { val = (string?)p.GetValue(null) ?? "<null>"; }
                catch (Exception ex) { val = $"<异常: {ex.InnerException?.Message ?? ex.Message}>"; }
                GD.Print($"{Tag} [SELFTEST]   {t.Name}.{p.Name} = {val}");
            }
        }

        // ── 已注册主题 id ──
        foreach (var t in types)
        {
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Static))
            {
                if (!p.Name.Contains("Registered") && !p.Name.Contains("Ids")) continue;
                try
                {
                    var v = p.GetValue(null);
                    if (v is System.Collections.IEnumerable en and not string)
                    {
                        var ids = en.Cast<object?>().Select(x => x?.ToString()).Take(40);
                        GD.Print($"{Tag} [SELFTEST]   {t.Name}.{p.Name} = [{string.Join(", ", ids)}]");
                    }
                    else GD.Print($"{Tag} [SELFTEST]   {t.Name}.{p.Name} = {v}");
                }
                catch (Exception ex) { GD.Print($"{Tag} [SELFTEST]   {t.Name}.{p.Name} 取值失败: {ex.InnerException?.Message ?? ex.Message}"); }
            }
        }

        // ── 找 Apply* 方法：这是"把主题应用到控件树"的入口，决定步骤 B 怎么走 ──
        foreach (var a in asms)
        {
            Type[] all;
            try { all = a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { all = e.Types.Where(t => t != null).ToArray()!; }
            catch { continue; }

            foreach (var t in all)
            {
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                {
                    if (!m.Name.StartsWith("ApplyTheme", StringComparison.Ordinal) && m.Name != "ApplyToTreeRoot") continue;
                    var ps = string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                    GD.Print($"{Tag} [SELFTEST]   {(m.IsStatic ? "static " : "")}{t.FullName}.{m.Name}({ps}) -> {m.ReturnType.Name}");
                }
            }
        }

        // ── 当前主题对象：把它的成员签名 + 实际色值都打出来（步骤 B 的最后一公里）──
        var runtimeType = types.FirstOrDefault(t => t.Name == "RitsuShellThemeRuntime");
        var current = runtimeType?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
        object? theme = null;
        try { theme = current?.GetValue(null); }
        catch (Exception ex) { GD.Print($"{Tag} [SELFTEST]   Current 取值失败: {ex.InnerException?.Message ?? ex.Message}"); }

        if (theme != null)
        {
            var tt = theme.GetType();
            GD.Print($"{Tag} [SELFTEST]   themeType={tt.FullName}");

            foreach (var m in tt.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                                .Where(m => m.Name is "TryGetColor" or "GetColor" or "get_Color" or "get_Token" or "get_Value")
                                .Take(10))
            {
                var ps = string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                GD.Print($"{Tag} [SELFTEST]   SIG {m.Name}({ps}) -> {m.ReturnType.Name}");
            }

            // 试取几个语义令牌的真实色值
            var tryGet = tt.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                           .FirstOrDefault(m => m.Name == "TryGetColor");
            if (tryGet != null)
            {
                var pars = tryGet.GetParameters();
                foreach (var path in new[]
                         {
                             "color.surface.sidebar", "color.surface.content",
                             "color.text.labelPrimary", "color.palette.divider",
                         })
                {
                    try
                    {
                        object?[] call = pars.Length switch
                        {
                            2 => new object?[] { path, null },
                            _ => new object?[] { path },
                        };
                        var ok = tryGet.Invoke(theme, call);
                        GD.Print($"{Tag} [SELFTEST]   TRY {path} -> ok={ok} val={call[^1]}");
                    }
                    catch (Exception ex) { GD.Print($"{Tag} [SELFTEST]   TRY {path} 异常: {ex.InnerException?.Message ?? ex.Message}"); }
                }
            }
        }
        else GD.Print($"{Tag} [SELFTEST]   （拿不到当前主题对象）");

        // ── 试切到本 mod 的主题：验证"注册"之外还能"激活"（这是 RitsuLib 路线的最后一步）──
        var rt = types.FirstOrDefault(t => t.Name == "RitsuShellThemeRuntime");
        var applyM = rt?.GetMethod("ApplyThemeId", BindingFlags.Public | BindingFlags.Static);
        var activeP = rt?.GetProperty("ActiveThemeId", BindingFlags.Public | BindingFlags.Static);

        string Read(string fallback)
        {
            try { return activeP?.GetValue(null)?.ToString() ?? fallback; }
            catch { return fallback; }
        }

        string before = Read("?");
        string applied = "not-called";
        try
        {
            applyM?.Invoke(null, new object?[] { "spireinstrument-darkwood" });
            applied = applyM == null ? "method-missing" : "called";
        }
        catch (Exception ex) { applied = $"error {ex.InnerException?.Message ?? ex.Message}"; }
        string after = Read("?");

        GD.Print($"{Tag} [SELFTEST]   THEME-SWITCH applied={applied} before={before} after={after}");

        // ── 演示面板要用到的类型：构造签名 + 关键成员 ──
        var wanted = new[]
        {
            "RitsuFloatingWindow", "RitsuFloatingWindowOptions",
            "ModSettingsToggleControl", "ModSettingsSliderControl",
            "ModSettingsTextButton", "ModSettingsCollapsibleSection",
            "ModSettingsDropdownChoiceControl", "RitsuVerticalStack",
        };

        foreach (var a in asms)
        {
            Type[] all;
            try { all = a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { all = e.Types.Where(t => t != null).ToArray()!; }
            catch { continue; }

            foreach (var t in all.Where(t => wanted.Contains(t.Name)))
            {
                GD.Print($"{Tag} [SELFTEST]   TYPE {t.FullName} : {t.BaseType?.Name}");

                foreach (var c in t.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
                {
                    var ps = string.Join(", ", c.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                    GD.Print($"{Tag} [SELFTEST]     .ctor({ps})");
                }
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                                    .Where(m => !m.IsSpecialName).Take(14))
                {
                    var ps = string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                    GD.Print($"{Tag} [SELFTEST]     {m.Name}({ps}) -> {m.ReturnType.Name}");
                }
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Take(10))
                    GD.Print($"{Tag} [SELFTEST]     prop {p.Name} : {p.PropertyType.Name}");
            }
        }
    }
}
