param(
    [string]$GameDir = "F:\Steam\steamapps\common\Slay the Spire 2",
    [string]$GameDataDir = "",
    [string]$GodotExe = "D:\A-Developing\tools\Godot_v4.5.1\Godot_v4.5.1\Godot_v4.5.1-stable_mono_win64.exe",
    [string]$LegacyFixture = "",
    [string]$ModAssembly = "",
    [string]$ModCharacters = "",
    [switch]$Visual
)
$ErrorActionPreference = "Stop"
$projectDir = $PSScriptRoot
$testDir = Join-Path $projectDir "tests"
if (!$GameDataDir) { $GameDataDir = Join-Path $GameDir "data_sts2_windows_x86_64" }
if (!(Test-Path -LiteralPath $GodotExe)) { throw "Godot Mono executable not found: $GodotExe" }
if (!(Test-Path -LiteralPath (Join-Path $GameDataDir "sts2.dll"))) { throw "Game SDK not found: $GameDataDir" }
$props = @("-p:GameDir=$GameDir", "-p:GameDataDir=$GameDataDir")
& dotnet build (Join-Path $testDir "MultiplayerTools.Tests.csproj") @props --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Test build failed." }
$testBin = Join-Path $testDir ".godot\mono\temp\bin\Debug"
# Historical SDK snapshots omit shared dependencies. Keep their game/Godot DLLs, fill only missing dependencies.
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $GameDir "data_sts2_windows_x86_64") -Filter "*.dll" -File) {
    $destination = Join-Path $testBin $file.Name
    if (!(Test-Path -LiteralPath $destination)) { Copy-Item -LiteralPath $file.FullName -Destination $destination }
}
foreach ($file in Get-ChildItem -LiteralPath $GameDataDir -Filter "*.dll" -File) {
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $testBin $file.Name) -Force
}
if ($ModAssembly) { Copy-Item -LiteralPath $ModAssembly -Destination (Join-Path $testBin "MultiplayerTools.dll") -Force }
$outputDir = Join-Path $projectDir ("build\verification\" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
$reportPath = Join-Path $outputDir "results.json"
$logPath = Join-Path $outputDir "godot.log"
$names = @("MPT_TEST_REPORT","MPT_LEGACY_FIXTURE","MPT_GAME_PACK","MPT_SCREENSHOTS","MPT_MOD_CHARACTERS","MPT_MANIFEST")
$saved = @{}
foreach ($name in $names) { $saved[$name] = [Environment]::GetEnvironmentVariable($name, "Process") }
try {
    $env:MPT_TEST_REPORT = $reportPath
    $env:MPT_MANIFEST = Join-Path $projectDir "mod_manifest.json"
    if ($ModAssembly) {
        $adjacent = Join-Path (Split-Path -Parent (Resolve-Path -LiteralPath $ModAssembly).Path) "mod_manifest.json"
        if (Test-Path -LiteralPath $adjacent) { $env:MPT_MANIFEST = $adjacent }
    }
    $env:MPT_LEGACY_FIXTURE = $LegacyFixture
    $env:MPT_MOD_CHARACTERS = $ModCharacters
    $env:MPT_GAME_PACK = ""
    $installedDll = Join-Path $GameDir "data_sts2_windows_x86_64\sts2.dll"
    $sameGame = (Get-FileHash -LiteralPath $installedDll).Hash -eq (Get-FileHash -LiteralPath (Join-Path $GameDataDir "sts2.dll")).Hash
    if ($sameGame) { $env:MPT_GAME_PACK = Join-Path $GameDir "SlayTheSpire2.pck" }
    $env:MPT_SCREENSHOTS = if ($Visual) { Join-Path $outputDir "screenshots" } else { "" }
    # Dummy is explicit in both modes: screenshots must never use the system audio device.
    $arguments = @("--path", ('"' + $testDir + '"'), "--log-file", ('"' + $logPath + '"'), "--audio-driver", "Dummy", "--quit-after", "1800")
    if ($Visual) { $arguments += @("--position", "-32000,-32000") } else { $arguments += "--headless" }
    $process = Start-Process -FilePath $GodotExe -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(60000)) { Stop-Process -Id $process.Id -Force; throw "Test process timed out." }
    if (!(Test-Path -LiteralPath $reportPath)) { throw "Test runner produced no report. See $logPath" }
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    $report | Add-Member -NotePropertyName gameSha256 -NotePropertyValue (Get-FileHash -LiteralPath (Join-Path $GameDataDir "sts2.dll")).Hash -Force
    $report | Add-Member -NotePropertyName modSha256 -NotePropertyValue (Get-FileHash -LiteralPath (Join-Path $testBin "MultiplayerTools.dll")).Hash -Force
    $report | Add-Member -NotePropertyName manifestSha256 -NotePropertyValue (Get-FileHash -LiteralPath $env:MPT_MANIFEST).Hash -Force
    $report | Add-Member -NotePropertyName nativeAssetsTested -NotePropertyValue $sameGame -Force
    if ($ModCharacters) {
        $inputs = Get-Content -LiteralPath $ModCharacters -Raw | ConvertFrom-Json
        $inputHashes = @(@{ id = 'RitsuLib.Runtime'; path = $inputs.runtime; sha256 = (Get-FileHash -LiteralPath $inputs.runtime).Hash })
        foreach ($mod in $inputs.mods) {
            $pack = if ($mod.pck) { $mod.pck } else { [IO.Path]::ChangeExtension($mod.dll, '.pck') }
            foreach ($file in @($mod.dll, $pack)) {
                $inputHashes += @{ id = $mod.id; path = $file; sha256 = (Get-FileHash -LiteralPath $file).Hash }
            }
        }
        $report | Add-Member -NotePropertyName modCharacterInputs -NotePropertyValue $inputHashes -Force
    }
    $report | Add-Member -NotePropertyName launchArguments -NotePropertyValue $arguments -Force
    $report | Add-Member -NotePropertyName screenshotMode -NotePropertyValue $(if ($Visual) { "hidden offscreen Windows renderer; not the headless display driver" } else { "none; headless display driver" }) -Force
    $report | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $reportPath -Encoding utf8
    if ($process.ExitCode -ne 0 -or $report.failed -ne 0 -or (Select-String -LiteralPath $logPath -Pattern "^ERROR:" -Quiet)) {
        Get-Content -LiteralPath $logPath -Tail 60 | Write-Host
        throw "Verification failed. See $reportPath"
    }
    Write-Host ("PASS: {0} groups / {1} assertions. Report: {2}" -f $report.results.Count, $report.assertions, $reportPath)
}
finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $saved[$name], "Process") }
}
