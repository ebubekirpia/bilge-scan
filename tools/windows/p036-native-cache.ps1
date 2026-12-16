# Recreate the ignored native input cache from exact, preverified archives.
param(
 [Parameter(Mandatory=$true)][string]$TesseractZip,
 [Parameter(Mandatory=$true)][string]$PdfiumTgz
)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$lock=Get-Content (Join-Path $PSScriptRoot 'native-win-x64.lock.json') -Raw|ConvertFrom-Json
if($lock.schema -ne 'bilgescan-native-win-x64/1' -or @($lock.files).Count -ne 31){throw 'NATIVE_LOCK_SCHEMA'}
if((Get-FileHash -LiteralPath $TesseractZip).Hash -ne $lock.tesseract.archive_sha256 -or (Get-FileHash -LiteralPath $PdfiumTgz).Hash -ne $lock.pdfium.archive_sha256){throw 'NATIVE_ARCHIVE_HASH'}
$artifacts=Join-Path $repo 'artifacts'
New-Item -ItemType Directory -Force $artifacts|Out-Null
$cache=Join-Path $artifacts 'native-win-x64'
if(Test-Path -LiteralPath $cache){throw 'NATIVE_CACHE_ALREADY_EXISTS'}
$scratch=Join-Path $artifacts ('native-cache-'+[Guid]::NewGuid().ToString('N'))
$t=Join-Path $scratch 'ocr';$p=Join-Path $scratch 'pdf';$stage=Join-Path $scratch 'stage'
New-Item -ItemType Directory -Path $t,$p,$stage|Out-Null
try {
 Expand-Archive -LiteralPath $TesseractZip -DestinationPath $t
 & tar.exe -xzf $PdfiumTgz -C $p
 if($LASTEXITCODE -ne 0){throw 'PDFIUM_EXTRACT'}
 foreach($entry in $lock.files){
  $rel=[string]$entry.path
  if($rel -eq '_win64/tesseract.exe'){$src=Join-Path $t 'tesseract.exe'}
  elseif($rel -eq '_win64/pdfium.dll'){$src=Join-Path $p 'bin\pdfium.dll'}
  elseif($rel -match '^licenses/native-tesseract-5\.5\.5/[A-Za-z0-9_.-]+$'){$src=Join-Path (Join-Path $t 'licenses') (Split-Path $rel -Leaf)}
  elseif($rel -eq 'licenses/native-pdfium-161.0.8206.0/upstream-LICENSE.txt'){$src=Join-Path $p 'LICENSE'}
  elseif($rel -match '^licenses/native-pdfium-161\.0\.8206\.0/[A-Za-z0-9_.-]+$'){$src=Join-Path (Join-Path $p 'licenses') (Split-Path $rel -Leaf)}
  else{throw 'NATIVE_LOCK_PATH'}
  if((Get-Item -LiteralPath $src).Length -ne [long]$entry.bytes -or (Get-FileHash -LiteralPath $src).Hash -ne $entry.sha256){throw "NATIVE_ENTRY_HASH $rel"}
  $dst=Join-Path $stage $rel
  New-Item -ItemType Directory -Force (Split-Path $dst)|Out-Null
  Copy-Item -LiteralPath $src -Destination $dst
  if((Get-FileHash -LiteralPath $dst).Hash -ne $entry.sha256){throw 'NATIVE_CACHE_COPY_HASH'}
 }
 Move-Item -LiteralPath $stage -Destination $cache
 Write-Output 'NATIVE_CACHE_PREPARED_PASS'
}
finally { if(Test-Path -LiteralPath $scratch){Remove-Item -LiteralPath $scratch -Recurse -Force} }