using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Saves;
using SpireInstrument.Core;

namespace SpireInstrument.Audio;

/// <summary>一次发声的句柄：延音类需要靠它在松键时淡出释放。</summary>
public sealed class VoiceHandle
{
    internal AudioStreamPlayer Player = null!;
    public bool Sustained { get; internal set; }
    public bool Finished { get; internal set; }
    public string Owner { get; internal set; } = "preview";
    internal float BaseGain;
    internal Tween? ReleaseTween;
}

/// <summary>
/// 声部管理与播放。
///
/// 设计要点：
///   * 对象池 —— 预创建固定数量 AudioStreamPlayer，演奏时零即时分配；
///   * 乐器走独立总线直达 Master，不再被游戏的 SFX 滑块二次压低；
///   * 演奏时压低 FMOD 的音乐/环境/音效与 Godot SFX，但不改玩家存档里的音量；
///   * 复音上限内抢占最旧声部，保证快速连弹/和弦不哑；
///   * 采样按需生成 + LRU 缓存；
///   * 延音类：循环采样 + 松键 Tween 淡出（Godot 的 AudioStreamPlayer 没有 ADSR，自己补）。
/// </summary>
public partial class InstrumentAudio : Node
{
    private const int Polyphony = 24;
    private const int SampleCacheLimit = 128;
    public const string BusName = "SpireInstrument";
    private static readonly StringName MasterBus = new("Master");
    private static readonly StringName GameSfxBus = new("SFX");
    private static readonly StringName InstrumentBus = new(BusName);

    private readonly Queue<AudioStreamPlayer> _free = new();
    private readonly List<AudioStreamPlayer> _active = new();
    private readonly Dictionary<AudioStreamPlayer, VoiceHandle> _handleByPlayer = new();
    private readonly Dictionary<string, AudioStreamWav> _samples = new();
    private readonly LinkedList<string> _lru = new();
    private readonly DuckingEnvelope _duck = new();
    private readonly Dictionary<string, float> _ownerGains = new();

    private float _volume = 1f;
    private int _voicesUsedTotal;
    private string _voiceBus = BusName;
    private bool _ownsInstrumentBus;
    private AudioEffectAmplify? _sfxDuckEffect;
    private float _lastFmodGain = float.NaN;
    private float _lastBgm = float.NaN;
    private float _lastSfx = float.NaN;
    private float _lastAmbience = float.NaN;
    private double _fmodRefreshSeconds;
    private bool _fmodTouched;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        InstallAudioRouting();

        for (int i = 0; i < Polyphony; i++)
        {
            var player = new AudioStreamPlayer
            {
                Name = $"Voice{i}",
                Bus = _voiceBus,
                VolumeDb = 0f,
                PitchScale = 1f,
            };
            AddChild(player);
            player.Finished += () => OnVoiceFinished(player);
            _free.Enqueue(player);
        }

        GD.Print($"{SpireInstrumentMod.LogTag} audio ready: {Polyphony} voices on bus '{_voiceBus}', mix {ToneSynth.MixRate} Hz.");
    }

    public override void _Process(double delta)
    {
        // RitsuLib 设置页可在面板外修改本 Mod 音量，下一帧同步到正在使用的播放器。
        float configuredVolume = ModSettings.Volume;
        if (Math.Abs(configuredVolume - _volume) > 0.001f) _volume = configuredVolume;
        foreach (var player in _active)
            if (_handleByPlayer.TryGetValue(player, out var voice) && !voice.Finished)
                ApplyGain(voice);

        // 单音、和弦、自动播放和队友演奏都经同一声部池；只要本机确实发声就压低背景。
        float gain = _duck.Step(delta, _active.Count > 0,
            ModSettings.AutoDuckGameAudio, ModSettings.GameDuckPercent);

        if (_sfxDuckEffect == null) InstallGameSfxEffect();
        if (_sfxDuckEffect != null)
            _sfxDuckEffect.VolumeDb = Mathf.LinearToDb(Math.Clamp(gain, 0.001f, 1f));

        if (gain < 0.999f || _fmodTouched)
        {
            _fmodRefreshSeconds += delta;
            ApplyFmodVolumes(gain, _fmodRefreshSeconds >= 0.25);
        }
    }

    public override void _ExitTree()
    {
        ReleaseAll();
        RestoreGameAudio();
        RemoveAudioRouting();
    }

    /// <summary>无头自检读取实际音频路由，不依赖声卡输出。</summary>
    public string SelfTestMixProbe()
    {
        var server = AudioServer.Singleton;
        int instrumentIndex = server.GetBusIndex(InstrumentBus);
        string send = instrumentIndex >= 0 ? server.GetBusSend(instrumentIndex).ToString() : "missing";
        return $"bus={_voiceBus} instrumentIndex={instrumentIndex} send={send} " +
               $"sfxEffect={(_sfxDuckEffect != null)} sfxDb={_sfxDuckEffect?.VolumeDb ?? 0f:F2} " +
               $"duckGain={_duck.Gain:F3} fmodTouched={_fmodTouched}";
    }

    private void InstallAudioRouting()
    {
        try
        {
            var server = AudioServer.Singleton;
            int index = server.GetBusIndex(InstrumentBus);
            if (index < 0)
            {
                server.AddBus();
                index = server.BusCount - 1;
                server.SetBusName(index, InstrumentBus);
                _ownsInstrumentBus = true;
            }
            server.SetBusSend(index, MasterBus);
            _voiceBus = BusName;
            InstallGameSfxEffect();
        }
        catch (Exception e)
        {
            // 路由失败时仍让乐器直达 Master；绝不退回会被压低的 SFX。
            _voiceBus = "Master";
            GD.PushWarning($"{SpireInstrumentMod.LogTag} audio bus setup failed: {e.Message}");
        }
    }

    private void InstallGameSfxEffect()
    {
        if (_sfxDuckEffect != null) return;
        try
        {
            var server = AudioServer.Singleton;
            int sfxIndex = server.GetBusIndex(GameSfxBus);
            if (sfxIndex < 0) return;
            var effect = new AudioEffectAmplify { VolumeDb = 0f };
            server.AddBusEffect(sfxIndex, effect);
            _sfxDuckEffect = effect;
        }
        catch (Exception e)
        {
            GD.PushWarning($"{SpireInstrumentMod.LogTag} SFX duck effect unavailable: {e.Message}");
        }
    }

    private void ApplyFmodVolumes(float gain, bool refresh)
    {
        try
        {
            var manager = NAudioManager.Instance;
            if (manager == null) return;
            var settings = SaveManager.Instance.SettingsSave;
            float bgm = Math.Clamp(settings.VolumeBgm, 0f, 1f);
            float sfx = Math.Clamp(settings.VolumeSfx, 0f, 1f);
            float ambience = Math.Clamp(settings.VolumeAmbience, 0f, 1f);

            if (!refresh && Math.Abs(gain - _lastFmodGain) < 0.005f &&
                bgm == _lastBgm && sfx == _lastSfx && ambience == _lastAmbience) return;

            // NAudioManager.Set*Vol 内部会对滑块值平方；sqrt 后乘入才能得到 gain 倍输出。
            float sliderMultiplier = DuckingEnvelope.ToSquaredSliderMultiplier(gain);
            bool entering = !_fmodTouched && gain < 0.999f;
            bool leaving = _fmodTouched && gain >= 0.999f;
            manager.SetBgmVol(bgm * sliderMultiplier);
            manager.SetSfxVol(sfx * sliderMultiplier);
            manager.SetAmbienceVol(ambience * sliderMultiplier);

            if (entering || leaving)
                GD.Print($"{SpireInstrumentMod.LogTag} game audio {(entering ? "duck" : "restore")}: gain={gain:F3} bgm={bgm:F2} sfx={sfx:F2} ambience={ambience:F2}");

            _lastFmodGain = gain;
            _lastBgm = bgm;
            _lastSfx = sfx;
            _lastAmbience = ambience;
            _fmodRefreshSeconds = 0;
            _fmodTouched = gain < 0.999f;
        }
        catch (Exception e)
        {
            GD.PushWarning($"{SpireInstrumentMod.LogTag} FMOD duck update failed: {e.Message}");
            _fmodTouched = false;
        }
    }

    private void RestoreGameAudio()
    {
        _duck.Reset();
        if (_sfxDuckEffect != null) _sfxDuckEffect.VolumeDb = 0f;
        if (_fmodTouched) ApplyFmodVolumes(1f, refresh: true);
    }

    private void RemoveAudioRouting()
    {
        try
        {
            var server = AudioServer.Singleton;
            int sfxIndex = server.GetBusIndex(GameSfxBus);
            if (_sfxDuckEffect != null && sfxIndex >= 0)
            {
                for (int i = server.GetBusEffectCount(sfxIndex) - 1; i >= 0; i--)
                {
                    if (server.GetBusEffect(sfxIndex, i).GetInstanceId() != _sfxDuckEffect.GetInstanceId()) continue;
                    server.RemoveBusEffect(sfxIndex, i);
                    break;
                }
            }
            _sfxDuckEffect = null;

            if (_ownsInstrumentBus)
            {
                int instrumentIndex = server.GetBusIndex(InstrumentBus);
                if (instrumentIndex >= 0) server.RemoveBus(instrumentIndex);
                _ownsInstrumentBus = false;
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"{SpireInstrumentMod.LogTag} audio bus cleanup failed: {e.Message}");
        }
    }

    public void SetVolume(float volume) => _volume = Math.Clamp(volume, 0f, 1f);

    public int ActiveVoices => _active.Count;

    public float DuckGain => _duck.Gain;
    public float SfxDuckDb => _sfxDuckEffect?.VolumeDb ?? 0f;

    /// <summary>当前缓存的采样条数（自检用：应始终 ≤ <see cref="SampleCacheLimit"/>）。</summary>
    public int SampleCacheCount => _lru.Count;

    /// <summary>缓存上限（自检用）。</summary>
    public int SampleCacheLimitPublic => SampleCacheLimit;

    public int TotalNotesPlayed => _voicesUsedTotal;

    /// <summary>播放一个音；返回句柄（延音类松键时用它释放）。</summary>
    public VoiceHandle? Play(int midi, float velocity, InstrumentDef def, string owner = "preview")
    {
        if (!IsInsideTree()) return null;
        if (_ownerGains.TryGetValue(owner, out var sourceGain) && sourceGain <= 0) return null;

        var player = Acquire();
        player.Stream = GetSample(def, midi);
        // 多声部余量：样本单音峰值 0.85，但 N 个音是**线性相加**的 ——
        // 实测 6 音和弦求和峰值达 3.2–4.7（削顶 10–13dB，数千样本超限）。
        // 按发声数做线性补偿（见 PcmRenderer.PolyphonyGain），保证和弦不破音。
        float poly = PcmRenderer.PolyphonyGain(_active.Count + 1);
        player.PitchScale = 1f;

        _active.Add(player);
        _voicesUsedTotal++;

        var handle = new VoiceHandle { Player = player, Sustained = def.IsSustain, Owner = owner,
            BaseGain = Math.Clamp(velocity, 0f, 1f) * poly };
        _handleByPlayer[player] = handle;
        ApplyGain(handle);
        player.Play();
        return handle;
    }

    /// <summary>
    /// 试听/一次性播放：延音类在 <paramref name="seconds"/> 后自动释放（避免一直响）。
    /// 返回句柄，调用方也可提前释放（例如远端音符的松键）。
    /// </summary>
    public VoiceHandle? PlayPreview(int midi, float velocity, InstrumentDef def, double seconds = 0.7, string owner = "preview", bool gateDuration = false)
    {
        var handle = Play(midi, velocity, def, owner);
        if (handle == null) return null;
        if (!def.IsSustain && !gateDuration) return handle;

        var tree = GetTree();
        if (tree == null)
        {
            Release(handle);
            return null;
        }

        var timer = tree.CreateTimer(seconds);
        if (timer == null)
        {
            Release(handle);
            return null;
        }
        timer.Timeout += () => Release(handle, def.IsSustain ? 0.13 : def.DampSeconds);
        return handle;
    }

    /// <summary>淡出释放（延音类松键）。</summary>
    public void Release(VoiceHandle? handle, double fadeSeconds = 0.13)
    {
        if (!IsCurrent(handle) || handle!.Finished) return;
        handle.Finished = true;

        var player = handle.Player;
        if (!GodotObject.IsInstanceValid(player)) return;

        if (!player.IsInsideTree())
        {
            ReturnToPool(player);
            return;
        }

        var tween = player.CreateTween();
        handle.ReleaseTween = tween;
        tween.TweenProperty(player, "volume_db", -60.0f, fadeSeconds);
        tween.TweenCallback(Callable.From(() =>
        {
            if (!IsCurrent(handle)) return;
            if (GodotObject.IsInstanceValid(player)) player.Stop();
            ReturnToPool(player);
        }));
    }

    /// <summary>立即停掉（可制音的一次性音色，松键时用）。</summary>
    public void StopNow(VoiceHandle? handle)
    {
        if (!IsCurrent(handle)) return;
        handle!.ReleaseTween?.Kill();
        handle.Finished = true;
        if (GodotObject.IsInstanceValid(handle.Player)) handle.Player.Stop();
        ReturnToPool(handle.Player);
    }

    /// <summary>停掉所有在响声部（收起面板 / 切乐器）。</summary>
    public void ReleaseAll()
    {
        // 必须先快照：ReturnToPool 会修改 _active，边遍历边删会抛"集合已修改"
        var snapshot = _active.ToArray();
        foreach (var p in snapshot)
        {
            if (GodotObject.IsInstanceValid(p)) p.Stop();
            ReturnToPool(p);
        }
        _active.Clear();
    }

    public void ReleaseOwned(string owner)
    {
        foreach (var player in _active.ToArray())
            if (_handleByPlayer.TryGetValue(player, out var handle) && handle.Owner == owner)
                StopNow(handle);
    }

    public int VoicesOwned(string owner)
    {
        int count = 0;
        foreach (var player in _active)
            if (_handleByPlayer.TryGetValue(player, out var handle) && handle.Owner == owner) count++;
        return count;
    }

    public void SetOwnerGain(string owner, float gain)
    {
        _ownerGains[owner] = Math.Clamp(gain, 0f, 1f);
        foreach (var player in _active)
            if (_handleByPlayer.TryGetValue(player, out var voice) && voice.Owner == owner && !voice.Finished)
                ApplyGain(voice);
    }
    public void ForgetOwner(string owner) { ReleaseOwned(owner); _ownerGains.Remove(owner); }

    private bool IsCurrent(VoiceHandle? handle) => handle != null &&
        _handleByPlayer.TryGetValue(handle.Player, out var current) && ReferenceEquals(current, handle);

    private void ApplyGain(VoiceHandle handle)
    {
        float gain = _ownerGains.TryGetValue(handle.Owner, out var ownerGain) ? ownerGain : 1f;
        handle.Player.VolumeDb = Mathf.LinearToDb(Math.Clamp(handle.BaseGain * _volume * gain, 0.00001f, 1f));
    }

    private AudioStreamPlayer Acquire()
    {
        if (_free.Count > 0) return _free.Dequeue();

        // 池子空 → 抢占最旧的在响声部（宁可牺牲最旧的音，也不吞掉新按下的键）
        var victim = _active[0];
        _active.RemoveAt(0);
        if (_handleByPlayer.Remove(victim, out var old))
        {
            old.Finished = true;
            old.ReleaseTween?.Kill();
        }
        if (GodotObject.IsInstanceValid(victim)) victim.Stop();
        return victim;
    }

    private void OnVoiceFinished(AudioStreamPlayer player)
    {
        if (_handleByPlayer.TryGetValue(player, out var handle)) handle.Finished = true;
        ReturnToPool(player);
    }

    private void ReturnToPool(AudioStreamPlayer player)
    {
        if (_handleByPlayer.Remove(player, out var old))
        {
            old.Finished = true;
            old.ReleaseTween?.Kill();
        }
        _active.Remove(player);
        if (!_free.Contains(player)) _free.Enqueue(player);
    }

    private AudioStreamWav GetSample(InstrumentDef def, int midi)
    {
        string key = def.Id + ":" + midi;
        if (_samples.TryGetValue(key, out var cached))
        {
            _lru.Remove(key);
            _lru.AddFirst(key);
            return cached;
        }

        var wav = ToneSynth.Render(def, midi);
        _samples[key] = wav;
        _lru.AddFirst(key);

        while (_lru.Count > SampleCacheLimit)
        {
            var last = _lru.Last;
            if (last == null) break;
            _samples.Remove(last.Value);
            _lru.RemoveLast();
        }
        return wav;
    }
}
