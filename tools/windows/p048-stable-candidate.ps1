# Local unsigned stable candidate only. Never install on the active RC2 machine. No signing, deployment or installation.
[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$TesseractZip,
 [Parameter(Mandatory=$true)][string]$PdfiumTgz,
 [Parameter(Mandatory=$true)][string]$OcrInputDirectory,
 [Parameter(Mandatory=$true)][string]$VpkToolDirectory,
 [string]$OfflineNugetSource
)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$u=New-Object Text.UTF8Encoding($false)
function Assert-FileHash($path,$hash){if(!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash){throw "INPUT_HASH $path"}}
function Check-Exit($label){if($LASTEXITCODE -ne 0){throw "$label exit=$LASTEXITCODE"}}
Push-Location $repo
try {
 if(@(git status --porcelain).Count){throw 'DIRTY_SOURCE'}
 $commit=(git rev-parse HEAD).Trim();Check-Exit 'GIT'
 if($commit -notmatch '^[0-9a-f]{40}$'){throw 'SOURCE_SHA'}
 if((dotnet --version).Trim() -ne '10.0.302'){throw 'SDK_VERSION'}
 $lock=Get-Content (Join-Path $PSScriptRoot 'native-win-x64.lock.json') -Raw|ConvertFrom-Json
 if($lock.schema -ne 'bilgescan-native-win-x64/1' -or @($lock.files).Count -ne 31){throw 'NATIVE_LOCK'}
 Assert-FileHash $TesseractZip $lock.tesseract.archive_sha256
 Assert-FileHash $PdfiumTgz $lock.pdfium.archive_sha256
 $ocr=@(
  @{src='eng.traineddata';dest='tessdata/eng.traineddata';hash='7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2'},
  @{src='tur.traineddata';dest='tessdata/tur.traineddata';hash='7393381111E1152420FC4092CB44EEF4237580D21B92BF30D7D221AAD192C6B7'},
  @{src='LICENSE-tessdata_fast.txt';dest='licenses/tessdata_fast-LICENSE.txt';hash='CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30'}
 )
 foreach($entry in $ocr){Assert-FileHash (Join-Path $OcrInputDirectory $entry.src) $entry.hash}
 $vpk=Join-Path $VpkToolDirectory 'vpk.exe'
 if(!(Test-Path -LiteralPath $vpk -PathType Leaf)){throw 'VPK_MISSING'}
 $toolList=(& dotnet tool list --tool-path $VpkToolDirectory|Out-String);Check-Exit 'VPK_LIST'
 if($toolList -notmatch '(?m)^vpk\s+1\.2\.161\s+'){throw 'VPK_VERSION'}
 $root=Join-Path $repo ('artifacts/p048-stable-candidate-'+[Guid]::NewGuid().ToString('N'))
 $stage=Join-Path $root 'stage';$output=Join-Path $root 'packages'
 New-Item -ItemType Directory -Path $root,$stage,$output|Out-Null
 $env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_NOLOGO='1'
 $project='src/BilgeScan.App/BilgeScan.App.csproj'
 $options=@('-r','win-x64','-p:SelfContained=true','-p:RuntimeFrameworkVersion=10.0.16','-p:NuGetLockFilePath=packages.win-x64.lock.json','-p:Version=1.0.0','-p:ContinuousIntegrationBuild=true')
 $restore=@()
 if($OfflineNugetSource){$restore=@('--source',$OfflineNugetSource,'-p:NuGetAudit=false')}
 & dotnet restore $project @options --locked-mode @restore;Check-Exit 'RESTORE'
 & dotnet publish $project -c Release @options --no-restore -o $stage;Check-Exit 'PUBLISH'
 $rt=Get-Content (Join-Path $stage 'BilgeScan.runtimeconfig.json') -Raw|ConvertFrom-Json
 $version=(Get-Item (Join-Path $stage 'BilgeScan.exe')).VersionInfo.ProductVersion
 if($version -ne "1.0.0+$commit" -or $rt.runtimeOptions.includedFrameworks[0].version -ne '10.0.16' -or !(Test-Path (Join-Path $stage 'coreclr.dll'))){throw 'RUNTIME_VERSION'}
 if(!(Test-Path (Join-Path $repo 'artifacts/native-win-x64'))){& (Join-Path $PSScriptRoot 'p036-native-cache.ps1') -TesseractZip $TesseractZip -PdfiumTgz $PdfiumTgz}
 & (Join-Path $PSScriptRoot 'p036-native-win-x64.ps1') -Stage $stage -Mode Apply
 foreach($e in $ocr){$dest=Join-Path $stage $e.dest;New-Item -ItemType Directory -Force (Split-Path $dest)|Out-Null;Copy-Item -LiteralPath (Join-Path $OcrInputDirectory $e.src) -Destination $dest;Assert-FileHash $dest $e.hash}
 & (Join-Path $PSScriptRoot 'p036-native-win-x64.ps1') -Stage $stage -Mode Verify
 function Views($path){$b=[IO.File]::ReadAllBytes($path);@([Text.Encoding]::ASCII.GetString($b),[Text.Encoding]::Unicode.GetString($b,0,$b.Length-($b.Length%2)),[Text.Encoding]::Unicode.GetString($b,1,($b.Length-1)-(($b.Length-1)%2)))}
 $views=@(Views (Join-Path $stage 'BilgeScan.dll'));$core=@(Views (Join-Path $stage 'BilgeScan.Core.dll'))
 function Has($v,$s){return [bool]($v|Where-Object {$_.Contains($s)}|Select-Object -First 1)}
 $pubSource=[IO.File]::ReadAllText((Join-Path $repo 'src/BilgeScan.App/Updates/UpdateTrustStore.cs'))
 $m=[regex]::Match($pubSource,'\("pia-bilgescan-2026-1",\s*"([A-Za-z0-9+/=]+)"\)')
 if(!$m.Success){throw 'TRUST_KEY_SOURCE'}
 $pub=$m.Groups[1].Value
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$fp=[BitConverter]::ToString($sha.ComputeHash([Convert]::FromBase64String($pub))).Replace('-','')}finally{$sha.Dispose()}
 if($fp -ne '3E47406846E33561546B017B5CC4152D736D3277478729774FA1759AEA04A3CC' -or !(Has $views $pub) -or !(Has $views 'pia-bilgescan-2026-1') -or !(Has ($views+$core) 'https://update.piateknoloji.net')){throw 'TRUST_MARKERS'}
 foreach($bad in @('BilgeScanUpdateTestPublicKey','BilgeScanUpdateTestPackId','BILGESCAN_UPDATE_URL','BILGESCAN_TEST_DATA_DIR','--guncelleme-testi','--surum-yaz','P008ATest','http://127.0.0.1')){if(Has ($views+$core) $bad){throw "TEST_HOOK $bad"}}
 foreach($required in @('licenses/dotnet-runtime-LICENSE.txt','licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt','LICENSE.txt','THIRD-PARTY-NOTICES.md')){if(!(Test-Path (Join-Path $stage $required))){throw "NOTICE_MISSING $required"}}
 if(Test-Path (Join-Path $stage 'portable.txt')){throw 'PORTABLE_MARKER'}
 Copy-Item (Join-Path $repo 'tools/native/ocr/p047r1') (Join-Path $stage 'licenses/p047r1') -Recurse
 $inventory=@(Get-ChildItem $stage -Recurse -Force -File|ForEach-Object{@{path=$_.FullName.Substring($stage.Length+1).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName).Hash}})
 $id='PiaTeknoloji.BilgeScan';$channel='win-x64-stable'
 $notes=Join-Path $root 'notes.md';[IO.File]::WriteAllText($notes,'Unsigned 1.0.0 candidate. Do not install on the active system or distribute before release approval.',$u)
 & $vpk pack --packId $id --packVersion '1.0.0' --packDir $stage --mainExe BilgeScan.exe --packTitle 'BILGE Scan' --packAuthors 'PIA Teknoloji' --channel $channel --runtime win-x64 --icon (Join-Path $repo 'src/BilgeScan.App/Assets/BilgeScan.ico') --releaseNotes $notes --shortcuts 'Desktop,StartMenuRoot' -o $output
 Check-Exit 'VELOPACK'
 $pkg=@(Get-ChildItem $output -File|ForEach-Object{@{file=$_.Name;bytes=$_.Length;sha256=(Get-FileHash $_.FullName).Hash}})
 foreach($suffix in @('-Setup.exe','-Portable.zip','-full.nupkg')){if(@($pkg|Where-Object {$_.file.EndsWith($suffix)}).Count -ne 1){throw "PACKAGE_MISSING $suffix"}}
 Add-Type -AssemblyName System.IO.Compression.FileSystem
 $results=@()
 foreach($spec in @(@{suffix='-full.nupkg';prefix='lib/app/'},@{suffix='-Portable.zip';prefix='current/'})){
  $file=@($pkg|Where-Object {$_.file.EndsWith($spec.suffix)})[0];$zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $output $file.file))
  try{
   $map=@{};foreach($entry in $zip.Entries){$name=$entry.FullName.Replace('\','/');if($map.ContainsKey($name) -or $name -match '(^|/)\.\.(/|$)|^/|^[A-Za-z]:'){throw 'ARCHIVE_PATH'};$map[$name]=$entry}
   $same=0;$omitted=@()
   foreach($entry in $inventory){
    $name=$spec.prefix+$entry.path
    if(!$map.ContainsKey($name)){if($entry.path.EndsWith('.pdb') -or $entry.path -eq 'createdump.exe'){$omitted+=@($entry.path);continue};throw "PAYLOAD_MISSING $name"}
    $z=$map[$name];$stream=$z.Open();$sha=[Security.Cryptography.SHA256]::Create()
    try{$hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose();$sha.Dispose()}
    if($hash -ne $entry.sha256 -or $z.Length -ne $entry.bytes){throw "PAYLOAD_CHANGED $name"};$same++
   }
   if($spec.prefix -eq 'current/' -and !$map.ContainsKey('.portable')){throw 'PORTABLE_LAYOUT'}
   $results+=@(@{file=$file.file;identical=$same;omitted=$omitted})
  }finally{$zip.Dispose()}
 }
 $full=@($pkg|Where-Object {$_.file.EndsWith('-full.nupkg')})[0]
 $feed=Get-Content (Join-Path $output 'releases.win-x64-stable.json') -Raw|ConvertFrom-Json
 if(@($feed.Assets).Count -ne 1 -or $feed.Assets[0].PackageId -ne $id -or $feed.Assets[0].Version -ne '1.0.0' -or $feed.Assets[0].SHA256 -ne $full.sha256 -or $feed.Assets[0].Size -ne $full.bytes){throw 'FEED_HASH'}
 $setup=@($pkg|Where-Object {$_.file.EndsWith('-Setup.exe')})[0]
 if((Get-AuthenticodeSignature (Join-Path $output $setup.file)).Status.ToString() -ne 'NotSigned'){throw 'UNEXPECTED_SIGNATURE'}
 if(@(git status --porcelain).Count){throw 'SOURCE_CHANGED'}
 $report=@{state='UNSIGNED_STABLE_CANDIDATE_PASS';source=$commit;version=$version;runtime='10.0.16';native_files=31;ocr_assets=3;stage_files=$inventory.Count;archives=$results;packages=$pkg;installation='NOT_TESTED';signed=$false;published=$false;offline_restore=[bool]$OfflineNugetSource}
 [IO.File]::WriteAllText((Join-Path $root 'stage-inventory.json'),($inventory|ConvertTo-Json -Depth 6),$u)
 [IO.File]::WriteAllText((Join-Path $root 'report.json'),($report|ConvertTo-Json -Depth 9),$u)
 Write-Output "STABLE_CANDIDATE_PASS $root"
} finally {Pop-Location}