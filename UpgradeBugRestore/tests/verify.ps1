#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$GameDir,
    [string]$SdkRoot,
    [string]$Scratch = [IO.Path]::GetTempPath()
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$gameData = Join-Path $GameDir 'data_sts2_windows_x86_64'
$stage = Join-Path $root 'torelease'
if ($SdkRoot) {
    dotnet build "$PSScriptRoot/Compat" -c Release -v q
    if ($LASTEXITCODE) { throw 'Compat probe build failed' }
    foreach ($sdk in Get-ChildItem -LiteralPath $SdkRoot -Directory -Filter 'v*') {
        if (!(Test-Path -LiteralPath "$sdk/sts2.dll")) { continue }
        dotnet "$PSScriptRoot/Compat/bin/Release/net9.0/Compat.dll" $sdk.FullName "$stage/UpgradeBugRestore.dll" $gameData
        if ($LASTEXITCODE) { throw "Patch failure for $sdk" }
    }
}
dotnet build "$PSScriptRoot/Engine" -c Release "-p:GameData=$gameData" -v q
if ($LASTEXITCODE) { throw 'Engine probe build failed' }
$run = Join-Path $Scratch "UpgradeProbe-$([guid]::NewGuid().ToString('N'))"
$game = Join-Path $run 'game'
$profile = Join-Path $run 'Roaming/SlayTheSpire2/default/1'
$probe = Join-Path $game 'mods/UpgradeProbe'
$mod = Join-Path $game 'mods/UpgradeBugRestore'
New-Item -ItemType Directory -Path $profile,$mod,$probe,"$run/Temp","$run/Local" -Force | Out-Null
Write-Host "Isolated run in $run"
Get-ChildItem -LiteralPath $GameDir -File | Where-Object {
    $_.Extension -in '.dll','.pck' -or $_.Name -in 'SlayTheSpire2.exe','release_info.json'
} | Copy-Item -Destination $game
Copy-Item -LiteralPath $gameData -Destination $game -Recurse
Copy-Item -LiteralPath "$stage/UpgradeBugRestore.dll","$stage/mod_manifest.json" -Destination $mod
Copy-Item -LiteralPath "$PSScriptRoot/Engine/bin/Release/net9.0/UpgradeProbe.dll" -Destination $probe
'{"id":"UpgradeProbe","name":"UpgradeProbe","version":"1.0.0","author":"@Bilibili我叫煎包","description":"Test observer","min_game_version":"0.115.0","has_dll":true,"has_pck":false,"affects_gameplay":false}' | Set-Content "$probe/mod_manifest.json" -Encoding utf8NoBOM
'{"schema_version":8,"mod_settings":{"mods_enabled":true,"mod_list":[]},"skip_intro_logo":true,"seen_ea_disclaimer":true,"language":"eng"}' | Set-Content "$profile/settings.save" -Encoding utf8NoBOM
$process = Start-Process -FilePath "$game/SlayTheSpire2.exe" -WorkingDirectory $game -PassThru -WindowStyle Hidden -ArgumentList @(
    '--headless','--audio-driver','Dummy','--force-steam=off','--clientId=1','--max-fps','60'
) -RedirectStandardOutput "$run/stdout.log" -RedirectStandardError "$run/stderr.log" -Environment @{
    APPDATA="$run/Roaming"; LOCALAPPDATA="$run/Local"; TEMP="$run/Temp"; TMP="$run/Temp"; UPGRADE_PROBE='1'
}
if (!$process.WaitForExit(120000)) { $process.Kill(); throw "Probe timeout in $run" }
Select-String -Path "$run/stdout.log","$run/stderr.log" -SimpleMatch '[UpgradeProbe]' | ForEach-Object Line
if ($process.ExitCode -ne 0 -or !(Select-String -Path "$run/stdout.log" -SimpleMatch '[UpgradeProbe] PASS' -Quiet)) {
    throw "Upgrade probe failed in $run"
}

# Retain logs and the synthetic profile, drop only this test's disposable game copy.
$actual = (Resolve-Path -LiteralPath $game).Path
$parent = (Resolve-Path -LiteralPath $Scratch).Path
if ((Split-Path (Split-Path $actual)) -eq $parent -and
    (Split-Path $actual -Leaf) -eq 'game' -and
    (Split-Path (Split-Path $actual) -Leaf) -match '^UpgradeProbe-[a-f0-9]{32}$' -and
    !(Get-Item -LiteralPath $actual).LinkType) {
    Remove-Item -LiteralPath $actual -Recurse -Force
}
