<#
.SYNOPSIS
    Validates the scripts of a CharacterPack source folder, builds the package and checks it with Deep validation.

.DESCRIPTION
    build-pack.ps1 drives the CharacterStudio command-line tool (characterstudio.exe):

      1. checks its own parameters, the source folder, the manifest and the output path,
      2. validates every script listed in characterpack.json (script-validate),
      3. builds the package (pack-create),
      4. validates the built package at the deep level (pack-validate --level deep),
      5. reports the package digest, the file size and the file SHA-256.

    It stops at the first failure. An existing package is never replaced unless -Overwrite is given, and even then
    pack-create replaces it only after a successful build. Relative paths are resolved against -WorkingDirectory
    (default: the current folder). The script runs in Windows PowerShell 5.1 and in PowerShell 7.

    Exit codes: 0 built and valid; 1 operational failure (the tool is missing, the output exists, a file cannot be read
    or written); 2 a script or the package is invalid; 64 wrong parameters; 130 cancelled (Ctrl+C).

.PARAMETER Source
    The package source: a folder that contains characterpack.json, or the manifest file itself.

.PARAMETER Output
    The .charpack file to write. Default: dist\<name>-<version>.charpack in the working directory, where <name> is the last
    segment of the package id (the file name the Package Editor suggests for Build).

.PARAMETER WorkingDirectory
    The folder that relative paths are resolved against. Default: the current folder.

.PARAMETER CharacterStudio
    Path to characterstudio.exe. Default: the CHARACTERSTUDIO_CLI environment variable, else characterstudio.exe on PATH.

.PARAMETER Overwrite
    Replace an existing output file (only after the new package has been built and validated).

.EXAMPLE
    .\build-pack.ps1 -Source hello-pack -WorkingDirectory D:\Tutorial

.EXAMPLE
    .\build-pack.ps1 -Source hello-pack -Output dist\hello.charpack -Overwrite
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $Source,
    [string] $Output,
    [string] $WorkingDirectory = (Get-Location -PSProvider FileSystem).ProviderPath,
    [string] $CharacterStudio,
    [switch] $Overwrite
)

$ErrorActionPreference = 'Stop'
$Utf8 = New-Object System.Text.UTF8Encoding($false)

function Stop-Build([int] $Code, [string] $Message) {
    [Console]::Error.WriteLine("build-pack: $Message")
    exit $Code
}

function Resolve-UserPath([string] $Path) {
    # Relative paths are resolved against the working directory, never against the script's own folder.
    if ([IO.Path]::IsPathRooted($Path)) { return [IO.Path]::GetFullPath($Path) }
    return [IO.Path]::GetFullPath([IO.Path]::Combine($WorkingDirectory, $Path))
}

function ConvertTo-ArgumentLine([string[]] $Arguments) {
    # Windows command-line quoting (ProcessStartInfo.ArgumentList does not exist in Windows PowerShell 5.1).
    $parts = foreach ($a in $Arguments) {
        if ($a.Length -gt 0 -and $a -notmatch '[\s"]') { $a; continue }
        $text = '"'; $slashes = 0
        foreach ($ch in $a.ToCharArray()) {
            if ($ch -eq '\') { $slashes++; continue }
            if ($ch -eq '"') { $text += ('\' * (2 * $slashes + 1)) + '"' }
            else { $text += ('\' * $slashes) + $ch }
            $slashes = 0
        }
        $text + ('\' * (2 * $slashes)) + '"'
    }
    return ($parts -join ' ')
}

function Invoke-CharacterStudio([string[]] $Arguments) {
    # Runs the tool and returns its exit code, stdout and stderr. The script and package commands write UTF-8.
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $Cli
    $info.Arguments = ConvertTo-ArgumentLine $Arguments
    $info.WorkingDirectory = $WorkingDirectory
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $Utf8
    $info.StandardErrorEncoding = $Utf8
    $process = [System.Diagnostics.Process]::Start($info)
    $stderr = $process.StandardError.ReadToEndAsync()
    $stdout = $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    return [pscustomobject]@{ ExitCode = $process.ExitCode; StdOut = $stdout; StdErr = $stderr.Result }
}

function Get-ErrorText($Result) {
    # Errors are one JSON object on stderr: {"error": <code>, "message": <text>}.
    try { $e = $Result.StdErr | ConvertFrom-Json; return "$($e.error): $($e.message)" }
    catch { return $Result.StdErr.Trim() }
}

function Write-Diagnostics($Rows, [string] $File) {
    # script-validate rows have no path (the file is given); package rows name the entry path or manifest pointer.
    foreach ($d in $Rows) {
        $where = $File
        if ($d.PSObject.Properties['path'] -and $d.path) { $where = $d.path }
        if ($d.line -gt 0) { $where = "${where}:$($d.line):$($d.column)" }
        $code = $d.code
        if ($d.PSObject.Properties['detail'] -and $d.detail) { $code = "$code ($($d.detail))" }
        [Console]::Error.WriteLine("  $where $($d.severity) ${code}: $($d.message)")
    }
}

# ---------------------------------------------------------------- 1. parameters and inputs

if (-not [IO.Directory]::Exists($WorkingDirectory)) { Stop-Build 64 "The working directory does not exist: $WorkingDirectory" }
$WorkingDirectory = [IO.Path]::GetFullPath($WorkingDirectory)

if (-not $CharacterStudio) { $CharacterStudio = $env:CHARACTERSTUDIO_CLI }
if ($CharacterStudio) {
    $Cli = Resolve-UserPath $CharacterStudio
    if (-not [IO.File]::Exists($Cli)) { Stop-Build 1 "characterstudio.exe not found: $Cli" }
} else {
    $command = Get-Command characterstudio.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $command) { Stop-Build 1 'characterstudio.exe is not on PATH; use -CharacterStudio <path> or set CHARACTERSTUDIO_CLI.' }
    $Cli = $command.Source
    if (-not $Cli) { $Cli = $command.Definition }
}

$sourcePath = Resolve-UserPath $Source
if ([IO.Directory]::Exists($sourcePath)) { $manifestPath = [IO.Path]::Combine($sourcePath, 'characterpack.json') }
else { $manifestPath = $sourcePath }
if (-not [IO.File]::Exists($manifestPath)) { Stop-Build 1 "No characterpack.json manifest: $manifestPath" }
$sourceFolder = [IO.Path]::GetDirectoryName($manifestPath)

try { $manifest = [IO.File]::ReadAllText($manifestPath, $Utf8) | ConvertFrom-Json }
catch { Stop-Build 2 "The manifest is not valid JSON: $manifestPath ($($_.Exception.Message))" }
if (-not $manifest.id -or -not $manifest.version) { Stop-Build 2 "The manifest has no id or version: $manifestPath" }

if ($Output) { $outputPath = Resolve-UserPath $Output }
else {
    $name = ([string]$manifest.id).Split('.')[-1]
    $outputPath = Resolve-UserPath ([IO.Path]::Combine('dist', "$name-$($manifest.version).charpack"))
}
if ([IO.Path]::GetExtension($outputPath) -ne '.charpack') { Stop-Build 64 "The output must be a .charpack file: $outputPath" }
if ($outputPath.StartsWith($sourceFolder.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
    Stop-Build 64 "The output must not be inside the source folder: $outputPath"
}
if ([IO.Directory]::Exists($outputPath)) { Stop-Build 1 "A folder has the output's name: $outputPath" }
if ([IO.File]::Exists($outputPath) -and -not $Overwrite) {
    Stop-Build 1 "The output exists: $outputPath. Use -Overwrite to replace it, or choose another -Output."
}

$version = Invoke-CharacterStudio @('--version')
if ($version.ExitCode -ne 0) { Stop-Build 1 "characterstudio --version failed (exit code $($version.ExitCode)): $Cli" }
Write-Host "CharacterStudio CLI $($version.StdOut.Trim()): $Cli"
Write-Host "Package $($manifest.id) $($manifest.version) from $manifestPath"

# ---------------------------------------------------------------- 2. scripts

$scripts = @($manifest.scripts | Where-Object { $_ })
$invalidScripts = 0
foreach ($script in $scripts) {
    $file = [IO.Path]::Combine($sourceFolder, ([string]$script.path).Replace('/', '\'))
    if (-not [IO.File]::Exists($file)) { Stop-Build 1 "The script $($script.id) does not exist: $file" }
    # "--" ends the options, so a file name that starts with "-" is still the input.
    $run = Invoke-CharacterStudio @('script-validate', '--json', '--', $file)
    if ($run.ExitCode -ne 0 -and $run.ExitCode -ne 2) { Stop-Build $run.ExitCode "script-validate failed for ${file}: $(Get-ErrorText $run)" }
    $report = $run.StdOut | ConvertFrom-Json
    $label = $script.id
    if ($script.language) { $label = "$label [$($script.language)]" }
    Write-Host ("  script {0,-16} {1} ({2} error(s), {3} warning(s))" -f $label, $(if ($report.valid) { 'valid' } else { 'INVALID' }), $report.errors, $report.warnings)
    if (-not $report.valid) {
        $invalidScripts++
        Write-Diagnostics $report.diagnostics $script.path
    }
}
if ($invalidScripts -gt 0) { Stop-Build 2 "$invalidScripts script(s) are invalid; nothing was built." }

# ---------------------------------------------------------------- 3. build

$arguments = @('pack-create', '--out', $outputPath, '--json')
if ($Overwrite) { $arguments += '--overwrite' }
$build = Invoke-CharacterStudio ($arguments + @('--', $manifestPath))
if ($build.ExitCode -eq 2) {
    $report = $build.StdOut | ConvertFrom-Json
    Write-Diagnostics $report.diagnostics 'characterpack.json'
    Stop-Build 2 "pack-create refused the package: $($report.failure)"
}
if ($build.ExitCode -ne 0) { Stop-Build $build.ExitCode "pack-create failed: $(Get-ErrorText $build)" }
$built = $build.StdOut | ConvertFrom-Json
Write-Host "  built   $outputPath ($($built.characters) character(s), $($built.scripts) script(s), $($built.resources) resource(s))"

# ---------------------------------------------------------------- 4. deep validation of the built file

$check = Invoke-CharacterStudio @('pack-validate', '--level', 'deep', '--json', '--', $outputPath)
if ($check.ExitCode -ne 0 -and $check.ExitCode -ne 2) { Stop-Build $check.ExitCode "pack-validate failed: $(Get-ErrorText $check)" }
$validation = $check.StdOut | ConvertFrom-Json
Write-Host "  deep    $($validation.result) ($($validation.errors) error(s), $($validation.warnings) warning(s))"
if ($check.ExitCode -eq 2) {
    Write-Diagnostics $validation.diagnostics $outputPath
    Stop-Build 2 'Deep validation of the built package failed.'
}
if ($validation.digest -ne $built.digest) { Stop-Build 1 "The digest changed between pack-create ($($built.digest)) and pack-validate ($($validation.digest))." }

# ---------------------------------------------------------------- 5. result

Write-Host "  digest  $($validation.digest)"
[pscustomobject]@{
    Package = $outputPath
    Id      = $manifest.id
    Version = $manifest.version
    Result  = $validation.result
    Digest  = $validation.digest
    Size    = $built.size
    Sha256  = $built.sha256
}
exit 0
