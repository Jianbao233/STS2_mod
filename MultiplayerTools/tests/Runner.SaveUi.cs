using Godot;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MultiplayerTools;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
using System.Text.Json;

public partial class Runner
{
    private void SessionGuards()
    {
        string p = Fixture(account: "84301");
        string old = p.Replace("profile1", "profile1_old");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllBytes(old, _baseline);
        Assert(!SavePaths.ValidRelativeRun("steam/+7/profile1/saves/current_run_mp.save"));
        Assert(!SavePaths.ValidRelativeRun("steam/7/profile 1/saves/current_run_mp.save"));
        Assert(MpSessionState.LoadSave(p));
        Assert(!MpSessionState.LoadSave(old));
        Assert(MpSessionState.CurrentSavePath == null && MpSessionState.PlayerCount == 0);
        Assert(!SaveManagerHelper.GetAllProfiles().Any(x => x.SavePath == old));
        var data = Data(p);
        data["current_act_index"] = "oops";
        File.WriteAllText(p, JsonSerializer.Serialize(data));
        Assert(SaveManagerHelper.GetAllProfiles().Single(x => x.SavePath == p).Unreadable);
        Assert(!MpSessionState.LoadSave(p) && MpSessionState.CurrentFingerprint == null);
        File.WriteAllBytes(p, _baseline);
        Assert(MpSessionState.LoadSave(p));
        var first = MpSessionState.CurrentFingerprint;
        Success(PlayerOpsService.AddPlayerCopy(0, "33", p));
        Assert(MpSessionState.ReloadSave() && MpSessionState.PlayerCount == 3);
        Assert(MpSessionState.CurrentFingerprint != first);
        File.Delete(p);
        Assert(!MpSessionState.ReloadSave() && MpSessionState.CurrentSavePath == null);
        Throws(() => SaveManagerHelper.DecodeJson("""{"players":[],"players":[]}"""));

        foreach (string kind in new[] { "CHARACTER", "CARD", "RELIC", "POTION", "MODIFIER" })
        {
            File.WriteAllBytes(p, _baseline);
            data = Data(p);
            string id = kind + ".MISSING_MOD_EXAMPLE";
            var player = PlayerDict(data, 0);
            if (kind == "CHARACTER") player["character_id"] = id;
            else if (kind == "MODIFIER")
                data["modifiers"] = new List<object> { new Dictionary<string, object> { ["id"] = id } };
            else
            {
                string key = kind == "CARD" ? "deck" : kind.ToLowerInvariant() + "s";
                ((Dictionary<string, object>)((List<object>)player[key])[0])["id"] = id;
            }
            File.WriteAllText(p, JsonSerializer.Serialize(data));
            string before = SaveManagerHelper.Fingerprint(p);
            Assert(!MpSessionState.LoadSave(p) && MpSessionState.LoadError.Contains(id), MpSessionState.LoadError);
            Assert(!PlayerOpsService.TakeOverPlayer(1, "99", p).Success);
            Assert(SaveManagerHelper.Fingerprint(p) == before);
        }
        File.WriteAllBytes(p, _baseline);
        data = Data(p);
        data["start_time"] = 12345L;
        data["is_custom_game"] = true;
        File.WriteAllText(p, JsonSerializer.Serialize(data));
        string history = Path.Combine(Path.GetDirectoryName(p)!, "history");
        Directory.CreateDirectory(history);
        File.WriteAllText(Path.Combine(history, "12345.run"), "{}");
        var found = SaveManagerHelper.GetAllProfiles().Single(x => x.SavePath == p);
        Assert(found.Completed && found.Mode == "custom" && !found.Unreadable);
    }

    private async Task BackupUiWorkflow(Action<string> press, Func<NVerticalPopup> popup)
    {
        string p = Fixture(account: "84302");
        string prefs = Path.Combine(Path.GetDirectoryName(p)!, "prefs.save");
        File.WriteAllText(prefs, """{"counter":1}""");
        Assert(MpSessionState.LoadSave(p));
        MpPanel.SwitchPage(MpPanel.PAGE_SAVE_SELECT);
        string original = MpSessionState.CurrentFingerprint!;
        Success(PlayerOpsService.TakeOverPlayer(1, "88", p));
        press("save.refresh");
        Assert(MpSessionState.CurrentFingerprint != original);
        Assert(PlayerDict(Data(p), 1)["net_id"].ToString() == "88");
        MpPanel.SwitchPage(MpPanel.PAGE_BACKUP);
        press("backup.only_current");
        press("backup.create_now");
        var folder = SaveBackupService.Scan().Single(e => e.TargetRunPath == p && !e.IsFile);
        void RestoreFolder()
        {
            var button = Descendants<Button>(GetTree().Root.GetNode("MultiplayerToolsPanel"))
                .Single(b => b.TooltipText == folder.Path && b.Text == Loc.Get("backup.restore"));
            TestMode.IsOn = false;
            try { button.EmitSignal(Button.SignalName.Pressed); }
            finally { TestMode.IsOn = true; }
        }
        async Task Accept(bool check)
        {
            await Frames();
            var dialog = popup();
            string body = dialog.GetNode<RichTextLabel>("Description").Text;
            Assert(body.Contains("84302") && body.Contains(Loc.Get("backup.prefs")));
            if (check) Assert(body.Contains(Loc.Get("backup.remove_run")));
            dialog.YesButton.EmitSignal(NClickableControl.SignalName.Released, dialog.YesButton);
            await Frames();
            Assert(!NativeDialogs.IsOpen && MpPanel.IsOpen);
        }

        RestoreFolder();
        File.WriteAllText(prefs, """{"counter":2}""");
        await Accept(false);
        Assert(File.ReadAllText(prefs).Contains("2"));
        Assert(GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("Status", true, false)
            is Label error && error.Text == Loc.Get("error.save_changed"));
        File.Delete(p);
        RestoreFolder();
        await Accept(false);
        Assert(File.Exists(p) && MpSessionState.CurrentSavePath == p && File.ReadAllText(prefs).Contains("1"));
        press("backup.undo");
        await Accept(true);
        Assert(!File.Exists(p) && MpSessionState.CurrentSavePath == null && File.ReadAllText(prefs).Contains("2"));
        press("backup.next");
        Assert(!ActionButton("backup.previous").Disabled);
        press("backup.previous");
        Assert(ActionButton("backup.previous").Disabled);
    }
}
