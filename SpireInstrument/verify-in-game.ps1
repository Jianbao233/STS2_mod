<# Isolated engine verification; Dummy audio, hidden real renderer for screenshots. #>
[CmdletBinding()]
param(
 [string]$GameDir='F:\Steam\steamapps\common\Slay the Spire 2',
 [int]$TimeoutSec=180, [switch]$SkipDeploy,[switch]$KeepMarker,[switch]$ShowLog,[switch]$Capture,
 [string]$Resolution='2560x1440',[string]$ShotDir='D:\A-Developing\tmp\spireinstrument-shots'
)
$ErrorActionPreference='Stop'
$exe=Join-Path $GameDir 'SlayTheSpire2.exe'
if(-not(Test-Path -LiteralPath $exe)){throw 'Game executable missing'}
if(Get-Process -Name 'SlayTheSpire2' -ErrorAction SilentlyContinue){throw 'Game already running; existing processes will not be touched'}
if(-not $SkipDeploy){& (Join-Path $PSScriptRoot 'build.ps1');if($LASTEXITCODE -ne 0){exit 1}}
$expectedVersion=(Get-Content (Join-Path $PSScriptRoot 'mod_manifest.json') -Raw|ConvertFrom-Json).version
$runDir=Join-Path $ShotDir 'run'
$appData=Join-Path $runDir 'Roaming'
$tempData=Join-Path $runDir 'Temp'
$saveDir=Join-Path $appData 'SlayTheSpire2\default\1'
New-Item -ItemType Directory -Path $saveDir,$tempData -Force|Out-Null
$sourceSettings=Join-Path $env:APPDATA 'SlayTheSpire2\default\1\settings.save'
$settings=if(Test-Path -LiteralPath $sourceSettings){Get-Content $sourceSettings -Raw|ConvertFrom-Json}else{[pscustomobject]@{schema_version=8;mod_settings=$null;seen_ea_disclaimer=$true}}
$disabled=@()
foreach($manifestPath in(Get-ChildItem -LiteralPath (Join-Path $GameDir 'mods') -Recurse -File -Filter '*.json')){
 try{
  $m=Get-Content $manifestPath.FullName -Raw|ConvertFrom-Json
  if($m.id -and ($null -ne $m.has_dll -or $null -ne $m.has_pck) -and $m.id -notin @('SpireInstrument','STS2-RitsuLib')){
   $disabled+=[pscustomobject]@{id=[string]$m.id;source='mods_directory';is_enabled=$false}
  }
 }catch{}
}
$settings|Add-Member -NotePropertyName mod_settings -NotePropertyValue ([pscustomobject]@{mods_enabled=$true;mod_list=$disabled}) -Force
$settings|Add-Member -NotePropertyName seen_ea_disclaimer -NotePropertyValue $true -Force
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
 if($Capture){$gameArgs+=@('--windowed','--resolution',$Resolution,'--position','40,40')}else{$gameArgs+='--headless'}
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
 $ok=$result.Success -and $result.Groups[1].Value -eq 'PASS' -and $result.Groups[2].Value -eq '0' -and $version.Success -and $version.Groups[1].Value -eq $expectedVersion -and $proc.ExitCode -eq 0 -and $failLines.Count -eq 0 -and (-not $Capture -or $shots.Count -ge 9)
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
