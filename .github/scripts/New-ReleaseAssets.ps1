#Requires -Version 7
<#
.SYNOPSIS
  Publishes CharacterStudio and the CharacterStudio CLI and writes the release assets.

.DESCRIPTION
  Used by ci.yml and release.yml, and locally to build the same assets. Writes into -Output (a new or empty folder):
    CharacterStudio-<Version>-win-x64.zip       the WPF application (self-contained win-x64)
    CharacterStudio.Cli-<Version>-win-x64.zip   the command-line tool (self-contained win-x64)
    SHA256SUMS.txt                              "<sha256>  <name>" lines with LF line ends (the sha256sum format)
  <Version> is the Version property of Directory.Build.props; -Version, when given, must equal it.

  Both applications are published in Release for win-x64, self-contained, without trimming, ReadyToRun or single-file, with
  ContinuousIntegrationBuild (no local paths in the binaries). Publishing adds THIRD-PARTY-NOTICES.txt and the .NET runtime pack
  licenses (Directory.Build.targets); symbols (.pdb) are not distributed. The archives list their entries in ordinal path order,
  with '/' separators and the timestamp of the source commit (or -SourceDate), so the same published files give the same archive.
  Run Test-ReleaseAssets.ps1 on the output afterwards.
#>
param(
  [Parameter(Mandatory)][string]$Output,
  [string]$Version,
  # Timestamp of every archive entry; default: the committer date of HEAD.
  [DateTimeOffset]$SourceDate
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression

$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$projects = [ordered]@{ 'CharacterStudio' = 'src/CharacterStudio.App/CharacterStudio.App.csproj'; 'CharacterStudio.Cli' = 'src/CharacterStudio.Cli/CharacterStudio.Cli.csproj' }

# The version of record: both projects must report the same Version, and a requested version must equal it.
$versions = foreach ($project in $projects.Values) { (dotnet msbuild (Join-Path $root $project) -getProperty:Version -p:Configuration=Release).Trim() }
if (@($versions | Sort-Object -Unique).Count -ne 1) { throw "The projects report different versions: $($versions -join ', ')" }
$projectVersion = $versions[0]
if ($Version -and $Version -cne $projectVersion) { throw "Requested version '$Version' differs from the project version '$projectVersion' (Directory.Build.props)." }
$Version = $projectVersion

if (-not $SourceDate) {
  $SourceDate = [DateTimeOffset]::Parse((git -C $root log -1 --format=%cI HEAD).Trim(), [Globalization.CultureInfo]::InvariantCulture)
}
# ZIP (DOS) timestamps have two-second resolution and no time zone: store the UTC clock time.
$entryTime = [DateTimeOffset]::new($SourceDate.UtcDateTime.AddTicks(-($SourceDate.UtcDateTime.Ticks % [TimeSpan]::TicksPerSecond)), [TimeSpan]::Zero)

New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
if (Get-ChildItem -LiteralPath $Output -Force) { throw "The output folder '$Output' is not empty." }
$work = Join-Path ([IO.Path]::GetTempPath()) "characterstudio-publish-$([Guid]::NewGuid().ToString('N'))"

function Write-Archive([string]$source, [string]$destination) {
  $files = Get-ChildItem -LiteralPath $source -Recurse -File | ForEach-Object {
    [pscustomobject]@{ Path = $_.FullName; Name = [IO.Path]::GetRelativePath($source, $_.FullName).Replace('\', '/') }
  }
  # Ordinal order (Sort-Object is culture-aware), so that the order never depends on the machine.
  $ordered = [Collections.Generic.List[object]]::new([object[]]@($files))
  $ordered.Sort([Comparison[object]] { param($a, $b) [string]::CompareOrdinal($a.Name, $b.Name) })
  $stream = [IO.File]::Create($destination)
  try {
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
      foreach ($file in $ordered) {
        $entry = $zip.CreateEntry($file.Name, [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = $entryTime
        $target = $entry.Open()
        try { $content = [IO.File]::OpenRead($file.Path); try { $content.CopyTo($target) } finally { $content.Dispose() } } finally { $target.Dispose() }
      }
    } finally { $zip.Dispose() }
  } finally { $stream.Dispose() }
  $ordered.Count
}

try {
  foreach ($name in $projects.Keys) {
    $publish = Join-Path $work $name
    dotnet publish (Join-Path $root $projects[$name]) -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false `
      -p:PublishSingleFile=false -p:PublishReadyToRun=false -p:ContinuousIntegrationBuild=true -o $publish
    Get-ChildItem -LiteralPath $publish -Recurse -Filter *.pdb | Remove-Item
    $archive = Join-Path $Output "$name-$Version-win-x64.zip"
    $count = Write-Archive $publish $archive
    Write-Host "$([IO.Path]::GetFileName($archive)): $count files, $((Get-Item $archive).Length) bytes"
  }
  $sums = Get-ChildItem -LiteralPath $Output -File | Sort-Object Name | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n"
  }
  [IO.File]::WriteAllText((Join-Path $Output 'SHA256SUMS.txt'), -join $sums, [Text.UTF8Encoding]::new($false))
  Get-Content -LiteralPath (Join-Path $Output 'SHA256SUMS.txt')
} finally {
  if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
