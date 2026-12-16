# Applies only to an isolated win-x64 publish directory; never to a live install.
param([Parameter(Mandatory=$true)][string]$Stage,[ValidateSet('Apply','Verify')][string]$Mode='Verify')
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$stagePath=[IO.Path]::GetFullPath($Stage).TrimEnd('\')
if(!(Test-Path (Join-Path $stagePath 'BilgeScan.exe'))){throw 'NATIVE_STAGE_NOT_APP'}
$allowed=[IO.Path]::GetFullPath((Join-Path $repo 'artifacts')).TrimEnd('\')+'\'
if($Mode -eq 'Apply' -and !$stagePath.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'NATIVE_STAGE_OUTSIDE_ARTIFACTS'}
$lock=Get-Content (Join-Path $PSScriptRoot 'native-win-x64.lock.json') -Raw|ConvertFrom-Json
if($lock.schema -ne 'bilgescan-native-win-x64/1' -or $lock.architecture -ne 'win-x64' -or @($lock.files).Count -ne 31){throw 'NATIVE_LOCK_SCHEMA'}
$cache=Join-Path $repo 'artifacts\native-win-x64'
function Check-File($root,$entry){
 $path=Join-Path $root $entry.path
 if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "NATIVE_FILE_MISSING $($entry.path)"}
 if((Get-Item -LiteralPath $path).Length -ne [long]$entry.bytes -or (Get-FileHash -LiteralPath $path).Hash -ne $entry.sha256){throw "NATIVE_FILE_HASH $($entry.path)"}
}
if($Mode -eq 'Apply'){
 foreach($entry in $lock.files){Check-File $cache $entry}
 foreach($entry in $lock.files){
  $dest=Join-Path $stagePath $entry.path
  New-Item -ItemType Directory -Force (Split-Path $dest)|Out-Null
  Copy-Item -LiteralPath (Join-Path $cache $entry.path) -Destination $dest -Force
 }
 # The Win32 TWAIN worker stays. Remove ONLY non-target copies of OCR/PDF engines.
 foreach($dir in @('_win32','_winarm','_linux','_linuxarm','_mac','_macarm')){
  foreach($name in @('tesseract.exe','pdfium.dll')){
   $file=Join-Path $stagePath "$dir\$name"
   if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file -Force}
  }
 }
 Copy-Item (Join-Path $PSScriptRoot 'native-win-x64.lock.json') (Join-Path $stagePath 'licenses\native-win-x64.lock.json') -Force
}
foreach($entry in $lock.files){Check-File $stagePath $entry}
$expected=@('_win64\pdfium.dll','_win64\tesseract.exe')
$actual=@(Get-ChildItem $stagePath -Recurse -File|Where-Object Name -in @('pdfium.dll','tesseract.exe')|ForEach-Object{$_.FullName.Substring($stagePath.Length+1)}|Sort-Object)
if($actual.Count -ne 2 -or (Compare-Object $expected $actual)){throw 'UNEXPECTED_NATIVE_COPY'}
if(!(Get-ChildItem $stagePath -Recurse -Filter 'NAPS2.Worker.exe' -File|Select-Object -First 1)){throw 'TWAIN_WORKER_MISSING'}
$shipped=Join-Path $stagePath 'licenses\native-win-x64.lock.json'
if(!(Test-Path $shipped) -or (Get-FileHash $shipped).Hash -ne (Get-FileHash (Join-Path $PSScriptRoot 'native-win-x64.lock.json')).Hash){throw 'NATIVE_LOCK_COPY'}
Write-Output "NATIVE_WIN_X64_$($Mode.ToUpperInvariant())_PASS"