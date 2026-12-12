param(
    [string]$Config = "Release",
    [string]$GameDir = "F:\Steam\steamapps\common\Slay the Spire 2",
    [string]$GameDataDir = "",
    [string]$GodotExe = "D:\A-Developing\tools\Godot_v4.5.1\Godot_v4.5.1\Godot_v4.5.1-stable_mono_win64.exe",
    [switch]$SelfTestOnly,
    [switch]$SkipTests,
    [switch]$Archive,
    [switch]$Deploy
)
$ErrorActionPreference = "Stop"
$projectDir = $PSScriptRoot
$props = @("-p:GameDir=$GameDir")
if ($GameDataDir) { $props += "-p:GameDataDir=$GameDataDir" }
& dotnet build (Join-Path $projectDir "MultiplayerTools.csproj") @props -c $Config --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
$dll = Join-Path $projectDir ".godot\mono\temp\bin\$Config\MultiplayerTools.dll"
if (!$SkipTests -or $SelfTestOnly) { & (Join-Path $projectDir "test.ps1") -GameDir $GameDir -GameDataDir $GameDataDir -GodotExe $GodotExe -ModAssembly $dll }
if ($SelfTestOnly) { return }
$stage = Join-Path $projectDir "torelease"
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item -LiteralPath $dll -Destination (Join-Path $stage "MultiplayerTools.dll") -Force
Copy-Item -LiteralPath (Join-Path $projectDir "mod_manifest.json") -Destination (Join-Path $stage "mod_manifest.json") -Force
foreach ($name in @("MultiplayerTools.dll","mod_manifest.json")) {
    $source = if ($name -eq "MultiplayerTools.dll") { $dll } else { Join-Path $projectDir $name }
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath (Join-Path $stage $name)).Hash) { throw "Staging hash mismatch: $name" }
}
$release = Join-Path $projectDir "release"
New-Item -ItemType Directory -Path $release -Force | Out-Null
if ($Archive) {
    $manifest = Get-Content -LiteralPath (Join-Path $stage "mod_manifest.json") -Raw | ConvertFrom-Json
    $zip = Join-Path $release ("MultiplayerTools-v" + $manifest.version + "-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".zip")
    Compress-Archive -LiteralPath (Join-Path $stage "MultiplayerTools.dll"),(Join-Path $stage "mod_manifest.json") -DestinationPath $zip
    Write-Host "Archive: $zip"
}
if ($Deploy) {
    if (Get-Process -Name "SlayTheSpire2" -ErrorAction SilentlyContinue) { throw "Close the game before deployment." }
    $modsRoot = [IO.Path]::GetFullPath((Join-Path $GameDir "mods"))
    $destination = [IO.Path]::GetFullPath((Join-Path $modsRoot "MultiplayerTools"))
    if ([IO.Path]::GetDirectoryName($destination) -ne $modsRoot) { throw "Invalid deployment path." }
    $savedDeployment = Join-Path $release ("deployment-before-" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
    if (![IO.Path]::GetFullPath($savedDeployment).StartsWith([IO.Path]::GetFullPath($release) + [IO.Path]::DirectorySeparatorChar)) { throw "Invalid backup path." }
    # Move only this explicitly resolved mod folder; backups stay outside the recursively scanned mods tree.
    if (Test-Path -LiteralPath $destination) { Move-Item -LiteralPath $destination -Destination $savedDeployment }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    try {
        Copy-Item -LiteralPath (Join-Path $stage "MultiplayerTools.dll"),(Join-Path $stage "mod_manifest.json") -Destination $destination
        $legacyConfig = Join-Path $savedDeployment "config.json"
        $settingsDir = Join-Path ([Environment]::GetFolderPath("ApplicationData")) "SlayTheSpire2\mods_settings"
        if ((Test-Path -LiteralPath $legacyConfig) -and !(Test-Path -LiteralPath (Join-Path $settingsDir "MultiplayerTools.json"))) {
            New-Item -ItemType Directory -Path $settingsDir -Force | Out-Null
            Copy-Item -LiteralPath $legacyConfig -Destination (Join-Path $settingsDir "MultiplayerTools.json")
        }
        Write-Host "Deployed: $destination; previous package: $savedDeployment"
    }
    catch {
        foreach ($name in @("MultiplayerTools.dll","mod_manifest.json")) {
            $partial = Join-Path $destination $name
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial }
        }
        Remove-Item -LiteralPath $destination
        if (Test-Path -LiteralPath $savedDeployment) { Move-Item -LiteralPath $savedDeployment -Destination $destination }
        throw
    }
}
if ($Deploy) { Write-Host "Build/staging/deployment complete." }
else { Write-Host "Build/staging complete. Deployment requires -Deploy." }
