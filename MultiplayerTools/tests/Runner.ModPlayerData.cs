using System.Text.Json;
using System.Text.Json.Nodes;
using MultiplayerTools.Core;

public partial class Runner
{
    private Dictionary<string, object> ExtensionFixture() => SaveManagerHelper.DecodeJson("""
        {"version":1,"unknown":{"keep":true},"run_saved_data":{
          "sample":{"progress":{"schema":2,"kind":"player","players":{
            "11":{"counter":7,"reference":22,"unknown":[null,0.125]},"22":{"counter":42,"reference":11}}},
            "shared":{"schema":1,"kind":"run","data":{"22":"keep run data"}}},
          "other":{"scalar":{"schema":1,"kind":"player","players":{"11":null,"22":[1,"two"]}}}}}
        """);

    private static Dictionary<string, object> Slot(Dictionary<string, object> data, string mod = "sample", string slot = "progress") =>
        (Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)((Dictionary<string, object>)
            data["_ritsulib"])["run_saved_data"])[mod])[slot];
    private static Dictionary<string, object> Owners(Dictionary<string, object> data, string mod = "sample", string slot = "progress") =>
        (Dictionary<string, object>)Slot(data, mod, slot)["players"];

    private string ModDataFixture()
    {
        string path = Fixture(); var data = Data(path); data["_ritsulib"] = ExtensionFixture();
        System.IO.File.WriteAllText(path, JsonSerializer.Serialize(data)); return path;
    }

    private void ModDataOperations()
    {
        string path = ModDataFixture();
        var before = Data(path); string original = JsonSerializer.Serialize(before["_ritsulib"]);
        Success(PlayerOpsService.TakeOverPlayer(1, ulong.MaxValue.ToString(), path));
        var data = Data(path); string max = ulong.MaxValue.ToString();
        Assert(!Owners(data).ContainsKey("22") && Owners(data).ContainsKey(max));
        Assert(JsonSerializer.Serialize(Owners(data)[max]) == JsonSerializer.Serialize(Owners(before)["22"]));
        Assert(JsonSerializer.Serialize(Slot(data, "sample", "shared")) == JsonSerializer.Serialize(Slot(before, "sample", "shared")));
        Assert(Owners(data, "other", "scalar").ContainsKey(max));
        Assert(JsonSerializer.Serialize(Owners(data)["11"]) == JsonSerializer.Serialize(Owners(before)["11"]));
        var backup = System.IO.Directory.GetFiles(System.IO.Path.GetDirectoryName(path)!, "*.backup.*").Single();
        Assert(JsonSerializer.Serialize(Data(backup)["_ritsulib"]) == original);
        Read(path);

        Success(PlayerOpsService.AddPlayerCopy(1, "33", path)); data = Data(path);
        Assert(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(Owners(data)[max]), JsonSerializer.SerializeToNode(Owners(data)["33"])));
        Assert(Owners(data, "other", "scalar").ContainsKey("33")); Read(path);
        Success(PlayerOpsService.RemovePlayerFull(1, path)); data = Data(path);
        Assert(!Owners(data).ContainsKey(max) && Owners(data).ContainsKey("33"));
        Assert(!Owners(data, "other", "scalar").ContainsKey(max)); Read(path);
        Success(PlayerOpsService.AddPlayerFresh(max, "CHARACTER.DEFECT", path)); data = Data(path);
        Assert(!Owners(data).ContainsKey(max) && !Owners(data, "other", "scalar").ContainsKey(max)); Read(path);
        string nullCopy = ModDataFixture(); Success(PlayerOpsService.AddPlayerCopy(0, "33", nullCopy));
        Assert(Owners(Data(nullCopy), "other", "scalar")["33"] == null);
    }

    private void ModDataGuards()
    {
        foreach (Action<Dictionary<string, object>> corrupt in new Action<Dictionary<string, object>>[] {
            d => ((Dictionary<string, object>)d["_ritsulib"])["version"] = 99L,
            d => Slot(d)["players"] = new List<object>(),
            d => Slot(d)["kind"] = "future-scope",
            d => Owners(d)["00022"] = new Dictionary<string, object>(),
            d => d["_ritsulib"] = "malformed" })
        {
            string p = ModDataFixture(); var d = Data(p); corrupt(d); System.IO.File.WriteAllText(p, JsonSerializer.Serialize(d));
            string hash = SaveManagerHelper.Fingerprint(p);
            Assert(!PlayerOpsService.AddPlayerCopy(1, "33", p).Success);
            Assert(hash == SaveManagerHelper.Fingerprint(p));
            Assert(System.IO.Directory.GetFiles(System.IO.Path.GetDirectoryName(p)!, "*.backup.*").Length == 0);
        }
        string collision = ModDataFixture(); var data = Data(collision); Owners(data)["33"] = 123L;
        System.IO.File.WriteAllText(collision, JsonSerializer.Serialize(data)); string before = SaveManagerHelper.Fingerprint(collision);
        Assert(!PlayerOpsService.TakeOverPlayer(1, "33", collision).Success);
        Assert(before == SaveManagerHelper.Fingerprint(collision));
        // An intentionally new character clears stale extension ownership rather than inheriting it.
        Success(PlayerOpsService.AddPlayerFresh("33", "CHARACTER.DEFECT", collision));
        Assert(!Owners(Data(collision)).ContainsKey("33"));
    }
}
