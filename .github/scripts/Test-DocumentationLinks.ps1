#Requires -Version 7
<#
.SYNOPSIS
  Checks the relative links of README.md and doc/**/*.md: every linked file or folder exists, every #anchor names a heading of the
  linked Markdown file (GitHub heading slugs), and no document contains a developer path. Web links are not fetched. Throws on errors.
#>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$files = @(Get-Item (Join-Path $root 'README.md')) + @(Get-ChildItem (Join-Path $root 'doc') -Recurse -Filter *.md)

function Remove-Code([string]$text) { [regex]::Replace($text, '(?ms)^```.*?^```[^\n]*$', '') }
function Get-Slug([string]$heading) {
  $h = $heading.Trim().ToLowerInvariant() -replace '[`*_]', ''
  ($h -replace '[^\p{L}\p{N}\- ]', '').Replace(' ', '-')
}
$anchors = @{}
foreach ($file in $files) {
  $set = [Collections.Generic.HashSet[string]]::new(); $seen = @{}
  foreach ($line in (Remove-Code (Get-Content -Raw -LiteralPath $file.FullName)).Split("`n")) {
    if ($line -match '^#{1,6}\s+(.*?)\s*$') {
      $slug = Get-Slug $Matches[1]; $n = $seen[$slug] ?? 0; $seen[$slug] = $n + 1
      [void]$set.Add($(if ($n) { "$slug-$n" } else { $slug }))
    }
  }
  $anchors[$file.FullName] = $set
}

$errors = 0; $links = 0
foreach ($file in $files) {
  $text = Get-Content -Raw -LiteralPath $file.FullName
  $relative = [IO.Path]::GetRelativePath($root, $file.FullName)
  foreach ($m in [regex]::Matches((Remove-Code $text), '!?\[[^\]]*\]\(([^)\s]+)(?:\s+"[^"]*")?\)')) {
    $target = $m.Groups[1].Value
    if ($target -match '^(https?|mailto):') { continue }
    $links++
    $path, $fragment = $target.Split('#', 2)
    $full = if ($path) { [IO.Path]::GetFullPath((Join-Path $file.DirectoryName ([Uri]::UnescapeDataString($path)))) } else { $file.FullName }
    if (-not (Test-Path -LiteralPath $full)) { Write-Host "MISSING  $relative -> $target"; $errors++; continue }
    if ($fragment -and $full.EndsWith('.md')) {
      $anchor = [Uri]::UnescapeDataString($fragment).Normalize().ToLowerInvariant()
      if (-not $anchors.ContainsKey($full) -or -not $anchors[$full].Contains($anchor)) { Write-Host "ANCHOR   $relative -> $target"; $errors++ }
    }
  }
  foreach ($m in [regex]::Matches($text, '[A-Z]:\\(?:Agent|Users)\\[^\s`|)]*')) { Write-Host "ABSPATH  $relative`: $($m.Value)"; $errors++ }
}
Write-Host "$($files.Count) documents, $links relative links, $errors errors."
if ($errors) { throw "Documentation link check failed with $errors errors." }
