#Requires -Version 7
<#
.SYNOPSIS
  Validates a CharacterStudio release asset directory; any failure throws.

.DESCRIPTION
  Used by ci.yml and release.yml after New-ReleaseAssets.ps1, and locally. The directory must contain exactly:
    CharacterStudio-<Version>-win-x64.zip, CharacterStudio.Cli-<Version>-win-x64.zip and SHA256SUMS.txt.
  Checks: SHA256SUMS.txt lists both archives with their SHA-256 and nothing else; every archive entry is a safe relative path
  ('/' separators, no root, drive, '..' or duplicate) and reads back with a matching CRC-32 (PowerShell 7 verifies it); required
  executables, CharacterRuntime assemblies, notices and self-contained runtime files are present; executables are x64; the
  application, CLI and their main assemblies carry <Version> and the CharacterRuntime assemblies the version of Directory.Build.props;
  both archives redistribute the same .NET runtime; no symbols, sources, tests, characters, logs or local paths are included; and the
  extracted CLI reports <Version> with --version (Windows only).
#>
param(
  [Parameter(Mandatory)][string]$Directory,
  [Parameter(Mandatory)][string]$Version,
  # CharacterRuntime package version; default: CharacterRuntimeVersion of Directory.Build.props.
  [string]$RuntimeVersion
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression

function Fail([string]$message) { throw "Release asset validation failed: $message" }

if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') { Fail "'$Version' is not a release version." }
if (-not $RuntimeVersion) {
  [xml]$props = Get-Content -Raw (Join-Path $PSScriptRoot '../../Directory.Build.props')
  $RuntimeVersion = @($props.Project.PropertyGroup | ForEach-Object { $_['CharacterRuntimeVersion'] } | Where-Object { $_ })[0].InnerText
}
if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { Fail "directory '$Directory' does not exist." }
$Directory = (Resolve-Path -LiteralPath $Directory).Path
$fileVersion = ($Version -replace '-.*$') + '.0'

$runtimeModules = 'Acs', 'Core', 'Script', 'Pack', 'ScriptPack'
$selfContained = 'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll', 'clrjit.dll', 'System.Private.CoreLib.dll', 'System.Runtime.dll',
  'licenses/Microsoft.NETCore.App.Runtime.win-x64/LICENSE.TXT', 'licenses/Microsoft.NETCore.App.Runtime.win-x64/THIRD-PARTY-NOTICES.TXT'
$archives = [ordered]@{
  "CharacterStudio-$Version-win-x64.zip" = [pscustomobject]@{
    Exe = 'CharacterStudio.App.exe'; Main = 'CharacterStudio.App'; Frameworks = 'Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App'
    Required = @('CharacterStudio.App.dll', 'CharacterStudio.Core.dll', 'CharacterStudio.Imaging.dll', 'ICSharpCode.AvalonEdit.dll',
      'System.Speech.dll', 'CharacterRuntime.Wpf.dll', 'PresentationFramework.dll', 'wpfgfx_cor3.dll',
      'licenses/Microsoft.WindowsDesktop.App.Runtime.win-x64/LICENSE') + ($runtimeModules | ForEach-Object { "CharacterRuntime.$_.dll" })
    Runtime = @('Wpf') + $runtimeModules
  }
  "CharacterStudio.Cli-$Version-win-x64.zip" = [pscustomobject]@{
    Exe = 'characterstudio.exe'; Main = 'characterstudio'; Frameworks = @('Microsoft.NETCore.App')
    Required = @('characterstudio.dll', 'CharacterStudio.Core.dll', 'CharacterStudio.Imaging.dll') + ($runtimeModules | ForEach-Object { "CharacterRuntime.$_.dll" })
    Runtime = $runtimeModules
  }
}
# Never distributed: symbols, sources and projects, test and build artifacts, characters, packages, scripts, media, logs, settings.
$forbidden = '(?i)\.(pdb|cs|csproj|props|targets|slnx?|user|log|trx|nupkg|snupkg|acs|acf|acd|charpack|charscript|png|gif|jpe?g|bmp|wav|mp3|md|ps1|zip)$|' +
  '(?i)(^|/)(bin|obj|\.git|\.vs|TestResults|artifacts)/|(?i)(xunit|testhost|TestPlatform|\.Tests\.)|(?i)(^|/)(recent-documents|app-settings|protected-directories|script-workspace)\.json$'
# Developer paths that must not appear in any distributed file (ContinuousIntegrationBuild maps source paths to /_/).
$localPaths = 'C:\Agent', 'C:/Agent', '\GIT\CharacterStudio', '/GIT/CharacterStudio', '\Users\lubom', 'CharacterStudio\src\', 'CharacterStudio/src/'

# Exact asset inventory and checksums.
$expected = @($archives.Keys) + 'SHA256SUMS.txt'
$actual = @(Get-ChildItem -LiteralPath $Directory -Force | ForEach-Object Name)
$missing = @($expected | Where-Object { $_ -cnotin $actual }); if ($missing) { Fail "missing: $($missing -join ', ')" }
$extra = @($actual | Where-Object { $_ -cnotin $expected }); if ($extra) { Fail "unexpected: $($extra -join ', ')" }
Get-ChildItem -LiteralPath $Directory -Force | Where-Object { $_.PSIsContainer -or $_.Length -eq 0 } | ForEach-Object { Fail "$($_.Name) is a directory or empty." }
$listed = @{}
foreach ($line in [IO.File]::ReadAllText((Join-Path $Directory 'SHA256SUMS.txt')).Split("`n")) {
  if ($line -eq '') { continue }
  if ($line -cnotmatch '^([0-9a-f]{64})  (\S+)$') { Fail "malformed SHA256SUMS.txt line '$line'." }
  if ($listed.ContainsKey($Matches[2])) { Fail "SHA256SUMS.txt lists $($Matches[2]) twice." }
  $listed[$Matches[2]] = $Matches[1]
}
foreach ($name in $archives.Keys) {
  if (-not $listed.ContainsKey($name)) { Fail "SHA256SUMS.txt does not list $name." }
  if ((Get-FileHash -LiteralPath (Join-Path $Directory $name) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $listed[$name]) { Fail "checksum mismatch: $name." }
  $listed.Remove($name)
}
if ($listed.Count) { Fail "SHA256SUMS.txt lists unknown files: $($listed.Keys -join ', ')" }

function Get-Machine([string]$path) {
  $bytes = [IO.File]::ReadAllBytes($path)
  if ($bytes.Length -lt 64 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return $null }
  $pe = [BitConverter]::ToInt32($bytes, 0x3C)
  if ($pe -lt 0 -or $pe + 6 -gt $bytes.Length -or [BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550) { return $null }
  [BitConverter]::ToUInt16($bytes, $pe + 4)
}
function Get-ProductVersion([string]$path) { ([Diagnostics.FileVersionInfo]::GetVersionInfo($path).ProductVersion -split '\+')[0] }

$extractRoot = Join-Path ([IO.Path]::GetTempPath()) "characterstudio-validate-$([Guid]::NewGuid().ToString('N'))"
$runtimes = @{}
try {
  foreach ($name in $archives.Keys) {
    $spec = $archives[$name]
    $target = Join-Path $extractRoot ([IO.Path]::GetFileNameWithoutExtension($name))
    New-Item -ItemType Directory -Force $target | Out-Null
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $zip = $null
    try {
      try { $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $Directory $name)) } catch { Fail "$name is not a readable ZIP archive: $($_.Exception.Message)" }
      foreach ($entry in $zip.Entries) {
        $path = $entry.FullName
        $segments = $path.TrimEnd('/').Split('/')
        if ($path -eq '' -or $path.Contains('\') -or $path.StartsWith('/') -or $path.Contains(':') -or @($segments | Where-Object { $_ -in '', '.', '..' }).Count) {
          Fail "$name has an unsafe entry path '$path'."
        }
        if ($path.EndsWith('/')) { continue }
        if (-not $seen.Add($path)) { Fail "$name contains '$path' twice." }
        if ($path -match $forbidden) { Fail "$name contains an unintended file '$path'." }
        $file = Join-Path $target $path
        New-Item -ItemType Directory -Force ([IO.Path]::GetDirectoryName($file)) | Out-Null
        # Reading the whole entry verifies its CRC-32.
        try {
          $source = $entry.Open(); $out = [IO.File]::Create($file)
          try { $source.CopyTo($out) } finally { $out.Dispose(); $source.Dispose() }
        } catch { Fail "$name is damaged at '$path': $($_.Exception.InnerException ?? $_.Exception | ForEach-Object Message)" }
        if ((Get-Item -LiteralPath $file).Length -ne $entry.Length) { Fail "$name is damaged at '$path': the extracted length differs from the directory." }
      }
    } finally { if ($zip) { $zip.Dispose() } }

    $absent = @(@($spec.Exe, 'THIRD-PARTY-NOTICES.txt', "$($spec.Main).runtimeconfig.json", "$($spec.Main).deps.json") + $spec.Required + $selfContained |
      Where-Object { -not $seen.Contains($_) })
    if ($absent) { Fail "$name lacks $($absent -join ', ')" }

    # Self-contained: the runtime configuration names included frameworks (not frameworks to be installed), all of one version.
    $config = (Get-Content -Raw (Join-Path $target "$($spec.Main).runtimeconfig.json") | ConvertFrom-Json).runtimeOptions
    if ($config.PSObject.Properties['frameworks'] -or -not $config.PSObject.Properties['includedFrameworks']) { Fail "$name is not self-contained." }
    $included = @($config.includedFrameworks)
    if (Compare-Object ($spec.Frameworks | Sort-Object) (@($included.name) | Sort-Object)) { Fail "$name includes frameworks $(@($included.name) -join ', ')." }
    $runtimeVersions = @($included.version | Sort-Object -Unique)
    if ($runtimeVersions.Count -ne 1) { Fail "$name includes framework versions $($runtimeVersions -join ', ')." }
    $runtimes[$name] = $runtimeVersions[0]
    if ((Get-ProductVersion (Join-Path $target 'System.Runtime.dll')) -cne $runtimeVersions[0]) { Fail "$name System.Runtime.dll is not runtime $($runtimeVersions[0])." }

    # x64 native code: the executable (apphost) and the runtime host.
    foreach ($native in $spec.Exe, 'hostfxr.dll', 'coreclr.dll', 'clrjit.dll') {
      if ((Get-Machine (Join-Path $target $native)) -ne 0x8664) { Fail "$name $native is not an x64 image." }
    }

    # Versions: the executable and the main assembly carry the release version; the SDK assemblies the pinned CharacterRuntime version.
    foreach ($binary in $spec.Exe, "$($spec.Main).dll") {
      $info = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $target $binary))
      if ((Get-ProductVersion (Join-Path $target $binary)) -cne $Version -or $info.FileVersion -cne $fileVersion) {
        Fail "$name $binary has product version '$($info.ProductVersion)' and file version '$($info.FileVersion)', not $Version."
      }
    }
    if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $target "$($spec.Main).dll")).Version -ne [Version]$fileVersion) { Fail "$name $($spec.Main).dll has the wrong assembly version." }
    foreach ($module in $spec.Runtime) {
      $dll = Join-Path $target "CharacterRuntime.$module.dll"
      if ((Get-ProductVersion $dll) -cne $RuntimeVersion) { Fail "$name CharacterRuntime.$module.dll is version '$(Get-ProductVersion $dll)', not $RuntimeVersion." }
    }

    # No developer paths in any file (UTF-8/ANSI and UTF-16).
    foreach ($file in Get-ChildItem -LiteralPath $target -Recurse -File) {
      $bytes = [IO.File]::ReadAllBytes($file.FullName)
      $text = [Text.Encoding]::Latin1.GetString($bytes); $wide = [Text.Encoding]::Unicode.GetString($bytes)
      foreach ($local in $localPaths) {
        if ($text.Contains($local, [StringComparison]::OrdinalIgnoreCase) -or $wide.Contains($local, [StringComparison]::OrdinalIgnoreCase)) {
          Fail "$name $([IO.Path]::GetRelativePath($target, $file.FullName)) contains the local path '$local'."
        }
      }
    }

    # The extracted CLI runs on its own and reports the release version.
    if ($spec.Exe -eq 'characterstudio.exe' -and $IsWindows) {
      $reported = & (Join-Path $target $spec.Exe) --version
      if ($LASTEXITCODE -ne 0 -or "$reported".Trim() -cne $Version) { Fail "$name characterstudio --version printed '$reported' (exit $LASTEXITCODE)." }
    }
    Write-Host "ok  $name ($($seen.Count) files, .NET $($runtimes[$name]), CharacterRuntime $RuntimeVersion)"
  }
  if (@($runtimes.Values | Sort-Object -Unique).Count -ne 1) { Fail "the archives redistribute different .NET runtimes: $($runtimes.Values -join ', ')" }
  Write-Host "ok  SHA256SUMS.txt"
} finally {
  if (Test-Path $extractRoot) { Remove-Item -LiteralPath $extractRoot -Recurse -Force }
}
