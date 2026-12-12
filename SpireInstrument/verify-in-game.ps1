<# Test the package already present under GameDir. Never build or deploy the mod from a verification run.
   -SkipDeploy skips comparing this package with staging, e.g. for an archived package. #>
[CmdletBinding()]
param(
 [string]$GameDir='F:\Steam\steamapps\common\Slay the Spire 2',
 [int]$TimeoutSec=180, [switch]$SkipDeploy,[switch]$KeepMarker,[switch]$ShowLog,[switch]$Capture,
 [ValidatePattern('^\d{3,5}x\d{3,5}$')][string]$Resolution='2560x1440',[string]$ShotDir='D:\A-Developing\tmp\spireinstrument-shots'
)
$ErrorActionPreference='Stop'
$exe=Join-Path $GameDir 'SlayTheSpire2.exe'
if(-not(Test-Path -LiteralPath $exe)){throw 'Game executable missing'}
if(Get-Process -Name 'SlayTheSpire2' -ErrorAction SilentlyContinue){throw 'Game already running; existing processes will not be touched'}
foreach($file in 'SpireInstrument.dll','mod_manifest.json'){
 $installed=Join-Path $GameDir "mods\SpireInstrument\$file"
 if(-not(Test-Path -LiteralPath $installed -PathType Leaf)){throw "Test package missing: $installed"}
 $stagedFile=Join-Path $PSScriptRoot "torelease\$file"
 if(-not $SkipDeploy -and (Test-Path -LiteralPath $stagedFile) -and (Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $stagedFile).Hash){
  throw "Test package differs from staging: $file. Prepare the intended -GameDir or use -SkipDeploy to test it as-is."
 }
}
$expectedVersion=(Get-Content (Join-Path $GameDir 'mods\SpireInstrument\mod_manifest.json') -Raw|ConvertFrom-Json).version
$runDir=Join-Path $ShotDir 'run'
$appData=Join-Path $runDir 'Roaming'
$tempData=Join-Path $runDir 'Temp'
$saveDir=Join-Path $appData 'SlayTheSpire2\default\1'
New-Item -ItemType Directory -Path $saveDir,$tempData -Force|Out-Null
$disabled=@()
foreach($manifestPath in(Get-ChildItem -LiteralPath (Join-Path $GameDir 'mods') -Recurse -File -Filter '*.json')){
 try{
  $m=Get-Content $manifestPath.FullName -Raw|ConvertFrom-Json
  if($m.id -and ($null -ne $m.has_dll -or $null -ne $m.has_pck) -and $m.id -notin @('SpireInstrument','STS2-RitsuLib')){
   $disabled+=[pscustomobject]@{id=[string]$m.id;source='mods_directory';is_enabled=$false}
  }
 }catch{}
}
# Godot's Dummy driver does not control the game's FMOD mixer.
$width,$height=$Resolution -split 'x'
$settings=@{
 schema_version=8;language='zhs';seen_ea_disclaimer=$true;skip_intro_logo=$true
 fullscreen=$false;window_size=@{X=[int]$width;Y=[int]$height}
 volume_master=0;volume_bgm=0;volume_ambience=0;volume_sfx=0
 mod_settings=@{mods_enabled=$true;mod_list=$disabled}
}
$settings|ConvertTo-Json -Depth 100|Set-Content -LiteralPath (Join-Path $saveDir 'settings.save') -Encoding utf8NoBOM
$modSettingsDir=Join-Path $appData 'SlayTheSpire2\mods_settings'
New-Item -ItemType Directory -Path $modSettingsDir -Force|Out-Null
'{"UiScalePercent":115,"PanelSize":"Standard","PanelVisible":true,"Layout":"Sky15","CompletedQuickStart":false}'|Set-Content -LiteralPath (Join-Path $modSettingsDir 'SpireInstrument.json') -Encoding utf8NoBOM
$marker=Join-Path $tempData 'spireinstrument-selftest'
$ritsuTarget=Join-Path $GameDir 'mods\STS2-RitsuLib'
$staged=$false
$proc=$null
$startTime=Get-Date
$exitCode=1
try{
 if(-not(Test-Path -LiteralPath $ritsuTarget)){Copy-Item -LiteralPath 'F:\Steam\steamapps\workshop\content\2868840\3747602295' -Destination $ritsuTarget -Recurse;$staged=$true}
 Set-Content -LiteralPath $marker -Value 'selftest' -Encoding ascii
 $gameArgs=@('--force-steam=off','--audio-driver','Dummy')
 # --position places Godot at startup. -wpos prevents STS2 from centering it again when applying settings.
 if($Capture){$gameArgs+=@('--windowed','--resolution',$Resolution,'--position','-25000,-25000','-wpos','-25000','-25000')}else{$gameArgs+='--headless'}
 $outFile=Join-Path $runDir 'stdout.log';$errFile=Join-Path $runDir 'stderr.log'
 $launch=@{FilePath=$exe;WorkingDirectory=$GameDir;ArgumentList=$gameArgs;PassThru=$true;WindowStyle='Hidden';RedirectStandardOutput=$outFile;RedirectStandardError=$errFile;Environment=@{APPDATA=$appData;TEMP=$tempData;TMP=$tempData}}
 $proc=Start-Process @launch
 Write-Output "Isolated self-test PID=$($proc.Id), version=$expectedVersion, capture=$Capture"
 if(-not $proc.WaitForExit($TimeoutSec*1000)){& taskkill /PID $proc.Id /T /F|Out-Null;throw 'Self-test timeout'}
 $proc.Refresh()
 $text=Get-Content -LiteralPath $outFile -Raw
 $logs=Get-ChildItem -LiteralPath (Join-Path $appData 'SlayTheSpire2\logs') -Filter '*.log' -ErrorAction SilentlyContinue|Where-Object {$_.LastWriteTime -ge $startTime.AddSeconds(-2)}
 foreach($f in $logs){$text+=[Environment]::NewLine+(Get-Content -LiteralPath $f.FullName -Raw)}
 $result=[regex]::Match($text,'RESULT=(\w+) failures=(\d+)')
 $version=[regex]::Match($text,'\[SpireInstrument\] v([^\s]+) initialized\.')
 $failLines=@($text -split [Environment]::NewLine|Where-Object {$_ -match '\[SELFTEST\] FAIL:|step threw|\[SpireInstrument\] init failed'})
 if($ShowLog){$text -split [Environment]::NewLine|Where-Object {$_ -match 'SpireInstrument'}|Write-Output}
 $failLines|Write-Output
 $shots=@()
 if($Capture){
  $shots=@(Get-ChildItem -LiteralPath (Join-Path $appData 'SlayTheSpire2') -Filter 'spireinstrument_*.png'|Where-Object {$_.LastWriteTime -ge $startTime.AddSeconds(-2)})
  foreach($shot in $shots){Copy-Item -LiteralPath $shot.FullName -Destination (Join-Path $ShotDir $shot.Name) -Force}
  Write-Output "Captured $($shots.Count) frames in $ShotDir"
 }
 $completeShots=$shots.Count -ge 13 -and $shots.Name -contains 'spireinstrument_12_echo_sky.png' -and $shots.Name -contains 'spireinstrument_13_echo_genshin.png'
 $ok=$result.Success -and $result.Groups[1].Value -eq 'PASS' -and $result.Groups[2].Value -eq '0' -and $version.Success -and $version.Groups[1].Value -eq $expectedVersion -and $proc.ExitCode -eq 0 -and $failLines.Count -eq 0 -and (-not $Capture -or $completeShots)
 $summary=[pscustomobject]@{version=$expectedVersion;result=$result.Value;exitCode=$proc.ExitCode;isolated=$true;dummyAudio=$true;capture=[bool]$Capture;screenshots=$shots.Count;passed=$ok;runAt=$startTime.ToString('o')}
 $summary|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $runDir 'verification.json') -Encoding utf8NoBOM
 $summary|ConvertTo-Json -Compress|Write-Output
 if($ok){$exitCode=0}
}finally{
 if(-not $KeepMarker -and(Test-Path -LiteralPath $marker)){Remove-Item -LiteralPath $marker -Force}
 if($staged){
  $resolved=[IO.Path]::GetFullPath($ritsuTarget)
  if($resolved -ne [IO.Path]::GetFullPath((Join-Path $GameDir 'mods\STS2-RitsuLib'))){throw 'Unexpected staged dependency path'}
  Remove-Item -LiteralPath $resolved -Recurse -Force
 }
}
exit $exitCode
