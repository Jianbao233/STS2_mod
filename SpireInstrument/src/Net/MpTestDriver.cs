using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Multiplayer.Transport.ENet;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using SpireInstrument.Audio;
using SpireInstrument.Core;
using SpireInstrument.Songs;
using SpireInstrument.Ui;

namespace SpireInstrument.Net;

/// <summary>
/// 双进程联机验收驱动（**测试工具，不是产品功能**）。
///
/// 目的：把「两个独立 SlayTheSpire2.exe 无头进程真的互相听到对方」这件事变成可断言的结果 ——
/// 不靠人眼、不靠 godot.log，而是每端自己写一份 JSON 证据。
///
/// 激活方式（必须显式给 `--mp-driver`，不复用自检标记，也不会影响正常游玩）：
/// <code>
///   host: SlayTheSpire2.exe --headless --audio-driver Dummy --force-steam=off \
///             --fastmp host_standard --clientId=1 \
///             --mp-driver=game --mp-role=host --mp-out=D:\...\spireinstrument-mp
///   join: SlayTheSpire2.exe --headless --audio-driver Dummy --force-steam=off \
///             --fastmp join --clientId=1000 \
///             --mp-driver=game --mp-role=join --mp-out=D:\...\spireinstrument-mp
/// </code>
///
/// 两种模式（覆盖层级必须如实区分，报告里不能混为一谈）：
///   * <c>--mp-driver=game</c>（默认）——**真实游戏房间**。房间由游戏自己的 fastmp 流程建：
///     host 走 <c>--fastmp host_standard</c>（NMainMenu → NMultiplayerHostSubmenu.StartHostAsync
///     → NetHostGameService.StartENetHost(33771, 4) → 真实 NCharacterSelectScreen + StartRunLobby），
///     join 走 <c>--fastmp join --clientId=1000</c>（NJoinFriendScreen.FastMpJoin →
///     ENetClientConnectionInitializer(1000, "127.0.0.1", 33771) → JoinFlow → 真实大厅握手）。
///     驱动只做三件事：**捕获**游戏已经建好的 INetGameService（Harmony 补丁 NetHostGameService /
///     NetClientGameService 的构造函数；失败时退回"扫场景树找带 NetService 的节点"），
///     只观测服务就绪，收发由面板实际的 Network 与 Audience 完成，不注入服务。
///   * <c>--mp-driver=direct</c> ——**服务层覆盖**（降级备用）。驱动自己
///     <c>new NetHostGameService/NetClientGameService + StartENetHost/ENetClient.ConnectToHost</c>
///     （与 NetLoopbackProbe 同一条真实网络栈：真实 ENet、真实序列化、真实消息总线），
///     但**没有游戏房间/大厅**。这一层只能证明 mod 的联机链路本身，报告里必须声明为覆盖钩子，
///     不能称为真实游戏房间。
///
/// 断言口径（每端发送"角色专属载荷"，再断言收到的是**对方的**载荷 —— 证明方向，而不是自说自话）：
///   host 发 midi 60 / inst 7 / oct 3 / tr -5 / mode 1 / snap true / 曲名 "mp-host-song" / reaction Clap
///   join 发 midi 67 / inst 12 / oct 5 / tr 4 / mode 2 / snap false / 曲名 "mp-join-song" / reaction Cheer
///   每端要求：对方 NoteMessage(on) + NoteMessage(off)（= 按键释放）、PerformerStateMessage（字段全等）、
///   SongSyncMessage（曲名、起拍和逐音符字段）、ReactionMessage（kind 等于对方那个，Clap↔Cheer 方向可判）
///   都实际到达，且自己四类消息都真的发出去了。
///   指定 --mp-campfire 时，用双方不同的四音动机生成两份真实编曲，替代三音测试短曲。
///
/// 输出：<c>&lt;out&gt;\host.json</c> / <c>&lt;out&gt;\join.json</c>（运行中也每 0.5s 覆盖一次，方便
/// verify-mp.ps1 轮询握手进度）；结束打印 `[MPTEST] RESULT=PASS|FAIL ...`；
/// PASS → 进程退出码 0，FAIL → 2。
/// </summary>
public partial class MpTestDriver : Node
{
    /// <summary>激活标志：命令行里必须有它（<c>--mp-driver[=game|direct]</c>）。</summary>
    public const string FlagArg = "mp-driver";

    /// <summary>证据格式版本（脚本可据此判断兼容性）。</summary>
    public const string DriverVersion = "mp-test-driver/3";

    private const string DefaultOutDir = @"D:\A-Developing\tmp\spireinstrument-mp";
    private const ushort DefaultPort = 33771;      // 与 NMultiplayerHostSubmenu / NJoinFriendScreen 的 fastmp 端口一致
    private const ulong DefaultClientId = 1000;    // 与 NJoinFriendScreen.FastMpJoin 的默认 netId 一致
    private const float LeadSeconds = 0.45f;       // 与 ModSettings 的默认统一起拍一致
    private const int MaxResends = 6;
    private const double ScanInterval = 0.5;
    private const double ResendInterval = 2.0;

    private enum Phase { WaitService, Exchange, Await, Business, Linger, Finished }

    private static MpTestDriver? _s_instance;
    private static INetGameService? _captured;
    private static string _captureSource = "";
    private static string _captureKind = "";

    // ---- 配置（全部从游戏自己的 CommandLineHelper 读，与 --fastmp/--clientId 同一机制）----
    private string _mode = "game";
    private string _role = "host";
    private bool _campfire;
    private Song _outgoingSong = new();
    private Song _expectedSong = new();
    private int _verifiedNotes;
    private bool _panelPlaybackObserved;
    private string ChartKind => _campfire ? "campfire" : "standard";
    private string _outDir = DefaultOutDir;
    private ushort _port = DefaultPort;
    private ulong _clientId = DefaultClientId;
    private string _address = "127.0.0.1";
    private double _connectTimeout = 120;
    private double _recvTimeout = 25;
    private double _readyGrace = 8;
    private double _linger = 2.0;

    // ---- 运行时 ----
    private InstrumentNet? _net;
    private INetGameService? _service;
    private INetGameService? _ownService;      // direct 模式下驱动自建的服务（host 或 client）
    private NetHostGameService? _ownHost;
    private NetClientGameService? _ownClient;
    private ENetClient? _ownEnet;

    private double _elapsed;
    private double _phaseAt;
    private double _nextScan;
    private double _nextJsonAt;
    private double _nextResendAt;
    private double _peerSeenAt = -1;
    private double _quitAt = -1;
    private int _quitCode;
    private int _resends;
    private bool _harmonyPatched;

    private Phase _phase = Phase.WaitService;
    private string _result = "RUNNING";
    private string _reason = "";

    private bool _sentState, _sentOn, _sentOff, _sentSong, _sentReaction;

    private int _recvNotes, _recvNoteOn, _recvNoteOff, _recvStates, _recvSongs, _recvReactions;
    private bool _noteMidiOk, _keyReleaseOk, _performerFieldsOk, _songFieldsOk, _reactionFieldsOk;
    private string _lastNote = "", _lastState = "", _lastSong = "", _lastReaction = "";
    private ulong _peerId;
    private bool _peerReady, _peerReadyByGame, _peerReadyForced;

    // ---- 业务隔离探针：真实网络 SongSync → AudienceSession → 独立 SongPlayer ----
    // game 使用面板本身的听众，direct 单独创建。长 Learn 探针独占 probe-local 声部。
    private const string ProbeLocalOwner = "probe-local";
    private AudienceSession? _probeAudience;
    private SongPlayer? _probeLocal;
    private Song? _probeLocalSongRef;
    private string _probeLocalSongName = "";
    private bool _probeStarted;
    private double _probeWaitAt = -1;
    private double _probeStartedAt = -1;
    private ulong _peerSenderId;
    private int _preAudienceStartedSongs;
    private int _preAudienceStoppedSongs;
    private int _audienceStartedSongs;
    private int _audienceStoppedSongs;
    private bool _remoteSongObserved;
    private bool _remoteInstrumentCorrect;
    private bool _remoteScheduledSeen;
    private int _remoteScheduledNotes;
    private string _remoteDetail = "";
    private string _remotePeerId = "";
    private string _remoteInstrument = "";
    private string _expectedRemoteInstrument = "";
    private bool _localSessionPreserved;
    private bool _localStillLearnAfterStop;
    private bool _listenerPolicyApplied;
    private bool _policyChecked;
    private float _policyBaseGain = -1, _policyGlobalMuteGain = -1, _policyPeerMuteGain = -1, _policyCombatMuteGain = -1, _policyRestoredGain = -1;
    private string _policyDetail = "";
    private bool _stopSent;
    private double _stopSentAt = -1;
    private bool _remoteStopReceived;
    private bool _connectionEstablished;
    private bool _remoteStopAudienceObserved;
    private int _recvSongStops;
    private bool _remoteStopWireOk;
    private string _lastStop = "";

    private readonly List<string> _errors = new();
    private readonly List<string> _warnings = new();

    // =====================================================================================
    //  安装
    // =====================================================================================

    /// <summary>mod 初始化时调用；只有命令行给了 <c>--mp-driver</c> 才真正挂载。</summary>
    public static void Install()
    {
        if (_s_instance != null && GodotObject.IsInstanceValid(_s_instance)) return;
        if (!CommandLineHelper.HasArg(FlagArg)) return;

        var tree = Engine.GetMainLoop() as SceneTree;
        if (tree == null)
        {
            GD.PushError($"{SpireInstrumentMod.LogTag} [MPTEST] SceneTree unavailable; driver not installed.");
            return;
        }

        var node = new MpTestDriver { Name = "SpireInstrumentMpTestDriver" };
        _s_instance = node;

        if (tree.Root != null)
        {
            tree.Root.CallDeferred(Node.MethodName.AddChild, node);
            return;
        }

        // 与 PanelHost.Install 同样的兜底：根节点还没就绪时逐帧重试
        void Retry()
        {
            if (tree.Root == null) return;
            tree.ProcessFrame -= Retry;
            tree.Root.CallDeferred(Node.MethodName.AddChild, node);
        }
        tree.ProcessFrame += Retry;
    }

    /// <summary>Harmony 补丁回调：游戏自己 new 出网络服务时立刻抓住实例（真实房间路径）。</summary>
    internal static void CaptureService(INetGameService service, string kind)
    {
        if (service == null) return;
        if (ReferenceEquals(_captured, service)) return;

        _captured = service;
        _captureSource = "harmony";
        _captureKind = kind;
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] network service captured via harmony ({kind})");
    }

    public override void _Ready()
    {
        // 启动/加载阶段游戏可能暂停 SceneTree（SelfTest 改用 SceneTreeTimer 就是因此）；
        // 驱动必须继续走，否则 --mp-* 超时全都不计时。
        ProcessMode = ProcessModeEnum.Always;

        try
        {
            ReadConfig();
            _outgoingSong = BuildTestSong(IsHost);
            _expectedSong = BuildTestSong(!IsHost);

            GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] driver start {DriverVersion} " +
                     $"role={_role} mode={_mode} port={_port} clientId={_clientId} " +
                     $"chart={ChartKind} notes={_outgoingSong.Notes.Count} " +
                     $"pid={System.Environment.ProcessId} out={_outDir}");

            if (_errors.Count > 0)
            {
                Fail("invalid configuration: " + string.Join(" | ", _errors));
                return;
            }

            if (_mode == "direct") StartDirectService();
            else ApplyHarmonyPatches();

            WriteJson("RUNNING");
        }
        catch (Exception e)
        {
            _errors.Add($"ready: {e.GetType().Name}: {e.Message}");
            Fail("driver failed to initialize");
        }
    }

    // =====================================================================================
    //  配置
    // =====================================================================================

    private void ReadConfig()
    {
        string mode = (CommandLineHelper.GetValue(FlagArg) ?? "game").Trim().ToLowerInvariant();
        _mode = mode.Length == 0 ? "game" : mode;

        string role = (CommandLineHelper.GetValue("mp-role") ?? "").Trim().ToLowerInvariant();
        _role = role.Length == 0 ? InferRoleFromFastMp() : role;
        _campfire = CommandLineHelper.HasArg("mp-campfire");

        _outDir = CommandLineHelper.GetValue("mp-out") ?? DefaultOutDir;
        _port = ParseUShort(CommandLineHelper.GetValue("mp-port"), DefaultPort);
        _clientId = ParseUlong(CommandLineHelper.GetValue("clientId"), DefaultClientId);
        _address = CommandLineHelper.GetValue("mp-host") ?? "127.0.0.1";
        _connectTimeout = ParseDouble(CommandLineHelper.GetValue("mp-connect-timeout"), _connectTimeout);
        _recvTimeout = ParseDouble(CommandLineHelper.GetValue("mp-recv-timeout"), _recvTimeout);
        _readyGrace = ParseDouble(CommandLineHelper.GetValue("mp-ready-grace"), _readyGrace);
        _linger = ParseDouble(CommandLineHelper.GetValue("mp-linger"), _linger);

        if (_mode != "game" && _mode != "direct") _errors.Add($"invalid {FlagArg}='{_mode}' (expected game|direct)");
        if (_role != "host" && _role != "join") _errors.Add($"invalid mp-role='{_role}' (expected host|join)");

        // 服务层覆盖模式没有游戏大厅，peer 的 ready 标记只能由驱动自己按大厅同一公开接口设置
        if (_mode == "direct") _readyGrace = 0;

        try { Directory.CreateDirectory(_outDir); }
        catch (Exception e) { _warnings.Add($"out dir '{_outDir}' unavailable: {e.Message}"); }
    }

    private static string InferRoleFromFastMp()
    {
        string fast = (CommandLineHelper.GetValue("fastmp") ?? "").Trim().ToLowerInvariant();
        if (fast.StartsWith("join")) return "join";
        return "host";
    }

    private static ushort ParseUShort(string? text, ushort fallback)
        => ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort v) && v > 0 ? v : fallback;

    private static ulong ParseUlong(string? text, ulong fallback)
        => ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v) && v > 0 ? v : fallback;

    private static double ParseDouble(string? text, double fallback)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 ? v : fallback;

    // =====================================================================================
    //  服务获取：真实房间（Harmony / 场景扫描）或自建服务
    // =====================================================================================

    private void ApplyHarmonyPatches()
    {
        try
        {
            var harmony = new Harmony("com.jianbao233.spireinstrument.mptest");
            var hostCtor = TestNetService.Constructor<NetHostGameService>();
            var clientCtor = TestNetService.Constructor<NetClientGameService>();
            var hostPostfix = AccessTools.Method(typeof(MpTestHarmony), nameof(MpTestHarmony.AfterHostCtor));
            var clientPostfix = AccessTools.Method(typeof(MpTestHarmony), nameof(MpTestHarmony.AfterClientCtor));

            bool patched = false;
            if (hostCtor != null && hostPostfix != null)
            {
                harmony.Patch(hostCtor, postfix: new HarmonyMethod(hostPostfix));
                patched = true;
            }
            else
            {
                _warnings.Add("harmony: NetHostGameService(PeerVersionInfo) ctor not found");
            }

            if (clientCtor != null && clientPostfix != null)
            {
                harmony.Patch(clientCtor, postfix: new HarmonyMethod(clientPostfix));
                patched = true;
            }
            else
            {
                _warnings.Add("harmony: NetClientGameService(PeerVersionInfo) ctor not found");
            }

            _harmonyPatched = patched;
            GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] harmony patches applied={patched}");
        }
        catch (Exception e)
        {
            _warnings.Add($"harmony patch failed: {e.GetType().Name}: {e.Message}");
            GD.PushWarning($"{SpireInstrumentMod.LogTag} [MPTEST] harmony patch failed: {e.Message}");
        }
    }

    private void StartDirectService()
    {
        if (IsHost)
        {
            var host = TestNetService.Create<NetHostGameService>();
            _ownHost = host;
            _ownService = host;
            var err = host.StartENetHost(_port, 4);
            if (err != null) _errors.Add($"StartENetHost({_port}) failed: {err}");
            else GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] direct host listening on {_address}:{_port}");
            return;
        }

        var client = TestNetService.Create<NetClientGameService>();
        _ownClient = client;
        _ownService = client;
        var enet = new ENetClient(client);
        _ownEnet = enet;
        client.Initialize(enet, PlatformType.None);
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] direct client connecting to {_address}:{_port} as netId={_clientId}");
        _ = ConnectDirectClientAsync(enet);
    }

    private async Task ConnectDirectClientAsync(ENetClient enet)
    {
        try
        {
            var err = await enet.ConnectToHost(_clientId, _address, _port);
            if (err != null) _errors.Add($"direct client connect failed: {err}");
            else GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] direct client connected as netId={_clientId}");
        }
        catch (Exception e)
        {
            _errors.Add($"direct client connect exception: {e.GetType().Name}: {e.Message}");
        }
    }

    private INetGameService? ResolveService()
    {
        if (_mode == "direct") return _ownService;
        if (_captured != null) return _captured;

        if (_elapsed < _nextScan) return null;
        _nextScan = _elapsed + ScanInterval;

        var found = TryRunManagerService();
        if (found != null)
        {
            RecordCapture(found, "runmanager");
            return found;
        }

        found = DiscoverFromSceneTree();
        if (found != null)
        {
            RecordCapture(found, "scene-scan");
            return found;
        }

        return null;
    }

    private void RecordCapture(INetGameService service, string source)
    {
        _captured = service;
        _captureSource = source;
        _captureKind = service is INetHostGameService ? "host" : "client";
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] network service captured via {source} ({_captureKind})");
    }

    private static INetGameService? TryRunManagerService()
    {
        try { return RunManager.Instance?.NetService; }
        catch { return null; }
    }

    /// <summary>兜底：从场景树里找大厅/选人界面持有的网络服务（Harmony 不可用或类型签名变了时用）。</summary>
    private INetGameService? DiscoverFromSceneTree()
    {
        try
        {
            var root = GetTree()?.Root;
            if (root == null) return null;
            // 只认"已经连上"的服务，避免把过期界面上的死实例锁成结果
            return ScanNodeForService(root, 0);
        }
        catch (Exception e)
        {
            _warnings.Add($"scene scan failed: {e.Message}");
            return null;
        }
    }

    private static INetGameService? ScanNodeForService(Node node, int depth)
    {
        if (node == null || depth > 12) return null;
        if (!GodotObject.IsInstanceValid(node)) return null;

        try
        {
            foreach (var field in node.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object? value;
                try { value = field.GetValue(node); }
                catch { continue; }

                var service = ExtractNetService(value);
                if (service is { IsConnected: true }) return service;
            }
        }
        catch { /* 个别节点反射失败不影响整体 */ }

        foreach (Node child in node.GetChildren())
        {
            var found = ScanNodeForService(child, depth + 1);
            if (found != null) return found;
        }
        return null;
    }

    private static INetGameService? ExtractNetService(object? holder)
    {
        if (holder == null || holder is string) return null;
        try
        {
            var property = holder.GetType().GetProperty("NetService", BindingFlags.Instance | BindingFlags.Public);
            if (property != null && property.GetValue(holder) is INetGameService service) return service;
        }
        catch { /* 属性不可读 */ }
        return null;
    }

    // =====================================================================================
    //  主循环
    // =====================================================================================

    public override void _Process(double delta)
    {
        _elapsed += delta;   // 必须在退出检查之前推进，否则定了退出时刻就再也到不了

        if (_quitAt >= 0)
        {
            if (_elapsed >= _quitAt)
            {
                _quitAt = -1;
                try { GetTree()?.Quit(_quitCode); }
                catch { /* 已经在退出流程 */ }
            }
            return;
        }

        if (_phase == Phase.Finished) return;

        try { Tick(); }
        catch (Exception e) { Fail($"tick: {e.GetType().Name}: {e.Message}"); }
    }

    private void Tick()
    {
        _service = ResolveService();

        if (_service != null)
        {
            // 先订阅再交换消息。game 的网络发现、注册、更新均由面板负责。
            if (!_probeStarted) EnsureProbe();

            if (_mode == "direct" && _net != null)
            {
                _net.ServiceOverride = _service;
                _net.Update();
                _service.Update();
            }

            if (IsHost) UpdateHostPeer();
        }

        double since = _elapsed - _phaseAt;

        switch (_phase)
        {
            case Phase.WaitService:
                if (!ServiceReady()) break;
                _connectionEstablished = _service?.IsConnected == true;
                if (!EnsureProbe()) break;
                _phase = Phase.Exchange;
                _phaseAt = _elapsed;
                GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] connected; exchanging payloads " +
                         $"(source={(string.IsNullOrEmpty(_captureSource) ? "direct" : _captureSource)} peer={_peerId})");
                break;

            case Phase.Exchange:
                if (since >= 0.00 && !_sentState) { _sentState = true; _net?.SendPerformerState(RoleInst, RoleOctave, RoleTranspose, RolePlayMode, RoleSnap); }
                if (since >= 0.25 && !_sentOn) { _sentOn = true; _net?.SendNote(true, RoleMidi, 0.85f); }
                if (since >= 0.50 && !_sentOff) { _sentOff = true; _net?.SendNote(false, RoleMidi, 0.85f); }
                if (since >= 0.75 && !_sentSong) { _sentSong = true; _net?.SendSong(_outgoingSong, LeadSeconds); }
                // reaction 放在最后：它是最轻的一类消息，等前三类都已发出后再验，失败时归因更清楚
                if (since >= 0.90 && !_sentReaction) { _sentReaction = true; _net?.SendReaction((byte)RoleReaction); }
                if (since >= 1.10)
                {
                    _phase = Phase.Await;
                    _phaseAt = _elapsed;
                    _nextResendAt = _elapsed + ResendInterval;
                    GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] payloads sent " +
                             $"(sentNotes={_net?.SentNotes} sentSongs={_net?.SentSongs} " +
                             $"sentReactions={_net?.SentReactions} reaction={ReactionName((byte)RoleReaction)}); awaiting peer");
                }
                break;

            case Phase.Await:
                ObserveBusiness();
                if (AllSatisfied())
                {
                    _phase = Phase.Business;
                    _phaseAt = _elapsed;
                    // 不重置 _preAudienceStoppedSongs：对端可能比本端更早进入 Business 并已发 stop，
                    // 重置会吞掉那一帧的 StoppedSongs 增量，导致 RemoteStopOk 永远等不到观测标记。
                    GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] all peer payloads observed; " +
                             $"entering business isolation checks (audienceStarted={_probeAudience?.StartedSongs} " +
                             $"remoteSong={_remoteSongObserved} remoteInst={_remoteInstrumentCorrect})");
                    break;
                }
                if (_elapsed >= _nextResendAt && _resends < MaxResends)
                {
                    _resends++;
                    _nextResendAt = _elapsed + ResendInterval;
                    SendAllPayloads();
                    GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] resend #{_resends} " +
                             $"(recvNotes={_recvNotes} recvStates={_recvStates} recvSongs={_recvSongs} " +
                             $"recvReactions={_recvReactions})");
                }
                if (since > _recvTimeout) Fail(MissingSummary());
                break;

            case Phase.Business:
                ObserveBusiness();
                if (!_policyChecked && _remoteSongObserved)
                    RunListenerPolicyChecks();

                // 先让对端真的开始调度音符，再发 stop；如果对端播放器因平台差异没有调度，
                // 3s 后也必须发 stop，避免两端互相等待造成握手死锁。
                // Both receivers need time to pass their own lead-in before either side stops the other.
                if (!_stopSent && ((since >= 1.2 && _remoteScheduledSeen) || since >= 3.0))
                    SendStopOnce();

                if (_stopSent && RemoteStopOk())
                {
                    _remoteStopReceived = true;
                    _localSessionPreserved = LocalLearnPreserved();
                    _localStillLearnAfterStop = _localSessionPreserved;
                    if (_remoteInstrumentCorrect && _listenerPolicyApplied && _localSessionPreserved)
                    {
                        _phase = Phase.Linger;
                        _phaseAt = _elapsed;
                        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] business isolation verified " +
                                 $"(localLearn={_localSessionPreserved} remoteInst={_remoteInstrumentCorrect} " +
                                 $"policy={_listenerPolicyApplied} remoteStop={_remoteStopReceived}); lingering {_linger:0.#}s");
                    }
                    else
                    {
                        Fail("business: " + BusinessMissingSummary());
                    }
                    break;
                }

                if (_stopSent && _elapsed - _stopSentAt > 8)
                    Fail("business: remote stop not observed within 8s; " + BusinessMissingSummary());
                else if (since > _recvTimeout)
                    Fail("business timeout: " + BusinessMissingSummary());
                break;

            case Phase.Linger:
                if (since >= _linger) Finish(true, "");
                break;
        }

        if (_phase != Phase.Finished && _elapsed > _connectTimeout + _recvTimeout + 60) Fail("hard timeout");

        if (_elapsed >= _nextJsonAt)
        {
            _nextJsonAt = _elapsed + 0.5;
            WriteJson(_phase == Phase.Finished ? _result : "RUNNING");
        }
    }

    private bool ServiceReady()
    {
        if (_service == null)
        {
            if (_elapsed > _connectTimeout)
                Fail($"network service never captured within {_connectTimeout:0}s " +
                     $"(mode={_mode} harmonyPatched={_harmonyPatched} warnings='{string.Join(" | ", _warnings)}')");
            return false;
        }

        if (_mode == "game" && _net is not { ServiceOverride: null, HandlersRegistered: true, IsConnected: true })
        {
            if (_elapsed > _connectTimeout) Fail("panel network not connected to game lobby");
            return false;
        }

        if (!IsHost)
        {
            if (!_service.IsConnected)
            {
                if (_elapsed > _connectTimeout) Fail($"client never connected to host within {_connectTimeout:0}s");
                return false;
            }
            return true;
        }

        if (_peerId == 0)
        {
            if (_elapsed > _connectTimeout) Fail($"no client joined the host within {_connectTimeout:0}s");
            return false;
        }

        if (!_peerReady)
        {
            // 真实房间：peer 的转发标记由游戏大厅在收到 ClientLobbyJoinRequestMessage 时设置
            // （StartRunLobby.cs:272）。给足时间，超时才由驱动按同一个公开接口补设。
            if (_elapsed - _peerSeenAt < _readyGrace) return false;
            ForcePeerReady();
            if (!_peerReady) return false;
        }

        // 原生大厅允许转发时，JoinFlow 可能尚未把客机交给选人界面。
        // 收到客机面板自己的初始公告后才模拟玩家按键，避免向未装好处理器的客机发曲。
        if (_mode == "game" && _recvStates == 0)
        {
            if (_elapsed > _connectTimeout) Fail("no initial announcement from the client panel");
            return false;
        }
        return true;
    }

    private void UpdateHostPeer()
    {
        if (_service is not NetHostGameService host) return;
        if (!host.IsConnected) return;

        var peers = host.ConnectedPeers;
        if (peers == null || peers.Count == 0) return;

        if (_peerId == 0)
        {
            _peerId = peers[0].peerId;
            _peerSeenAt = _elapsed;
            GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] peer connected: id={_peerId} peers={peers.Count}");
        }

        foreach (var peer in peers)
        {
            if (peer.peerId != _peerId) continue;
            if (peer.readyForBroadcasting && !_peerReady)
            {
                _peerReady = true;
                if (!_peerReadyForced) _peerReadyByGame = true;
                GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] peer {_peerId} readyForBroadcasting " +
                         $"(byGame={_peerReadyByGame} forced={_peerReadyForced})");
            }
            break;
        }
    }

    private void ForcePeerReady()
    {
        if (_service is not NetHostGameService host) return;
        try
        {
            host.SetPeerReadyForBroadcasting(_peerId);
            _peerReadyForced = true;
            _peerReady = true;
            _warnings.Add("peer ready flag was set by the driver (game lobby did not set it within grace)");
            GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] peer {_peerId} marked ready by driver");
        }
        catch (Exception e)
        {
            _warnings.Add($"SetPeerReadyForBroadcasting failed: {e.Message}");
        }
    }

    // =====================================================================================
    //  业务隔离探针：本地 Learn 播放器 + 独立 AudienceSession
    // =====================================================================================
    //
    // 传输层只证明“消息到了”。这里再证明“到了之后各走各的业务路径”：
    //   * game 必须由 PanelHost 的真实 AudienceSession 接收并启动对端曲目；
    //   * 驱动新建自己的 SongPlayer（owner=probe-local），先开始一首本地长 Learn 曲作为基线；
    //   * 对端 stop 到达后，只应停 AudienceSession 的对端播放器，本地 Learn 必须仍在播放；
    //   * 全局静音 / 按人静音 / 战斗静音必须统一经过 AudiencePolicy，实测对端 peer 的 Gain。

    private bool EnsureProbe()
    {
        if (_probeStarted) return true;
        if (_probeWaitAt < 0) _probeWaitAt = _elapsed;

        var panel = PanelHost.Instance;
        var audio = panel?.Audio;
        if (audio == null || !GodotObject.IsInstanceValid(audio) || !audio.IsInsideTree()
            || (_mode == "game" && (panel?.Network == null || panel.Session == null)))
        {
            if (_elapsed - _probeWaitAt > 10)
                Fail("business probe: PanelHost unavailable within 10s");
            return false;
        }

        try
        {
            string localInstrumentId = InstrumentLibrary.GetAt(RoleInst).Id;
            if (_mode == "game")
            {
                _net = panel!.Network!;
                _probeAudience = panel.Session!.Audience;
            }
            else
            {
                _net = new InstrumentNet();
                _probeAudience = new AudienceSession(audio, _net)
                {
                    Name = "MpTestProbeAudience",
                    CombatOverride = false,
                };
                AddChild(_probeAudience);
            }
            _net.NoteReceived += OnNoteReceived;
            _net.SongReceived += OnSongReceived;
            _net.PerformerStateReceived += OnPerformerStateReceived;
            _net.ReactionReceived += OnReactionReceived;

            _probeLocal = new SongPlayer(audio, ProbeLocalOwner) { Name = "MpTestProbeLocalSong" };
            AddChild(_probeLocal);

            var localSong = BuildLocalLearnSong();
            _probeLocal.Start(localSong, PlayMode.Learn, localInstrumentId, 0.05);
            _probeLocalSongRef = _probeLocal.Current;
            _probeLocalSongName = localSong.Name;

            _probeStarted = true;
            _probeStartedAt = _elapsed;
            _preAudienceStartedSongs = _probeAudience.StartedSongs;
            _preAudienceStoppedSongs = _probeAudience.StoppedSongs;

            GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] business probe ready: " +
                     $"localOwner={ProbeLocalOwner} localSong='{_probeLocalSongName}' " +
                     $"localInst={localInstrumentId} localMode={_probeLocal.Mode} " +
                     $"audience='{_probeAudience.Name}' panel={_mode == "game"}");
            return true;
        }
        catch (Exception e)
        {
            Fail($"business probe setup failed: {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    /// <summary>本地基线曲：足够长，保证业务阶段不会被自然放完（自然结束会让“本地仍活着”失去意义）。</summary>
    private Song BuildLocalLearnSong()
    {
        var song = new Song
        {
            Name = $"mp-{_role}-local-learn-baseline",
            Imported = true,
        };
        // 900s > 驱动 hard timeout（connect 120 + recv 30 + 60），避免慢握手时基线曲自然播完。
        for (int i = 0; i < 900; i += 15)
        {
            int midi = 60 + (i % 5);
            song.Notes.Add(new SongNote
            {
                Time = i,
                Midi = midi,
                KeyMidi = midi,
                Duration = 0.9,
                Velocity = 0.5f,
            });
        }
        song.Duration = 900.0;
        return song;
    }

    /// <summary>业务侧观测：真实收到对端 SongSync 后，AudienceSession 是否启动了独立对端播放器。</summary>
    private void ObserveBusiness()
    {
        if (_probeAudience == null) return;

        _audienceStartedSongs = _probeAudience.StartedSongs;
        _audienceStoppedSongs = _probeAudience.StoppedSongs;
        if (_audienceStoppedSongs > _preAudienceStoppedSongs) _remoteStopAudienceObserved = true;

        if (_peerSenderId == 0) return;
        if (!_probeAudience.Peers.TryGetValue(_peerSenderId, out var peer)) return;

        _remotePeerId = peer.Id.ToString(CultureInfo.InvariantCulture);
        _remoteInstrument = peer.InstrumentId;
        _expectedRemoteInstrument = InstrumentLibrary.GetAt(PeerInst).Id;
        _remoteScheduledNotes = peer.Player.ScheduledNotes;
        if (peer.Player.ScheduledNotes > 0) _remoteScheduledSeen = true;

        bool started = _probeAudience.StartedSongs > _preAudienceStartedSongs;
        if (started || peer.SongName.Length > 0)
        {
            _remoteDetail = $"started={_probeAudience.StartedSongs} stopped={_probeAudience.StoppedSongs} " +
                            $"sender={_peerSenderId} peer={peer.Id} song='{peer.SongName}' " +
                            $"peerInst={peer.InstrumentId} playerInst={peer.Player.InstrumentId} " +
                            $"expectedInst={_expectedRemoteInstrument} mode={peer.Player.Mode} " +
                            $"playing={peer.Player.IsPlaying} current='{peer.Player.Current?.Name}'";
        }

        if (!started) return;

        bool instrumentOk = peer.InstrumentId == _expectedRemoteInstrument
                            && peer.Player.InstrumentId == _expectedRemoteInstrument;
        bool active = peer.Player.Current != null
                      && peer.Player.Mode == PlayMode.Auto
                      && peer.Player.IsPlaying;
        bool songOk = peer.SongName == PeerSongName
                      && peer.Player.Current?.Name == PeerSongName;

        if (instrumentOk && active && songOk)
        {
            if (!_remoteSongObserved)
            {
                GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] audience business observed: " +
                         $"peer={peer.Id} song='{peer.SongName}' inst={peer.InstrumentId} " +
                         $"mode={peer.Player.Mode} player='{peer.Player.Name}' owner='{peer.Player.VoiceOwner}'");
            }
            _remoteSongObserved = true;
            _remoteInstrumentCorrect = true;
            if (_mode == "game" && _net is { ServiceOverride: null, HandlersRegistered: true, IsConnected: true }
                && ReferenceEquals(_net, PanelHost.Instance?.Network)
                && ReferenceEquals(_probeAudience, PanelHost.Instance?.Session?.Audience)
                && _songFieldsOk && _remoteScheduledSeen)
                _panelPlaybackObserved = true;
        }
    }

    /// <summary>
    /// 用真实收到的对端 peer 验证三种静音都走 AudiencePolicy，并且恢复后回到音量值。
    /// 直接写 Data（不 MarkDirty）并在同一帧 finally 恢复，避免污染玩家设置。
    /// </summary>
    private void RunListenerPolicyChecks()
    {
        _policyChecked = true;
        if (_probeAudience == null || _peerSenderId == 0)
        {
            _policyDetail = "probe audience or peer sender unavailable";
            return;
        }
        if (!_probeAudience.Peers.TryGetValue(_peerSenderId, out var peer))
        {
            _policyDetail = $"peer {_peerSenderId} not present in probe audience";
            return;
        }

        var data = ModSettings.Data;
        int oldVolume = data.AudienceVolumePercent;
        bool oldMuteAll = data.MuteAudience;
        bool oldMuteCombat = data.MuteAudienceInCombat;
        bool? oldCombat = _probeAudience.CombatOverride;
        const int probeVolume = 73;
        const float expected = probeVolume / 100f;
        bool ok = true;
        string failure = "";

        try
        {
            data.AudienceVolumePercent = probeVolume;
            data.MuteAudience = false;
            data.MuteAudienceInCombat = false;
            _probeAudience.CombatOverride = false;
            _probeAudience.SetMuted(_peerSenderId, false);
            _probeAudience._Process(0);
            _policyBaseGain = peer.Gain;
            if (!Near(_policyBaseGain, expected)) { ok = false; failure += $"base={_policyBaseGain:0.###};"; }

            data.MuteAudience = true;
            _probeAudience._Process(0);
            _policyGlobalMuteGain = peer.Gain;
            if (!Near(_policyGlobalMuteGain, 0f)) { ok = false; failure += $"globalMute={_policyGlobalMuteGain:0.###};"; }

            data.MuteAudience = false;
            _probeAudience._Process(0);
            _policyRestoredGain = peer.Gain;
            if (!Near(_policyRestoredGain, expected)) { ok = false; failure += $"globalRestore={_policyRestoredGain:0.###};"; }

            _probeAudience.SetMuted(_peerSenderId, true);
            _policyPeerMuteGain = peer.Gain;
            if (!Near(_policyPeerMuteGain, 0f)) { ok = false; failure += $"peerMute={_policyPeerMuteGain:0.###};"; }
            _probeAudience.SetMuted(_peerSenderId, false);
            _probeAudience._Process(0);
            if (!Near(peer.Gain, expected)) { ok = false; failure += $"peerRestore={peer.Gain:0.###};"; }

            data.MuteAudienceInCombat = true;
            _probeAudience.CombatOverride = true;
            _probeAudience._Process(0);
            _policyCombatMuteGain = peer.Gain;
            if (!Near(_policyCombatMuteGain, 0f)) { ok = false; failure += $"combatMute={_policyCombatMuteGain:0.###};"; }

            // 同一个战斗静音开关，离开战斗后必须恢复：证明策略用的是“当前是否战斗”，不是永久静音。
            _probeAudience.CombatOverride = false;
            _probeAudience._Process(0);
            if (!Near(peer.Gain, expected)) { ok = false; failure += $"combatRestore={peer.Gain:0.###};"; }
        }
        catch (Exception e)
        {
            ok = false;
            failure += $"exception={e.GetType().Name}:{e.Message};";
        }
        finally
        {
            data.AudienceVolumePercent = oldVolume;
            data.MuteAudience = oldMuteAll;
            data.MuteAudienceInCombat = oldMuteCombat;
            _probeAudience.CombatOverride = oldCombat;
            try
            {
                _probeAudience.SetMuted(_peerSenderId, false);
                _probeAudience._Process(0);
            }
            catch { }
        }

        _listenerPolicyApplied = ok;
        _policyDetail = $"peer={_peerSenderId} expected={expected:0.###} base={_policyBaseGain:0.###} " +
                        $"globalMute={_policyGlobalMuteGain:0.###} globalRestore={_policyRestoredGain:0.###} " +
                        $"peerMute={_policyPeerMuteGain:0.###} combatMute={_policyCombatMuteGain:0.###} " +
                        $"restored={peer.Gain:0.###}" + (failure.Length == 0 ? "" : $" failures={failure}");
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] listener policy applied={ok} {_policyDetail}");
    }

    private static bool Near(float actual, float expected) => Math.Abs(actual - expected) < 0.005f;

    /// <summary>本地 Learn 会话是否仍在、且仍是驱动自己起的那一首（没有被远端 SongSync 改写）。</summary>
    private bool LocalLearnPreserved()
    {
        if (_probeLocal == null || _probeLocalSongRef == null) return false;
        if (!GodotObject.IsInstanceValid(_probeLocal)) return false;
        return _probeLocal.IsPlaying
               && ReferenceEquals(_probeLocal.Current, _probeLocalSongRef)
               && _probeLocal.Mode == PlayMode.Learn
               && _probeLocal.Judge != null
               && _probeLocal.Current?.Name == _probeLocalSongName
               && _probeLocal.VoiceOwner == ProbeLocalOwner;
    }

    private string LocalLearnDetail()
    {
        if (_probeLocal == null) return "localProbe=null";
        return $"playing={_probeLocal.IsPlaying} mode={_probeLocal.Mode} judge={_probeLocal.Judge != null} " +
               $"owner='{_probeLocal.VoiceOwner}' current='{_probeLocal.Current?.Name}' " +
               $"baseline='{_probeLocalSongName}' sameRef={ReferenceEquals(_probeLocal.Current, _probeLocalSongRef)}";
    }

    private void SendStopOnce()
    {
        if (_stopSent) return;
        _stopSent = true;
        _stopSentAt = _elapsed;
        _net?.SendSongStop();
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] sending empty-chart SongSync (stop) to peer; " +
                 $"localLearn={LocalLearnPreserved()} audienceStarted={_probeAudience?.StartedSongs} " +
                 $"scheduled={_remoteScheduledNotes}");
    }

    /// <summary>对端 stop 已真实跨网络到达，并且只停了 AudienceSession 的对端播放器。</summary>
    private bool RemoteStopOk()
    {
        if (_recvSongStops < 1 || !_remoteStopWireOk || !_remoteStopAudienceObserved) return false;
        if (_probeAudience == null || _peerSenderId == 0) return false;
        if (!_probeAudience.Peers.TryGetValue(_peerSenderId, out var peer)) return false;
        return peer.SongName.Length == 0 && !peer.Player.IsPlaying;
    }

    private bool BusinessSatisfied()
        => _remoteSongObserved
           && (_mode != "game" || _panelPlaybackObserved)
           && _remoteScheduledSeen
           && _remoteInstrumentCorrect
           && _listenerPolicyApplied
           && _localSessionPreserved
           && _remoteStopReceived
           && _recvSongStops > 0
           && _remoteStopWireOk;

    private string BusinessMissingSummary()
    {
        var sb = new StringBuilder();
        if (!_remoteSongObserved) sb.Append($"remoteSongUnobserved({_remoteDetail});");
        if (_mode == "game" && !_panelPlaybackObserved) sb.Append("panelPlaybackNotObserved;");
        if (!_remoteInstrumentCorrect) sb.Append($"remoteInstrumentMismatch({_remoteDetail});");
        if (!_listenerPolicyApplied) sb.Append($"listenerPolicy({_policyDetail});");
        if (!_localSessionPreserved) sb.Append($"localLearnNotPreserved({LocalLearnDetail()});");
        if (!_remoteStopReceived)
            sb.Append($"remoteStop(recvStops={_recvSongStops} wireOk={_remoteStopWireOk} " +
                      $"audienceStop={_remoteStopAudienceObserved} lastStop='{_lastStop}');");
        return sb.Length == 0 ? "none" : sb.ToString();
    }

    // =====================================================================================
    //  收发与断言
    // =====================================================================================

    private void SendAllPayloads()
    {
        if (_net == null) return;
        _net.SendPerformerState(RoleInst, RoleOctave, RoleTranspose, RolePlayMode, RoleSnap);
        _net.SendNote(true, RoleMidi, 0.85f);
        _net.SendNote(false, RoleMidi, 0.85f);
        _net.SendSong(_outgoingSong, LeadSeconds);
        _net.SendReaction((byte)RoleReaction);
    }

    private void OnNoteReceived(NoteMessage message, ulong senderId)
    {
        _recvNotes++;
        if (message.Kind == NoteMessage.KindOn) _recvNoteOn++;
        else if (message.Kind == NoteMessage.KindOff) _recvNoteOff++;

        bool sameMidi = message.KeyIndex == (byte)PeerMidi;
        if (sameMidi) _noteMidiOk = true;
        if (sameMidi && message.Kind == NoteMessage.KindOff) _keyReleaseOk = true;

        _lastNote = $"kind={(message.Kind == NoteMessage.KindOn ? "on" : "off")} midi={message.KeyIndex} v={message.Velocity} seq={message.Seq} from={senderId}";
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] note received: {_lastNote}");
    }

    private void OnPerformerStateReceived(PerformerStateMessage message, ulong senderId)
    {
        _recvStates++;
        _peerSenderId = senderId;
        _lastState = $"inst={message.InstIndex} oct={message.Octave} tr={message.Transpose} mode={message.PlayMode} snap={message.Snap} from={senderId}";

        if (message.InstIndex == (byte)PeerInst
            && message.Octave == (byte)PeerOctave
            && message.Transpose == (sbyte)PeerTranspose
            && message.PlayMode == (byte)PeerPlayMode
            && message.Snap == PeerSnap)
        {
            _performerFieldsOk = true;
        }

        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] performer state received: {_lastState}");
    }

    private void OnSongReceived(SongSyncMessage message, ulong senderId)
    {
        _recvSongs++;
        _peerSenderId = senderId;

        // 空曲谱 = SendSongStop：只允许停对端监听，必须和真实曲目分开记账。
        if (message.Notes == null || message.Notes.Count == 0)
        {
            _recvSongStops++;
            _remoteStopWireOk = string.IsNullOrEmpty(message.Name)
                                && Math.Abs(message.LeadSeconds) < 0.01f;
            _lastStop = $"notes=0 lead={message.LeadSeconds} name='{message.Name}' from={senderId}";
            GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] song stop received: {_lastStop} " +
                     $"wireOk={_remoteStopWireOk} audienceStopped={_probeAudience?.StoppedSongs}");
            return;
        }

        _lastSong = $"{message} from={senderId}";
        var want = _expectedSong.Notes;
        _verifiedNotes = 0;
        if (message.Name == PeerSongName && message.Notes.Count == want.Count
            && Math.Abs(message.LeadSeconds - LeadSeconds) < 0.0005f)
        {
            // SI3 时值精度为毫秒。传输用 float 秒，小于半毫秒的误差视作同一刻。
            for (int i = 0; i < want.Count; i++)
            {
                var wire = message.Notes[i];
                var note = want[i];
                if (wire.Midi != note.Midi || wire.Velocity != Math.Round(note.Velocity * 127f)
                    || !(Math.Abs(wire.Time - note.Time) < 0.0005)
                    || !(Math.Abs(wire.Duration - note.Duration) < 0.0005))
                    break;
                _verifiedNotes++;
            }
        }
        _songFieldsOk = _verifiedNotes > 0 && _verifiedNotes == want.Count;
        if (!_songFieldsOk) _errors.Add($"chart={ChartKind} expected='{PeerSongName}' matched={_verifiedNotes}/{want.Count} {_lastSong}");
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] song received: {_lastSong} chart={ChartKind} " +
                 $"verified={_verifiedNotes}/{want.Count} fieldsOk={_songFieldsOk}");
    }

    /// <summary>
    /// ReactionMessage 验收：两端发**不同**的 kind（host=Clap / join=Cheer），
    /// 所以"收到的 kind 等于对端的 kind"同时证明三件事：方向没反、字段没串、消息真的过了序列化。
    /// </summary>
    private void OnReactionReceived(ReactionMessage message, ulong senderId)
    {
        _recvReactions++;
        _lastReaction = $"kind={ReactionName(message.Kind)}({message.Kind}) from={senderId}";

        bool fieldsOk = message.Kind == (byte)PeerReaction;

        if (fieldsOk) _reactionFieldsOk = true;
        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] reaction received: {_lastReaction} fieldsOk={fieldsOk}");
    }

    private static string ReactionName(byte kind) => kind switch
    {
        ReactionMessage.Clap => "clap",
        ReactionMessage.Cheer => "cheer",
        ReactionMessage.Heart => "heart",
        _ => $"unknown:{kind}",
    };

    private bool AllSatisfied()
    {
        if (_errors.Count > 0) return false;
        if (_net == null || _net.SentNotes < 2 || _net.SentSongs < 1 || _net.SentReactions < 1) return false;
        if (_recvNoteOn < 1 || _recvNoteOff < 1) return false;   // 按下 + 松开（按键释放）
        if (!_noteMidiOk || !_keyReleaseOk) return false;        // 收到的是**对端**的音高
        if (!_performerFieldsOk) return false;
        if (!_songFieldsOk) return false;
        if (_recvReactions < 1 || !_reactionFieldsOk) return false;   // 收到**对端**那个 kind 的 reaction
        return true;
    }

    private string MissingSummary()
    {
        var sb = new StringBuilder();
        if (_net == null) sb.Append("net=null;");
        else if (_net.SentNotes < 2 || _net.SentSongs < 1 || _net.SentReactions < 1)
            sb.Append($"sentNotes={_net.SentNotes},sentSongs={_net.SentSongs},sentReactions={_net.SentReactions};");
        if (_recvNoteOn < 1) sb.Append("missingNoteOn;");
        if (_recvNoteOff < 1) sb.Append("missingNoteOff(keyRelease);");
        if (!_noteMidiOk) sb.Append($"noteMidi!={PeerMidi};");
        else if (!_keyReleaseOk) sb.Append("keyReleaseMidiMismatch;");
        if (_recvStates < 1) sb.Append("missingPerformerState;");
        else if (!_performerFieldsOk) sb.Append($"performerFieldsMismatch({_lastState});");
        if (_recvSongs < 1) sb.Append("missingSongSync;");
        else if (!_songFieldsOk) sb.Append($"songFieldsMismatch({_lastSong});");
        if (_recvReactions < 1) sb.Append("missingReaction;");
        else if (!_reactionFieldsOk) sb.Append($"reactionFieldsMismatch(expect={ReactionName((byte)PeerReaction)} got={_lastReaction});");
        if (_phase == Phase.Business || _stopSent) sb.Append("business:" + BusinessMissingSummary() + ";");
        if (_errors.Count > 0) sb.Append("errors:" + string.Join(" | ", _errors) + ";");
        return "missing: " + (sb.Length == 0 ? "none" : sb.ToString());
    }

    // =====================================================================================
    //  收尾：结果行 + JSON + 退出码
    // =====================================================================================

    private void Fail(string reason) => Finish(false, reason);

    private void Finish(bool pass, string reason)
    {
        if (_phase == Phase.Finished) return;

        if (pass && !AllSatisfied())
        {
            pass = false;
            reason = MissingSummary();
        }

        // 传输全过不等于业务全过：PASS 必须同时满足本地/听众隔离断言。
        if (pass && !BusinessSatisfied())
        {
            pass = false;
            reason = "missing business: " + BusinessMissingSummary();
        }
        if (pass && !LocalLearnPreserved())
        {
            pass = false;
            reason = "local learn player lost at finish: " + LocalLearnDetail();
        }

        _result = pass ? "PASS" : "FAIL";
        _reason = reason ?? "";
        _phase = Phase.Finished;

        GD.Print($"{SpireInstrumentMod.LogTag} [MPTEST] RESULT={_result} role={_role} mode={_mode} reason='{_reason}' " +
                 $"chart={ChartKind} verifiedNotes={_verifiedNotes} panelPlayback={_panelPlaybackObserved} " +
                 $"recvNotes={_recvNotes}(on={_recvNoteOn} off={_recvNoteOff}) recvStates={_recvStates} recvSongs={_recvSongs} " +
                 $"recvReactions={_recvReactions} " +
                 $"localPreserved={_localSessionPreserved} remoteInstOk={_remoteInstrumentCorrect} " +
                 $"policy={_listenerPolicyApplied} remoteStop={_remoteStopReceived} " +
                 $"sentNotes={_net?.SentNotes} sentSongs={_net?.SentSongs} sentReactions={_net?.SentReactions} " +
                 $"source={(string.IsNullOrEmpty(_captureSource) ? "direct" : _captureSource)} peer={_peerId} ready={_peerReady}(byGame={_peerReadyByGame})");

        WriteJson(_result);
        DisconnectQuietly();

        _quitCode = pass ? 0 : 2;
        _quitAt = _elapsed + 1.0;   // 留一点时间把最后一帧写出去 / 让广播落到对端
    }

    private void DisconnectQuietly()
    {
        // 真实房间（game 模式）里这套服务是**游戏的**：在这里替它断线会给对端和自身日志制造
        // 与验收无关的断线噪声，还可能改掉进程退出码。那一层把收尾交给游戏自己的退出流程。
        if (_mode != "direct") return;

        try { _ownEnet?.DisconnectFromHost(NetError.None, now: false); } catch { }
        try { _ownClient?.Disconnect(NetError.None, now: false); } catch { }
        try { _ownHost?.Disconnect(NetError.None, now: false); } catch { }
    }

    public override void _ExitTree()
    {
        if (_net != null)
        {
            _net.NoteReceived -= OnNoteReceived;
            _net.SongReceived -= OnSongReceived;
            _net.PerformerStateReceived -= OnPerformerStateReceived;
            _net.ReactionReceived -= OnReactionReceived;
        }
        DisconnectQuietly();
        if (ReferenceEquals(_s_instance, this)) _s_instance = null;
    }

    private static string DescribeMessageTypeIds()
    {
        try
        {
            int note = MessageTypes.TypeToId<NoteMessage>();
            int song = MessageTypes.TypeToId<SongSyncMessage>();
            int state = MessageTypes.TypeToId<PerformerStateMessage>();
            int reaction = MessageTypes.TypeToId<ReactionMessage>();
            return $"note={note},song={song},state={state},reaction={reaction}";
        }
        catch (Exception e)
        {
            return $"unavailable:{e.GetType().Name}";
        }
    }

    private void WriteJson(string result)
    {
        try
        {
            var lines = new List<string>();
            void Put(string key, object? value) => lines.Add($"  {Quote(key)}: {Lit(value)}");

            Put("driver", DriverVersion);
            Put("result", result);
            Put("reason", _reason);
            Put("role", _role);
            Put("mode", _mode);
            Put("chart", ChartKind);
            Put("outgoingSong", _outgoingSong.Name);
            Put("outgoingNotes", _outgoingSong.Notes.Count);
            Put("expectedNotes", _expectedSong.Notes.Count);
            Put("verifiedNotes", _verifiedNotes);
            Put("panelPlaybackObserved", _panelPlaybackObserved);
            Put("pid", System.Environment.ProcessId);
            Put("outDir", _outDir);
            Put("port", (int)_port);
            Put("clientId", _clientId);
            Put("address", _address);
            Put("modLoaded", true);
            Put("modVersion", typeof(SpireInstrumentMod).Assembly.GetName().Version?.ToString() ?? "");
            Put("modAssembly", SafeAssemblyLocation(typeof(SpireInstrumentMod)));
            Put("msgTypeIds", DescribeMessageTypeIds());
            Put("harmonyPatched", _harmonyPatched);
            Put("serviceSource", _captureSource);
            Put("serviceKind", _captureKind);
            Put("serviceCaptured", _service != null);
            Put("connected", _service?.IsConnected == true);
            Put("connectionEstablished", _connectionEstablished);
            Put("handlersRegistered", _net?.HandlersRegistered == true);
            Put("netDescribe", _net?.Describe() ?? "");
            Put("peerId", _peerId);
            Put("peerConnected", _peerId != 0);
            Put("peerReady", _peerReady);
            Put("peerReadyByGame", _peerReadyByGame);
            Put("peerReadyForced", _peerReadyForced);
            Put("sentNotes", _net?.SentNotes ?? 0);
            Put("sentSongs", _net?.SentSongs ?? 0);
            Put("recvNotes", _recvNotes);
            Put("recvNoteOn", _recvNoteOn);
            Put("recvNoteOff", _recvNoteOff);
            Put("noteMidiOk", _noteMidiOk);
            Put("keyReleaseReceived", _keyReleaseOk);
            Put("recvStates", _recvStates);
            Put("performerFieldsOk", _performerFieldsOk);
            Put("recvSongs", _recvSongs);
            Put("songFieldsOk", _songFieldsOk);
            Put("recvSongStops", _recvSongStops);
            Put("remoteStopWireOk", _remoteStopWireOk);
            Put("lastStop", _lastStop);
            Put("probeStarted", _probeStarted);
            Put("probeLocalOwner", _probeLocal?.VoiceOwner ?? "");
            Put("probeLocalSong", _probeLocalSongName);
            Put("probeLocalMode", _probeLocal?.Mode.ToString() ?? "");
            Put("localSessionPreserved", _localSessionPreserved);
            Put("localStillLearnAfterStop", _localStillLearnAfterStop);
            Put("audienceStartedSongs", _audienceStartedSongs);
            Put("audienceStoppedSongs", _audienceStoppedSongs);
            Put("remoteSongObserved", _remoteSongObserved);
            Put("remoteInstrumentCorrect", _remoteInstrumentCorrect);
            Put("listenerPolicyApplied", _listenerPolicyApplied);
            Put("remoteStopReceived", _remoteStopReceived);
            Put("remotePeerId", _remotePeerId);
            Put("remoteInstrument", _remoteInstrument);
            Put("sentInstrument", InstrumentLibrary.GetAt(RoleInst).Id);
            Put("expectedRemoteInstrument", _expectedRemoteInstrument);
            Put("remoteScheduledNotes", _remoteScheduledNotes);
            Put("policyBaseGain", _policyBaseGain);
            Put("policyGlobalMuteGain", _policyGlobalMuteGain);
            Put("policyPeerMuteGain", _policyPeerMuteGain);
            Put("policyCombatMuteGain", _policyCombatMuteGain);
            Put("policyRestoredGain", _policyRestoredGain);
            Put("policyDetail", _policyDetail);
            Put("remoteBusinessDetail", _remoteDetail);
            Put("sentReactions", _net?.SentReactions ?? 0);
            Put("sentReactionKind", RoleReaction);
            Put("sentReactionName", ReactionName((byte)RoleReaction));
            Put("recvReactions", _recvReactions);
            Put("expectedReactionKind", PeerReaction);
            Put("expectedReactionName", ReactionName((byte)PeerReaction));
            Put("reactionFieldsOk", _reactionFieldsOk);
            Put("expectedMidi", PeerMidi);
            Put("expectedInst", PeerInst);
            Put("expectedSong", PeerSongName);
            Put("lastNote", _lastNote);
            Put("lastState", _lastState);
            Put("lastSong", _lastSong);
            Put("lastReaction", _lastReaction);
            Put("netLastError", _net?.LastError ?? "");
            Put("elapsedSec", _elapsed);
            Put("phase", _phase.ToString());
            Put("errors", string.Join(" | ", _errors));
            Put("warnings", string.Join(" | ", _warnings));

            string text = "{\n" + string.Join(",\n", lines) + "\n}\n";
            Directory.CreateDirectory(_outDir);
            File.WriteAllText(Path.Combine(_outDir, _role + ".json"), text, new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            _warnings.Add($"json write failed: {e.Message}");
        }
    }

    private static string SafeAssemblyLocation(Type type)
    {
        try { return type.Assembly.Location ?? ""; }
        catch { return ""; }
    }

    private static string Quote(string text)
    {
        var sb = new StringBuilder(text.Length + 2);
        sb.Append('"');
        foreach (char c in text)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string Lit(object? value) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        uint u => u.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        ulong ul => ul.ToString(CultureInfo.InvariantCulture),
        double d => double.IsFinite(d) ? d.ToString("0.###", CultureInfo.InvariantCulture) : "null",
        float f => float.IsFinite(f) ? f.ToString("0.###", CultureInfo.InvariantCulture) : "null",
        _ => Quote(value.ToString() ?? ""),
    };

    // =====================================================================================
    //  角色专属载荷（两端用不同值，才能证明"收到的是对方的"）
    // =====================================================================================

    private bool IsHost => _role == "host";

    private int RoleMidi => IsHost ? 60 : 67;
    private int PeerMidi => IsHost ? 67 : 60;
    private int RoleInst => IsHost ? 7 : 12;
    private int PeerInst => IsHost ? 12 : 7;
    private int RoleOctave => IsHost ? 3 : 5;
    private int PeerOctave => IsHost ? 5 : 3;
    private int RoleTranspose => IsHost ? -5 : 4;
    private int PeerTranspose => IsHost ? 4 : -5;
    private int RolePlayMode => IsHost ? 1 : 2;
    private int PeerPlayMode => IsHost ? 2 : 1;
    private bool RoleSnap => IsHost;
    private bool PeerSnap => !IsHost;

    private string PeerSongName => _expectedSong.Name;

    // reaction：host 鼓掌、join 喝彩（两端必须不同，否则"收到对方的 kind"退化成"收到任意 kind"）
    private int RoleReaction => IsHost ? ReactionMessage.Clap : ReactionMessage.Cheer;
    private int PeerReaction => IsHost ? ReactionMessage.Cheer : ReactionMessage.Clap;

    private Song BuildTestSong(bool host)
    {
        if (_campfire)
            return host
                ? CampfireEcho.Compose(new[] { 60, 64, 67, 72 }, EchoStyle.Embers)
                : CampfireEcho.Compose(new[] { 69, 72, 76, 74 }, EchoStyle.Sparks);

        var song = new Song { Name = host ? "mp-host-song" : "mp-join-song", Imported = true };
        double t = 0;
        foreach (int midi in host ? new[] { 60, 64, 67 } : new[] { 62, 65, 69 })
        {
            song.Notes.Add(new SongNote { Time = t, Midi = midi, Duration = 0.45, Velocity = 0.8f });
            t += 0.5;
        }
        song.Duration = t + 0.6;
        return song;
    }
}

/// <summary>
/// Harmony 补丁载体：游戏**真实房间**用的网络服务是它自己 new 出来的，构造时抓住实例即可。
/// 没有补丁成功时驱动会退回"扫场景树找 NetService"的兜底路径。
/// </summary>
internal static class MpTestHarmony
{
    internal static void AfterHostCtor(NetHostGameService __instance)
        => MpTestDriver.CaptureService(__instance, "host");

    internal static void AfterClientCtor(NetClientGameService __instance)
        => MpTestDriver.CaptureService(__instance, "client");
}
