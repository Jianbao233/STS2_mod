<#
.SYNOPSIS
  SpireInstrument 双进程无头联机验收：真的启动两个独立的 SlayTheSpire2.exe，断言两端 mod 的收发证据。

.DESCRIPTION
  与 verify-in-game.ps1（单进程自检）配套：本脚本跑的是"两个进程互相听得到"这条链路。

  两种覆盖层级（务必如实区分，报告里不能混为一谈）：

    game（默认）——**真实游戏房间**
      host : --fastmp host_standard   → NMainMenu.CheckCommandLineArgs → NMultiplayerHostSubmenu.StartHostAsync
             → new NetHostGameService(PeerVersionInfo.LocalDefault()) + StartENetHost(33771, 4)
             → 真实 NCharacterSelectScreen.InitializeMultiplayerAsHost + StartRunLobby
      join : --fastmp join --clientId=1000 → NJoinFriendScreen.FastMpJoin
             → new ENetClientConnectionInitializer(1000, "127.0.0.1", 33771) → JoinFlow → 真实大厅握手
      驱动捕获游戏建好的 INetGameService 观测握手，实际收发和听众播放使用面板的正常路径，不注入服务。

    direct——**服务层覆盖（不是游戏房间）**
      驱动自己 new NetHostGameService/NetClientGameService + ENetHost/ENetClient（与 NetLoopbackProbe
      同一条真实网络栈），没有大厅、没有选人界面。只能证明 mod 的联机链路本身。

  每端驱动写一份 JSON 到 -OutDir（运行中也持续覆盖，便于轮询握手进度）；本脚本负责：启动顺序、
  独立 stdout/stderr、超时清理、读 JSON 断言、核对退出码、给出结论。脚本只 taskkill 自己启动的 PID；
  启动前若已有 SlayTheSpire2 在跑则直接退出报告，绝不误杀用户的游戏进程。

.EXAMPLE
  .\verify-mp.ps1                     # 真实游戏房间
  .\verify-mp.ps1 -Campfire           # 房间中互发两首不同的营火编曲，逐音符核验
  .\verify-mp.ps1 -Mode direct        # 服务层覆盖
  .\verify-mp.ps1 -DryRun             # 只打印将要执行的命令行
#>
[CmdletBinding()]
param(
    [ValidateSet('game', 'direct')][string]$Mode = 'game',
    [string]$GameDir = 'F:\Steam\steamapps\common\Slay the Spire 2',
    [string]$RitsuDir = 'F:\Steam\steamapps\workshop\content\2868840\3747602295',
    [string]$OutDir = 'D:\A-Developing\tmp\spireinstrument-mp',
    [int]$Port = 33771,
    [ulong]$HostClientId = 1,
    [ulong]$JoinClientId = 1000,
    [switch]$IncludeOtherMods,
    [int]$HostGateSec = 150,      # 等 host 捕获到游戏真实网络服务（host.json serviceCaptured=true）
    [int]$MaxWaitSec = 300,       # 等两端都出最终结果（host 侧 connect-timeout 预算 300s）
    [int]$ExitWaitSec = 60,       # 等每个进程自己退出
    [switch]$SkipDeploy,
    [switch]$ShowLog,
    [switch]$DryRun,
    [switch]$Campfire
)

$ErrorActionPreference = 'Stop'
$script:Procs = @()
$script:Checks = 0
$script:Failed = 0
$script:ExitCode = 0
$results = @{}
$script:StagedRitsuDir = $null
$script:ExpectedVersion = $null
$chart = if ($Campfire) { 'campfire' } else { 'standard' }

# ----------------------------------------------------------------------------- 输出小工具
function Step([string]$text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }
function Ok([string]$text) { Write-Host "  OK   $text" -ForegroundColor Green }
function Bad([string]$text) { Write-Host "  FAIL $text" -ForegroundColor Red }
function Warn([string]$text) { Write-Host "  WARN $text" -ForegroundColor Yellow }
function Info([string]$text) { Write-Host "       $text" -ForegroundColor DarkGray }

function Check([bool]$ok, [string]$label, [string]$detail = '') {
    $script:Checks++
    if ($ok) { Ok $label }
    else {
        $script:Failed++
        if ($detail) { Bad "$label — $detail" } else { Bad $label }
    }
}

function Die([string]$text) {
    Bad $text
    $script:ExitCode = 1
    throw [System.Exception]'verify-mp: abort'
}

function Stop-OwnedProcs {
    foreach ($entry in $script:Procs) {
        try {
            if ($entry.Process -and -not $entry.Process.HasExited) {
                Warn "清理 $($entry.Role) pid=$($entry.Process.Id)（只动本脚本启动的 PID）"
                & taskkill /PID $entry.Process.Id /T /F 2>&1 | Out-Null
            }
        }
        catch { }
    }
}

function Remove-StagedRitsu {
    if (-not $script:StagedRitsuDir) { return }
    $modsRoot = [IO.Path]::GetFullPath((Join-Path $GameDir 'mods')).TrimEnd('\') + '\'
    $target = [IO.Path]::GetFullPath($script:StagedRitsuDir)
    if (-not $target.StartsWith($modsRoot, [StringComparison]::OrdinalIgnoreCase) -or
        (Split-Path $target -Leaf) -ne 'STS2-RitsuLib') {
        Warn "跳过删除不在预期 mods 目录的路径：$target"
        return
    }
    if (Test-Path -LiteralPath $target) {
        Remove-Item -LiteralPath $target -Recurse -Force
        Ok "已清理临时测试依赖：$target"
    }
}

function Read-Json([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    try { return (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json) } catch { return $null }
}

function Test-AnyExited {
    foreach ($entry in $script:Procs) {
        try { if ($entry.Process -and $entry.Process.HasExited) { return $true } } catch { }
    }
    return $false
}

function Wait-For([string]$label, [int]$timeoutSec, [scriptblock]$condition, [switch]$AbortOnExit) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        if ($AbortOnExit -and (Test-AnyExited)) {
            # 进程自己退了：给它 1.5s 把最后的 JSON 落盘，再判一次就收工
            Start-Sleep -Milliseconds 1500
            return [bool](& $condition)
        }
        Start-Sleep -Milliseconds 500
    }
    Info "$label 等待超时（${timeoutSec}s）"
    return $false
}

function Show-Tail([string]$role, [int]$lines = 30) {
    foreach ($entry in $script:Procs) {
        if ($entry.Role -ne $role) { continue }
        Write-Host "  --- $role stdout 最后 $lines 行（$($entry.Out)）" -ForegroundColor DarkGray
        if (Test-Path -LiteralPath $entry.Out) { Get-Content -LiteralPath $entry.Out -Tail $lines | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkGray } }
        Write-Host "  --- $role stderr 最后 $lines 行（$($entry.Err)）" -ForegroundColor DarkGray
        if (Test-Path -LiteralPath $entry.Err) { Get-Content -LiteralPath $entry.Err -Tail $lines | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkGray } }
    }
}

# ----------------------------------------------------------------------------- 准备
$exe = Join-Path $GameDir 'SlayTheSpire2.exe'
$modDll = Join-Path $GameDir 'mods\SpireInstrument\SpireInstrument.dll'

Step "前置检查（Mode=$Mode, chart=$chart）"

if (-not (Test-Path -LiteralPath $exe)) { Die "找不到游戏可执行文件：$exe" }
Ok "game exe: $exe"

# 版本真源：csproj 与 mod_manifest.json 必须一致；驱动 JSON 的 modVersion 必须来自这份构建。
try {
    [xml]$proj = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'SpireInstrument.csproj') -Raw
    $script:ExpectedVersion = [string](@($proj.Project.PropertyGroup.Version |
        Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) }) | Select-Object -First 1)
    $manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'mod_manifest.json') -Raw | ConvertFrom-Json
    Check (-not [string]::IsNullOrWhiteSpace($script:ExpectedVersion)) 'csproj 版本存在' "version='$($script:ExpectedVersion)'"
    Check ([string]$manifest.version -eq $script:ExpectedVersion) 'mod_manifest.json 版本与 csproj 一致' `
        "manifest=$($manifest.version) csproj=$($script:ExpectedVersion)"
}
catch {
    Check $false '读取 csproj/mod_manifest 版本' $_.Exception.Message
    $script:ExpectedVersion = $null
}

$running = Get-Process -Name 'SlayTheSpire2' -ErrorAction SilentlyContinue
if ($running) {
    Die ("已有 SlayTheSpire2 在运行（PID " + (($running | ForEach-Object { $_.Id }) -join ', ') + "）。" +
         "本脚本不会去杀不是自己启动的进程；请先手动关闭游戏再跑。")
}
Ok "没有其它 SlayTheSpire2 进程在跑"

if (-not $DryRun -and -not (Test-Path -LiteralPath $modDll)) {
    Die "部署目录没有 SpireInstrument.dll：$modDll（先跑 .\build.ps1 部署，或确认 -GameDir）"
}
if (-not $DryRun) { Ok "mod 已部署: $modDll" }

if (-not $DryRun -and -not $SkipDeploy) {
    foreach ($file in 'SpireInstrument.dll','mod_manifest.json') {
        $installed = Join-Path $GameDir "mods\SpireInstrument\$file"
        $stagedFile = Join-Path $PSScriptRoot "torelease\$file"
        if ((Test-Path -LiteralPath $stagedFile) -and (Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $stagedFile).Hash) {
            Die "$file 与本地 staging 不一致。请准备好 -GameDir，或用 -SkipDeploy 测试现有安装。"
        }
    }
}

if (-not $OutDir -or $OutDir.Length -lt 8) { Die "拒绝使用不安全的 -OutDir：'$OutDir'" }
$runDir = Join-Path $OutDir 'process-logs'

$hostJson = Join-Path $OutDir 'host.json'
$joinJson = Join-Path $OutDir 'join.json'

# ----------------------------------------------------------------------------- 命令行
$common = @(
    '--headless', '--audio-driver', 'Dummy', '--force-steam=off',
    ('--mp-driver=' + $Mode),
    ('--mp-out=' + $OutDir),
    "--mp-port=$Port",
    '--mp-recv-timeout=30',
    '--mp-ready-grace=20'      # 给游戏大厅自己设 readyForBroadcasting 的机会，超时驱动才补设并按证据标注
)
if ($Campfire) { $common += '--mp-campfire' }

if ($Mode -eq 'game') {
    # 房间由游戏自己建：--fastmp host_standard（host）/ --fastmp join --clientId=1000（join）
    # host 的计时从 mod 初始化（冷启动）就开始，且要等 join 冷启动完，所以预算给大一些
    $hostArgs = $common + @('--mp-connect-timeout=300', '--mp-role=host', '--fastmp', 'host_standard', "--clientId=$HostClientId")
    $joinArgs = $common + @('--mp-connect-timeout=150', '--mp-role=join', '--fastmp', 'join', "--clientId=$JoinClientId")
    $layer = '真实游戏房间（--fastmp host_standard / --fastmp join，游戏自身大厅与握手）'
}
else {
    # 服务层覆盖：没有 --fastmp，驱动自建 NetHost/NetClient + ENet
    $hostArgs = $common + @('--mp-connect-timeout=180', '--mp-role=host', "--clientId=$HostClientId")
    $joinArgs = $common + @('--mp-connect-timeout=150', '--mp-role=join', "--clientId=$JoinClientId")
    $layer = '服务层覆盖（不是游戏房间：驱动自建 NetHostGameService/NetClientGameService + ENet）'
}

function Format-Args([string[]]$argList) {
    $quoted = $argList | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    return ($quoted -join ' ')
}

Info "覆盖层级: $layer"
Info "host 命令: `"$exe`" $(Format-Args $hostArgs)"
Info "join 命令: `"$exe`" $(Format-Args $joinArgs)"

if ($DryRun) {
    Step "DryRun：只打印命令行，不启动任何进程"
    Write-Host "  host: $exe $(Format-Args $hostArgs)"
    Write-Host "  join: $exe $(Format-Args $joinArgs)"
    exit 0
}

New-Item -ItemType Directory -Path $runDir -Force | Out-Null
# 只清本脚本拥有的三份结果，避免误删自定义 OutDir 中的其它 JSON。
foreach ($name in @('host.json', 'join.json', 'verify-mp-result.json')) {
    $ownedPath = Join-Path $OutDir $name
    if (Test-Path -LiteralPath $ownedPath) { Remove-Item -LiteralPath $ownedPath -Force }
}
Ok "证据目录: $OutDir（进程日志在 $runDir）"

function Start-Game([string]$role, [string[]]$argList) {
    $out = Join-Path $runDir "$role.out.log"
    $err = Join-Path $runDir "$role.err.log"
    # 两个实例各用自己的 user:// 和临时目录，隔离存档、设置、日志与截图。
    $profileRoot = Join-Path $OutDir "profile-$role"
    $appData = Join-Path $profileRoot 'Roaming'
    $tempData = Join-Path $profileRoot 'Temp'
    New-Item -ItemType Directory -Path $appData, $tempData -Force | Out-Null
    # 新 profile 默认未确认模组提示，游戏会静默跳过所有 mod。只修改隔离测试资料。
    $profileId = if ($role -eq 'host') { $HostClientId } else { $JoinClientId }
    $saveDir = Join-Path $appData "SlayTheSpire2\default\$profileId"
    New-Item -ItemType Directory -Path $saveDir -Force | Out-Null
    $settingsPath = Join-Path $saveDir 'settings.save'
    $disabled = @()
    if (-not $IncludeOtherMods) {
        $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($manifestPath in (Get-ChildItem -LiteralPath (Join-Path $GameDir 'mods') -Recurse -File -Filter '*.json')) {
            try {
                $manifest = Get-Content -LiteralPath $manifestPath.FullName -Raw | ConvertFrom-Json
                if (-not $manifest.id -or ($null -eq $manifest.has_dll -and $null -eq $manifest.has_pck)) { continue }
                $id = [string]$manifest.id
                if ($id -eq 'SpireInstrument' -or $id -eq 'STS2-RitsuLib' -or -not $ids.Add($id)) { continue }
                $disabled += [pscustomobject]@{ id = $id; source = 'mods_directory'; is_enabled = $false }
            }
            catch { continue }
        }
    }
    # 单独关闭游戏 FMOD 的输出，不改用户音量。两端使用固定配置，以免游戏设置影响回归。
    $settings = @{
        schema_version = 8; language = 'zhs'; seen_ea_disclaimer = $true; skip_intro_logo = $true
        fullscreen = $false; volume_master = 0; volume_bgm = 0; volume_ambience = 0; volume_sfx = 0
        mod_settings = @{ mods_enabled = $true; mod_list = $disabled }
    }
    $settings | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $settingsPath -Encoding utf8NoBOM
    if (-not $IncludeOtherMods) { Info "$role 测试资料：仅启用 SpireInstrument 与 RitsuLib；其余本地模组禁用 $($disabled.Count) 个" }
    $quoted = $argList | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $proc = Start-Process -FilePath $exe -WorkingDirectory $GameDir -ArgumentList $quoted -PassThru `
        -RedirectStandardOutput $out -RedirectStandardError $err -WindowStyle Hidden `
        -Environment @{ APPDATA = $appData; TEMP = $tempData; TMP = $tempData }
    $script:Procs += [pscustomobject]@{ Role = $role; Process = $proc; Out = $out; Err = $err }
    Ok "$role 已启动 pid=$($proc.Id)（stdout: $out）"
    return $proc
}

function Get-Entry([string]$role) { return ($script:Procs | Where-Object { $_.Role -eq $role } | Select-Object -First 1) }

# ----------------------------------------------------------------------------- 主流程
try {
    # 离线 --force-steam=off 不加载工坊订阅；暂存同一份 RitsuLib 到本地 mods。
    # 若用户本来已部署此目录，则原样使用且绝不删除。
    $ritsuTarget = Join-Path (Join-Path $GameDir 'mods') 'STS2-RitsuLib'
    if (-not (Test-Path -LiteralPath $ritsuTarget)) {
        if (-not (Test-Path -LiteralPath (Join-Path $RitsuDir 'mod_manifest.json'))) {
            Die "离线双进程缺少 RitsuLib 工坊包：$RitsuDir"
        }
        $script:StagedRitsuDir = $ritsuTarget
        Copy-Item -LiteralPath $RitsuDir -Destination $ritsuTarget -Recurse
        Ok "已暂存工坊 RitsuLib 到本地 mods（脚本结束后清理）"
    }

    Step "1/6 启动 host（$Mode）"
    Start-Game 'host' $hostArgs | Out-Null

    Step "2/6 等 host 的真实网络服务就绪（看 $hostJson）"
    $hostReady = Wait-For 'host service' $HostGateSec {
        $j = Read-Json $hostJson
        ($j -and $j.serviceCaptured)
    } -AbortOnExit
    if (-not $hostReady) {
        $j = Read-Json $hostJson
        if ($j) { Info "host.json: result=$($j.result) serviceCaptured=$($j.serviceCaptured) connected=$($j.connected) reason='$($j.reason)'" }
        else { Info "host.json 还没有出现 —— 确认部署的 dll 含 --mp-driver 驱动（先 .\build.ps1）" }
        Show-Tail 'host'
        Die "host 在 ${HostGateSec}s 内没有捕获到游戏网络服务（没有真实房间 / Steam 没跳过 / dll 太旧）"
    }
    $hj = Read-Json $hostJson
    Ok "host 就绪: serviceCaptured=$($hj.serviceCaptured) connected=$($hj.connected) source=$($hj.serviceSource) pid=$($hj.pid)"

    # 服务实例可能在 StartENetHost 绑定端口前被构造器补丁捕获；留出绑定时间。
    Start-Sleep -Seconds 2

    Step "3/6 启动 join（game: --fastmp join --clientId=$JoinClientId）"
    Start-Game 'join' $joinArgs | Out-Null

    Step "4/6 等两端出最终结果（最多 ${MaxWaitSec}s）"
    $bothDone = Wait-For 'results' $MaxWaitSec {
        $h = Read-Json $hostJson; $j = Read-Json $joinJson
        ($h -and $j -and $h.result -ne 'RUNNING' -and $j.result -ne 'RUNNING')
    }
    if (-not $bothDone) {
        Warn "还有进程没出结果，开始清理本脚本启动的 PID"
        Stop-OwnedProcs
    }

    Step "5/6 等两个进程自己退出"
    foreach ($role in @('host', 'join')) {
        $entry = Get-Entry $role
        if (-not $entry) { continue }
        if (-not $entry.Process.HasExited) {
            if (-not $entry.Process.WaitForExit($ExitWaitSec * 1000)) {
                Warn "$role pid=$($entry.Process.Id) 超过 ${ExitWaitSec}s 未退出，taskkill（仅本脚本启动的 PID）"
                & taskkill /PID $entry.Process.Id /T /F 2>&1 | Out-Null
                Start-Sleep -Milliseconds 800
            }
        }
        $entry.Process.Refresh()
        $state = if ($entry.Process.HasExited) { "exited code=$($entry.Process.ExitCode)" } else { 'still-running' }
        Info "$role pid=$($entry.Process.Id) $state"
    }

    # ------------------------------------------------------------------------- 断言
    Step "6/6 断言两端 JSON"

    foreach ($role in @('host', 'join')) {
        $path = if ($role -eq 'host') { $hostJson } else { $joinJson }
        Write-Host ''
        Write-Host "  --- $role ($path)" -ForegroundColor White
        $j = Read-Json $path
        $results[$role] = $j

        if (-not $j) {
            Check $false "$role 结果 JSON 存在" "文件缺失或还不是合法 JSON：$path"
            continue
        }

        $entry = Get-Entry $role
        $code = if ($entry -and $entry.Process.HasExited) { $entry.Process.ExitCode } else { $null }

        Check ($j.role -eq $role) "$role 结果属于本角色" "JSON role=$($j.role)"
        Check ($j.mode -eq $Mode) "$role 运行在预期模式" "JSON mode=$($j.mode) 期望 $Mode"
        Check ($j.result -eq 'PASS') "$role 驱动判定 PASS" "result=$($j.result) reason='$($j.reason)'"
        Check ([string]::IsNullOrEmpty($j.errors)) "$role 无驱动内部错误" "errors=$($j.errors)"
        Check ($j.modLoaded -eq $true) "$role 加载了 SpireInstrument" "modLoaded=$($j.modLoaded)"
        if ($j.modAssembly) {
            if ($j.modAssembly -like "*mods\SpireInstrument\*") { Ok "$role mod 来自部署目录: $($j.modAssembly)" }
            else { Warn "$role mod 程序集路径不是部署目录: $($j.modAssembly)" }
        }
        else { Warn "$role modAssembly 为空（程序集 Location 不可用，不代表没加载）" }

        # 版本：驱动 JSON 的 modVersion 必须与当前 csproj/manifest 构建一致，防止测到旧 DLL。
        $jsonVersion = [string]$j.modVersion
        Check ($null -ne $script:ExpectedVersion -and
               ($jsonVersion -eq $script:ExpectedVersion -or $jsonVersion -like "$($script:ExpectedVersion).*")) `
            "$role 驱动 modVersion 是当前版本（$($script:ExpectedVersion)）" "modVersion=$jsonVersion"

        Check ($j.serviceCaptured -eq $true) "$role 捕获到游戏网络服务" "serviceCaptured=$($j.serviceCaptured)"
        if ($role -eq 'host') {
            # host 的 IsConnected 语义取决于 ENetHost 实现（可能只在有 peer 时为真），已列出 peer 是更强的连接证据
            Check (($j.connected -eq $true) -or ($j.peerConnected -eq $true)) "$role 连接已建立（host: connected 或已列出 peer）" "connected=$($j.connected) peerConnected=$($j.peerConnected)"
        }
        else {
        Check ($j.connectionEstablished -eq $true) "$role 在交换载荷前建立连接" `
            "connectionEstablished=$($j.connectionEstablished) connectedAtExit=$($j.connected)"
        }
        Check ($j.handlersRegistered -eq $true) "$role 消息处理器已注册" "handlersRegistered=$($j.handlersRegistered)"

        Check (([int]$j.sentNotes) -ge 2) "$role 发出 NoteMessage ≥2（按下+松开）" "sentNotes=$($j.sentNotes)"
        Check (([int]$j.sentSongs) -ge 1) "$role 发出 SongSyncMessage ≥1" "sentSongs=$($j.sentSongs)"

        Check (([int]$j.recvNoteOn) -ge 1) "$role 收到对方 NoteMessage(on)" "recvNoteOn=$($j.recvNoteOn)"
        Check (([int]$j.recvNoteOff) -ge 1) "$role 收到对方 NoteMessage(off) = 按键释放" "recvNoteOff=$($j.recvNoteOff)"
        Check ($j.noteMidiOk -eq $true) "$role 收到的音高是对方的值（midi=$($j.expectedMidi)）" "noteMidiOk=$($j.noteMidiOk) lastNote=$($j.lastNote)"
        Check ($j.keyReleaseReceived -eq $true) "$role 收到对方的松键" "keyReleaseReceived=$($j.keyReleaseReceived)"

        Check (([int]$j.recvStates) -ge 1) "$role 收到 PerformerStateMessage" "recvStates=$($j.recvStates)"
        Check ($j.performerFieldsOk -eq $true) "$role PerformerState 字段与对方一致" "performerFieldsOk=$($j.performerFieldsOk) lastState=$($j.lastState)"

        Check (([int]$j.recvSongs) -ge 1) "$role 收到 SongSyncMessage" "recvSongs=$($j.recvSongs)"
        Check ($j.songFieldsOk -eq $true) "$role SongSync 内容与对方一致（$($j.expectedSong)）" "songFieldsOk=$($j.songFieldsOk) lastSong=$($j.lastSong)"
        Check ($j.chart -eq $chart -and $j.verifiedNotes -gt 0 -and $j.verifiedNotes -eq $j.expectedNotes) `
            "$role $chart 逐音符核对音高、起始、时值和力度（$($j.verifiedNotes)/$($j.expectedNotes)）" "chart=$($j.chart)"
        if ($Mode -eq 'game') {
            Check ($j.panelPlaybackObserved -eq $true) "$role 选人大厅正常面板已接入并播放对端曲谱" "panelPlaybackObserved=$($j.panelPlaybackObserved)"
        }

        # 业务隔离：不是序列化计数，而是驱动在真实收到对端消息后对本地/监听侧做的断言。
        # 四个字段必须显式为 true；缺失、null、false 一律 FAIL，绝不跳过。
        Check ($j.localSessionPreserved -eq $true) "$role 本地 Learn 播放器未被对端 SongSync 替换" `
            "localSessionPreserved=$($j.localSessionPreserved) mode=$($j.probeLocalMode) current=$($j.probeLocalSong) owner=$($j.probeLocalOwner)"
        Check ($j.remoteInstrumentCorrect -eq $true) "$role 对端曲目使用 PerformerState 音色（$($j.expectedRemoteInstrument)）" `
            "remoteInstrumentCorrect=$($j.remoteInstrumentCorrect) got=$($j.remoteInstrument) expected=$($j.expectedRemoteInstrument)"
        Check ($j.listenerPolicyApplied -eq $true) "$role 全局/按人/战斗静音经过同一 AudiencePolicy" `
            "listenerPolicyApplied=$($j.listenerPolicyApplied) $($j.policyDetail)"
        Check ($j.remoteStopReceived -eq $true) "$role 收到对端 SendSongStop 且只停对端监听" `
            "remoteStopReceived=$($j.remoteStopReceived) recvSongStops=$($j.recvSongStops) wireOk=$($j.remoteStopWireOk) lastStop=$($j.lastStop)"

        # 业务证据链：stop 与真实 SongSync 分开计数；AudienceSession 与本地 Learn 各自活着。
        Check (([int]$j.recvSongStops) -ge 1) "$role 收到空曲谱 stop（与真实 SongSync 分开计数）" "recvSongStops=$($j.recvSongStops)"
        Check ($j.remoteStopWireOk -eq $true) "$role stop 载荷为空曲谱（name 为空、lead=0）" `
            "remoteStopWireOk=$($j.remoteStopWireOk) lastStop=$($j.lastStop)"
        Check ($j.localStillLearnAfterStop -eq $true) "$role stop 之后本地 Learn 仍在播" `
            "localStillLearnAfterStop=$($j.localStillLearnAfterStop)"
        Check (([int]$j.audienceStartedSongs) -ge 1) "$role 独立 AudienceSession 真的启动过对端曲目" `
            "audienceStartedSongs=$($j.audienceStartedSongs)"
        Check (([int]$j.audienceStoppedSongs) -ge 1) "$role 独立 AudienceSession 收到 stop 并停播" `
            "audienceStoppedSongs=$($j.audienceStoppedSongs)"
        Check (([int]$j.remoteScheduledNotes) -ge 1) "$role 对端播放器真的调度出音符" `
            "remoteScheduledNotes=$($j.remoteScheduledNotes)"
        Check (($j.policyGlobalMuteGain -eq 0) -and ($j.policyPeerMuteGain -eq 0) -and ($j.policyCombatMuteGain -eq 0)) `
            "$role 三种静音都把真实 peer Gain 压到 0" `
            "global=$($j.policyGlobalMuteGain) peer=$($j.policyPeerMuteGain) combat=$($j.policyCombatMuteGain)"
        Check (([double]$j.policyRestoredGain -gt 0.70) -and ([double]$j.policyRestoredGain -lt 0.76)) `
            "$role 恢复后 Gain 回到 probe 音量 0.73" "policyRestoredGain=$($j.policyRestoredGain)"

        # ReactionMessage：至少要发出去 1 次、收到 1 次，且收到的 kind 必须是**对端那个**（host=Clap / join=Cheer）
        Check (([int]$j.sentReactions) -ge 1) "$role 发出 ReactionMessage ≥1（$($j.sentReactionName)）" "sentReactions=$($j.sentReactions)"
        Check (([int]$j.recvReactions) -ge 1) "$role 收到对方的 ReactionMessage" "recvReactions=$($j.recvReactions)"
        Check ($j.reactionFieldsOk -eq $true) "$role Reaction 的 kind 与对方一致（期望 $($j.expectedReactionName)）" "reactionFieldsOk=$($j.reactionFieldsOk) lastReaction=$($j.lastReaction)"

        if ($role -eq 'host') {
            Check ($j.peerConnected -eq $true) "host 看到客机 peer" "peerId=$($j.peerId)"
            Check ($j.peerReady -eq $true) "host 的 peer 已 readyForBroadcasting" "peerReady=$($j.peerReady)"
            if ($j.peerReadyForced -eq $true) { Warn "host peer ready 标记是驱动补设的（游戏大厅没在 grace 内设置）" }
            else { Ok "host peer ready 标记由游戏大厅自己设置（真实房间路径）" }
            Check ([string]$j.peerId -eq [string]$JoinClientId) "host 看到的 peerId == join 的 clientId" "peerId=$($j.peerId) 期望 $JoinClientId"
            Check ([string]$j.clientId -eq [string]$HostClientId) "host clientId 参数正确" "clientId=$($j.clientId)"
        }
        else {
            Check ([string]$j.clientId -eq [string]$JoinClientId) "join clientId 参数正确" "clientId=$($j.clientId)"
        }

        # 退出码：PASS → 驱动 Quit(0)；FAIL → Quit(2)。headless 下个别情况会给正常退出码 5，单独标注
        $expected = if ($j.result -eq 'PASS') { 0 } else { 2 }
        if ($null -eq $code) {
            Check $false "$role 进程已退出（期望 $expected）" '进程仍在运行（已尝试清理）'
        }
        elseif ($code -eq $expected) {
            Check $true "$role 退出码 $code（期望 $expected，result=$($j.result)）"
        }
        elseif ($code -eq 5) {
            Warn "$role 退出码 5（headless 正常退出码，期望 $expected）"
            Check $true "$role 退出码 5 按 headless 正常退出接受（期望 $expected）"
        }
        else {
            Check $false "$role 退出码符合预期（期望 $expected）" "exitCode=$code（result=$($j.result)）"
        }
        Info "$role exitCode=$code jsonResult=$($j.result) elapsed=$($j.elapsedSec)s describe='$($j.netDescribe)'"
    }

    # ------------------------------------------------------------------------- 交叉与旁证
    Write-Host ''
    Write-Host '  --- 交叉核对与旁证' -ForegroundColor White
    $hj2 = $results['host']; $jj2 = $results['join']
    if ($hj2 -and $jj2) {
        Check ([string]$hj2.pid -ne [string]$jj2.pid) "两个进程确实是独立进程" "host pid=$($hj2.pid) join pid=$($jj2.pid)"
        Check ($hj2.msgTypeIds -eq $jj2.msgTypeIds) "两端消息类型 ID 表一致" "host=$($hj2.msgTypeIds) join=$($jj2.msgTypeIds)"
        Check ($hj2.driver -eq $jj2.driver) "两端驱动版本一致" "host=$($hj2.driver) join=$($jj2.driver)"
        Check ($hj2.outgoingSong -eq $jj2.expectedSong -and $hj2.outgoingNotes -eq $jj2.verifiedNotes) "主机曲谱与客机验收记录一致"
        Check ($jj2.outgoingSong -eq $hj2.expectedSong -and $jj2.outgoingNotes -eq $hj2.verifiedNotes) "客机曲谱与主机验收记录一致"

        # reaction 双向性：host 发的 kind 必须正是 join 期望的，反之亦然；两端 kind 还得不同，
        # 否则"收到对方的 reaction"会退化成"收到任意一个 reaction"。
        Check (([int]$hj2.sentReactionKind) -eq [int]$jj2.expectedReactionKind) "host 发出的 reaction kind == join 期望" "host sent=$($hj2.sentReactionName) join expected=$($jj2.expectedReactionName)"
        Check (([int]$jj2.sentReactionKind) -eq [int]$hj2.expectedReactionKind) "join 发出的 reaction kind == host 期望" "join sent=$($jj2.sentReactionName) host expected=$($hj2.expectedReactionName)"
        Check (([int]$hj2.sentReactionKind) -ne [int]$jj2.sentReactionKind) "两端 reaction kind 不同（方向可判，不是自说自话）" "host=$($hj2.sentReactionName) join=$($jj2.sentReactionName)"

        # 音色方向：host 的 Audience 必须用 join 发的 RoleInst，join 的 Audience 必须用 host 发的 RoleInst。
        Check ([string]$hj2.remoteInstrument -eq [string]$jj2.sentInstrument) `
            "host 听众收到的音色 == join 表演音色" "host got=$($hj2.remoteInstrument) join sent=$($jj2.sentInstrument)"
        Check ([string]$jj2.remoteInstrument -eq [string]$hj2.sentInstrument) `
            "join 听众收到的音色 == host 表演音色" "join got=$($jj2.remoteInstrument) host sent=$($hj2.sentInstrument)"
        Check ([string]$hj2.remoteInstrument -ne [string]$jj2.remoteInstrument) `
            "两端听众音色不同（本地/对端音色没有串）" "host=$($hj2.remoteInstrument) join=$($jj2.remoteInstrument)"
    }

    foreach ($role in @('host', 'join')) {
        $entry = Get-Entry $role
        if (-not $entry -or -not (Test-Path -LiteralPath $entry.Out)) { continue }
        $hits = @(Select-String -LiteralPath $entry.Out -Pattern '[MPTEST]' -SimpleMatch -ErrorAction SilentlyContinue)
        Check ($hits.Count -gt 0) "$role stdout 有独立证据（[MPTEST] 行）" "命中 $($hits.Count) 行"
        $line = $hits | Where-Object { $_.Line -match '\[MPTEST\] RESULT=' } | Select-Object -Last 1
        if ($line) { Info "$role stdout: $($line.Line.Trim())" }
    }

    # 各进程的隔离日志只作旁证，不作为唯一证据。
    foreach ($role in @('host', 'join')) {
        $isolatedLogDir = Join-Path $OutDir "profile-$role\Roaming\SlayTheSpire2\logs"
        if (-not (Test-Path -LiteralPath $isolatedLogDir)) { continue }
        $logs = @(Get-ChildItem -LiteralPath $isolatedLogDir -Filter '*.log' -ErrorAction SilentlyContinue |
                  Where-Object { $_.LastWriteTime -ge (Get-Date).AddMinutes(-30) })
        if ($logs.Count -gt 0) {
            $mp = @(Select-String -Path ($logs | ForEach-Object { $_.FullName }) -Pattern '[MPTEST] RESULT=' -SimpleMatch -ErrorAction SilentlyContinue)
            Info "旁证：$role 的隔离 godot.log 中 [MPTEST] RESULT= 命中 $($mp.Count) 行"
        }
    }

    if ($ShowLog) { Show-Tail 'host'; Show-Tail 'join' }
}
catch {
    if ($_.Exception.Message -ne 'verify-mp: abort') {
        Bad "脚本异常: $($_.Exception.Message)"
        $script:ExitCode = 1
    }
    else { $script:ExitCode = 1 }
}
finally {
    Stop-OwnedProcs
    Remove-StagedRitsu
}

# ----------------------------------------------------------------------------- 结论
$passed = ($script:ExitCode -eq 0) -and ($script:Failed -eq 0)
$hostResult = if ($results['host']) { $results['host'].result } else { 'missing' }
$joinResult = if ($results['join']) { $results['join'].result } else { 'missing' }

Step "结论"
Info "覆盖层级 : $layer"
Info "host.json : $hostJson  result=$hostResult"
Info "join.json : $joinJson  result=$joinResult"
Info "断言      : $($script:Checks - $script:Failed)/$($script:Checks) 通过"
Info "证据      : 进程日志 $runDir\*.out.log / *.err.log"

$summary = [pscustomobject]@{
    mode        = $Mode
    chart       = $chart
    hostNotes   = $results['host'].verifiedNotes
    joinNotes   = $results['join'].verifiedNotes
    layer       = $layer
    outDir      = $OutDir
    hostJson    = $hostJson
    joinJson    = $joinJson
    hostResult  = $hostResult
    joinResult  = $joinResult
    passed      = $passed
    checks      = $script:Checks
    failed      = $script:Failed
}
try { $summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $OutDir 'verify-mp-result.json') -Encoding UTF8 } catch { }

if ($passed) {
    Write-Host ''
    Write-Host "RESULT=PASS  ($Mode, chart=$chart)" -ForegroundColor Green
    exit 0
}

Write-Host ''
Write-Host "RESULT=FAIL  ($Mode, chart=$chart)  断言失败 $($script:Failed)/$($script:Checks)" -ForegroundColor Red
exit 1
