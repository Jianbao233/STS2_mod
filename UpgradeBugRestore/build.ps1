param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [switch]$NoDeploy,
    [string]$GameModsDir = "F:\Steam\steamapps\common\Slay the Spire 2\mods"
)
$ErrorActionPreference = 'Stop'
$modId = 'UpgradeBugRestore'
$manifest = Join-Path $PSScriptRoot 'mod_manifest.json'
$version = (Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).version
dotnet build (Join-Path $PSScriptRoot "$modId.csproj") -c $Configuration --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$dll = Join-Path $PSScriptRoot ".godot\mono\temp\bin\$Configuration\$modId.dll"
if ([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3) -ne $version) {
    throw 'The manifest version differs from the compiled assembly.'
}
$stage = Join-Path $PSScriptRoot 'torelease'
$targets = @($stage)
if (!$NoDeploy) {
    $primary = Join-Path $GameModsDir $modId
    $alternate = Join-Path $env:APPDATA "SlayTheSpire2\mods\$modId"
    $targets += if ((Test-Path -LiteralPath $primary) -or
        ((Test-Path -LiteralPath $GameModsDir) -and !(Test-Path -LiteralPath $alternate))) { $primary } else { $alternate }
}
foreach ($dir in $targets) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Copy-Item -LiteralPath $dll,$manifest -Destination $dir -Force
    Write-Host "$modId $version -> $dir"
}
