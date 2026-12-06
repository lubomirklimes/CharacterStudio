#Requires -Version 7
<#
.SYNOPSIS
  Self-test of Test-ReleaseAssets.ps1: a valid asset directory passes, and damaged, incomplete or wrongly versioned copies of it
  are rejected. Used by ci.yml after the release assets are built; works on copies in a temporary folder.
#>
param(
  [Parameter(Mandatory)][string]$Directory,
  [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression

$validator = Join-Path $PSScriptRoot 'Test-ReleaseAssets.ps1'
$Directory = (Resolve-Path -LiteralPath $Directory).Path
$app = "CharacterStudio-$Version-win-x64.zip"
$cli = "CharacterStudio.Cli-$Version-win-x64.zip"
$work = Join-Path ([IO.Path]::GetTempPath()) "characterstudio-validator-test-$([Guid]::NewGuid().ToString('N'))"

function Write-Sums([string]$dir) {
  $sums = Get-ChildItem -LiteralPath $dir -File | Where-Object Name -ne 'SHA256SUMS.txt' | Sort-Object Name | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n"
  }
  [IO.File]::WriteAllText((Join-Path $dir 'SHA256SUMS.txt'), -join $sums)
}
function Edit-Zip([string]$path, [scriptblock]$change) {
  $zip = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Update)
  try { & $change $zip } finally { $zip.Dispose() }
}
function Add-Entry($zip, [string]$name, [string]$text) {
  $writer = [IO.StreamWriter]::new($zip.CreateEntry($name).Open()); try { $writer.Write($text) } finally { $writer.Dispose() }
}

# Each case: a name, the expected rejection (a fragment of the message), and a change applied to a fresh copy of the assets.
$cases = [ordered]@{
  'missing SHA256SUMS.txt' = 'missing: SHA256SUMS.txt', { param($d) Remove-Item (Join-Path $d 'SHA256SUMS.txt') }
  'missing CLI archive' = "missing: $cli", { param($d) Remove-Item (Join-Path $d $cli); Write-Sums $d }
  'unexpected extra asset' = 'unexpected: notes.txt', { param($d) Set-Content (Join-Path $d 'notes.txt') 'x' }
  'archive renamed to another version' = 'missing:', { param($d) Rename-Item (Join-Path $d $app) ($app.Replace($Version, '9.9.9')); Write-Sums $d }
  'archive changed after checksums' = "checksum mismatch: $app", { param($d) $f = [IO.File]::Open((Join-Path $d $app), 'Open'); try { $f.Seek(-100, 'End') | Out-Null; $f.WriteByte(0) } finally { $f.Dispose() } }
  'truncated archive' = 'not a readable ZIP', { param($d) $f = [IO.File]::Open((Join-Path $d $cli), 'Open'); try { $f.SetLength([long]($f.Length / 2)) } finally { $f.Dispose() }; Write-Sums $d }
  'damaged entry data' = 'is damaged at', {
    param($d)
    $path = Join-Path $d $cli
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try { $entry = $zip.Entries | Where-Object { $_.CompressedLength -gt 100000 } | Select-Object -First 1; $name = $entry.FullName } finally { $zip.Dispose() }
    # The local header of that entry, then a byte in the middle of its compressed data.
    $bytes = [IO.File]::ReadAllBytes($path)
    $header = [Text.Encoding]::Latin1.GetString($bytes).IndexOf("PK`u{3}`u{4}" + '', 0) # first local header
    do {
      $nameLength = [BitConverter]::ToUInt16($bytes, $header + 26); $extraLength = [BitConverter]::ToUInt16($bytes, $header + 28)
      $entryName = [Text.Encoding]::UTF8.GetString($bytes, $header + 30, $nameLength)
      $data = $header + 30 + $nameLength + $extraLength
      if ($entryName -ceq $name) { break }
      $header = $data + [BitConverter]::ToUInt32($bytes, $header + 18)
    } while ($true)
    $bytes[$data + 50000] = $bytes[$data + 50000] -bxor 0x10
    [IO.File]::WriteAllBytes($path, $bytes); Write-Sums $d
  }
  'missing third-party notices' = 'lacks THIRD-PARTY-NOTICES.txt', { param($d) Edit-Zip (Join-Path $d $app) { param($z) $z.GetEntry('THIRD-PARTY-NOTICES.txt').Delete() }; Write-Sums $d }
  'missing runtime license' = 'lacks licenses/Microsoft.NETCore.App.Runtime.win-x64/LICENSE.TXT', { param($d) Edit-Zip (Join-Path $d $cli) { param($z) $z.GetEntry('licenses/Microsoft.NETCore.App.Runtime.win-x64/LICENSE.TXT').Delete() }; Write-Sums $d }
  'not self-contained' = 'lacks coreclr.dll', { param($d) Edit-Zip (Join-Path $d $cli) { param($z) $z.GetEntry('coreclr.dll').Delete() }; Write-Sums $d }
  'symbols included' = "unintended file 'characterstudio.pdb'", { param($d) Edit-Zip (Join-Path $d $cli) { param($z) Add-Entry $z 'characterstudio.pdb' 'x' }; Write-Sums $d }
  'test assembly included' = 'unintended file', { param($d) Edit-Zip (Join-Path $d $app) { param($z) Add-Entry $z 'CharacterStudio.App.Tests.dll' 'x' }; Write-Sums $d }
  'character included' = 'unintended file', { param($d) Edit-Zip (Join-Path $d $app) { param($z) Add-Entry $z 'Characters/Panda.acs' 'x' }; Write-Sums $d }
  'local settings included' = 'unintended file', { param($d) Edit-Zip (Join-Path $d $app) { param($z) Add-Entry $z 'recent-documents.json' '[]' }; Write-Sums $d }
  'developer path in a file' = 'contains the local path', { param($d) Edit-Zip (Join-Path $d $cli) { param($z) Add-Entry $z 'readme.txt' 'built in C:\Agent\GIT\CharacterStudio' }; Write-Sums $d }
  'parent-directory entry' = 'unsafe entry path', { param($d) Edit-Zip (Join-Path $d $cli) { param($z) Add-Entry $z '../evil.txt' 'x' }; Write-Sums $d }
  'absolute entry' = 'unsafe entry path', { param($d) Edit-Zip (Join-Path $d $cli) { param($z) Add-Entry $z '/evil.txt' 'x' }; Write-Sums $d }
  'backslash entry' = 'unsafe entry path', { param($d) Edit-Zip (Join-Path $d $cli) { param($z) Add-Entry $z 'sub\evil.txt' 'x' }; Write-Sums $d }
  'assets of another version' = 'not 9.9.9', {
    param($d)
    foreach ($name in $app, $cli) { Rename-Item (Join-Path $d $name) ($name.Replace($Version, '9.9.9')) }
    Write-Sums $d
  }
}

$failures = 0
try {
  New-Item -ItemType Directory $work | Out-Null
  & $validator -Directory $Directory -Version $Version 6>$null | Out-Null
  Write-Host 'ok    valid assets accepted'
  $index = 0
  foreach ($case in $cases.Keys) {
    $copy = Join-Path $work ($index++)
    Copy-Item -LiteralPath $Directory -Destination $copy -Recurse
    $expected, $change = $cases[$case]
    & $change $copy
    $checkVersion = if ($case -eq 'assets of another version') { '9.9.9' } else { $Version }
    $message = $null
    try { & $validator -Directory $copy -Version $checkVersion 6>$null | Out-Null } catch { $message = $_.Exception.Message }
    if ($message -and $message.Contains($expected)) { Write-Host "ok    rejected: $case" }
    else { $failures++; Write-Host "FAIL  $case`: $(if ($message) { $message } else { 'accepted' })" }
    Remove-Item -LiteralPath $copy -Recurse -Force
  }
} finally {
  if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
if ($failures) { throw "$failures validator self-test case(s) failed." }
Write-Host "Validator self-test: 1 accepted, $($cases.Count) rejected as expected."
