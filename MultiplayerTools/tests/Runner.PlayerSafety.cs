using System.Globalization;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MultiplayerTools.Core;

public partial class Runner
{
    private void TestPlayerSafety()
    {
        PendingRewards();
        InvalidRewardOwners();
        UpgradeCustomRun();
        FreshAscension(GameMode.Standard, 3, 3, 0);
        FreshAscension(GameMode.Standard, 4, 2, 0);
        FreshAscension(GameMode.Standard, 5, 2, 1);
        if (Enum.TryParse<GameMode>("Blitz", out var blitz))
        {
            FreshAscension(blitz, 2, 2, 0);
            FreshAscension(blitz, 10, 2, 1); // Older saves can exceed the current Blitz cap.
        }
        if (Enum.TryParse<GameMode>("Dread", out var dread))
            FreshAscension(dread, 10, 2, 1);
    }

    private void UpgradeCustomRun()
    {
        string path = Fixture();
        var data = Data(path);
        int latest = Convert.ToInt32(data["schema_version"]);
        if (latest < 21) return;
        data["schema_version"] = 20;
        data["game_mode"] = "custom";
        data.Remove("is_custom_game");
        var deck = (List<object>)PlayerDict(data, 0)["deck"];
        if (latest >= 22)
            deck.Add(new Dictionary<string, object> { ["id"] = "CARD.RAPID_SHOT" });
        File.WriteAllText(path, JsonSerializer.Serialize(data));
        string original = SaveManagerHelper.Fingerprint(path);
        Success(PlayerOpsService.AddPlayerFresh("33", "CHARACTER.FOOL", path));
        var run = Read(path);
        Assert(run.SchemaVersion == latest && run.GameMode == GameMode.Standard);
        Assert(Data(path)["is_custom_game"] is true && run.Players[^1].CharacterId?.Entry == "FOOL");
        if (latest >= 22)
            Assert(run.Players[0].Deck[^1].Id?.Entry == "TWIN_SHOT");
        string backup = Directory.GetFiles(Path.GetDirectoryName(path)!, "*.backup.*").Single();
        Assert(SaveManagerHelper.Fingerprint(backup) == original);
    }

    private static Dictionary<string, object> RewardOwners(Dictionary<string, object> data) =>
        (Dictionary<string, object>)((Dictionary<string, object>)data["pre_finished_room"])["extra_rewards"];

    private string RewardFixture()
    {
        string path = Fixture();
        var data = Data(path);
        data["pre_finished_room"] = GameSaveCodec.ToDictionary(new SerializableRoom
        {
            RoomType = RoomType.Monster,
            EncounterId = ModelDb.AllEncounters.First(e => e.RoomType == RoomType.Monster).Id,
            IsPreFinished = true,
            ExtraRewards = new()
            {
                [11] = [new() { RewardType = RewardType.Gold, GoldAmount = 17 }],
                [22] = [new() { RewardType = RewardType.Gold, GoldAmount = 42, WasGoldStolenBack = true }]
            }
        });
        var gold = (Dictionary<string, object>)((List<object>)RewardOwners(data)["22"])[0];
        gold["unrelated_id"] = 22L;
        File.WriteAllText(path, JsonSerializer.Serialize(data));
        return path;
    }

    private void PendingRewards()
    {
        string path = RewardFixture(), max = ulong.MaxValue.ToString(CultureInfo.InvariantCulture);
        string payload = JsonSerializer.Serialize(RewardOwners(Data(path))["22"]);
        Success(PlayerOpsService.TakeOverPlayer(1, max, path));
        var owners = RewardOwners(Data(path));
        Assert(!owners.ContainsKey("22") && JsonSerializer.Serialize(owners[max]) == payload);
        var backup = Directory.GetFiles(Path.GetDirectoryName(path)!, "*.backup.*").Single();
        Assert(JsonSerializer.Serialize(RewardOwners(Data(backup))["22"]) == payload);
        Success(PlayerOpsService.AddPlayerCopy(1, "33", path));
        Success(PlayerOpsService.AddPlayerFresh("22", "CHARACTER.DEFECT", path));
        var run = Read(path);
        var state = RunState.FromSerializable(run);
        var room = CombatRoom.FromSerializable(run.PreFinishedRoom!, state);
        Assert(room.ExtraRewards.Count == 2);
        Assert(room.ExtraRewards[state.Players[0]].Single() is GoldReward { Amount: 17 });
        Assert(room.ExtraRewards[state.Players[1]].Single() is GoldReward { Amount: 42 });
        Success(PlayerOpsService.RemovePlayerFull(1, path));
        run = Read(path);
        room = CombatRoom.FromSerializable(run.PreFinishedRoom!, RunState.FromSerializable(run));
        Assert(room.ExtraRewards.Single().Key.NetId == 11);
        Assert(room.ExtraRewards.Single().Value.Single() is GoldReward { Amount: 17 });
    }

    private void InvalidRewardOwners()
    {
        foreach (var key in new[] { "33", "022", "0", "22" })
        {
            string path = RewardFixture();
            var data = Data(path);
            var owners = RewardOwners(data);
            owners[key] = key == "22" ? new List<object> { null! } : owners["11"];
            File.WriteAllText(path, JsonSerializer.Serialize(data));
            string before = SaveManagerHelper.Fingerprint(path);
            Assert(!PlayerOpsService.TakeOverPlayer(1, "33", path).Success);
            Assert(!PlayerOpsService.AddPlayerCopy(1, "33", path).Success);
            Assert(before == SaveManagerHelper.Fingerprint(path));
            Assert(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.backup.*").Length == 0);
        }
    }

    private void FreshAscension(GameMode mode, int level, int slots, int curses)
    {
        string path = Fixture();
        var data = Data(path);
        data["game_mode"] = mode.ToString().ToLowerInvariant();
        data["ascension"] = level;
        string host = JsonSerializer.Serialize(PlayerDict(data, 0));
        File.WriteAllText(path, JsonSerializer.Serialize(data));
        Success(PlayerOpsService.AddPlayerFresh("33", "CHARACTER.DEFECT", path));
        Success(PlayerOpsService.AddPlayerCopy(2, "44", path));
        Success(PlayerOpsService.TakeOverPlayer(2, "55", path));
        var run = Read(path);
        Assert(run.GameMode == mode && run.Ascension == level);
        Assert(JsonSerializer.Serialize(PlayerDict(Data(path), 0)) == host);
        var bane = ModelDb.Card<AscendersBane>().Id;
        foreach (var player in run.Players.Skip(2))
        {
            Assert(player.MaxPotionSlotCount == slots, $"Unexpected slot count in {mode} A{level}.");
            var added = player.Deck.Where(card => card.Id == bane).ToList();
            Assert(added.Count == curses && added.All(card => card.FloorAddedToDeck == 1),
                $"Unexpected Ascender's Bane count or floor in {mode} A{level}.");
        }
    }
}
