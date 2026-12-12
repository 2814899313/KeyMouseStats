<#
.SYNOPSIS
Validate V3 release metadata and compose the GitHub release body from CHANGELOG.md.
.DESCRIPTION
Preview accepts the Unreleased section. A real release requires a dated version
section, matching Version.cs constants, and docs/releases/<tag>.md.
This script writes one Markdown file and never contacts GitHub or builds binaries.
#>
[CmdletBinding()]
param(
    [string]$Tag,
    [string]$OutputPath = 'artifacts/release/release-body.md',
    [ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')]
    [string]$Repository = '2814899313/KeyMouseStats',
    [switch]$Preview
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$versionSource = Get-Content -LiteralPath (Join-Path $root 'Version.cs') -Raw -Encoding UTF8

function Read-VersionConstant([string]$Name) {
    $found = [regex]::Matches($versionSource, 'public\s+const\s+string\s+' + $Name + '\s*=\s*"([^"]+)"\s*;')
    if ($found.Count -ne 1) { throw "Version.cs must define exactly one $Name constant." }
    return $found[0].Groups[1].Value
}

$version = Read-VersionConstant 'Version'
$fileVersion = Read-VersionConstant 'FileVersion'
if ($version -notmatch '^3\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
    throw "Only stable V3 versions are supported; Version.cs declares $version."
}
if ($fileVersion -ne "$version.0") {
    throw "FileVersion $fileVersion must equal $version.0."
}
if (-not $Tag) { $Tag = "v$version" }
if ($Tag -cne "v$version") { throw "Tag $Tag does not match Version.cs ($version)." }

$notePath = Join-Path $root "docs/releases/$Tag.md"
if (-not (Test-Path -LiteralPath $notePath -PathType Leaf)) {
    throw "Missing technical release notes: docs/releases/$Tag.md."
}
$note = Get-Content -LiteralPath $notePath -Raw -Encoding UTF8
if (-not [regex]::IsMatch($note, '(?m)^#\s+[^\r\n]*\b' + [regex]::Escape($version) + '(?:\s|$)')) {
    throw "The title in docs/releases/$Tag.md must contain version $version."
}

$changelog = Get-Content -LiteralPath (Join-Path $root 'CHANGELOG.md') -Raw -Encoding UTF8
$headings = [regex]::Matches($changelog, '(?m)^##\s+(?<title>[^\r\n]+)\r?$')
$versionPattern = '^(?:\[' + [regex]::Escape($version) + '\]\([^)]+\)|' + [regex]::Escape($version) + ')(?=\s|$)'
$versionIndex = -1
$unreleasedIndex = -1
for ($index = 0; $index -lt $headings.Count; $index++) {
    $headingTitle = $headings[$index].Groups['title'].Value.Trim()
    if ($headingTitle -match $versionPattern) {
        if ($versionIndex -ne -1) { throw "Duplicate Changelog section for $version." }
        $versionIndex = $index
    }
    if ($headingTitle -eq '未发布' -or $headingTitle -eq 'Unreleased') {
        if ($unreleasedIndex -ne -1) { throw 'Duplicate Unreleased section.' }
        $unreleasedIndex = $index
    }
}

function Read-Section([int]$Index) {
    $start = $headings[$Index].Index + $headings[$Index].Length
    $end = $changelog.Length
    if ($Index + 1 -lt $headings.Count) { $end = $headings[$Index + 1].Index }
    return $changelog.Substring($start, $end - $start).Trim()
}

$usingUnreleased = $false
if ($versionIndex -ge 0) {
    $dateMatch = [regex]::Match($headings[$versionIndex].Value, '\b\d{4}-\d{2}-\d{2}\b')
    if (-not $dateMatch.Success) { throw "Changelog $version needs a YYYY-MM-DD release date." }
    $releaseDate = [DateTime]::MinValue
    if (-not [DateTime]::TryParseExact($dateMatch.Value, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::None, [ref]$releaseDate)) {
        throw "Invalid Changelog release date: $($dateMatch.Value)."
    }
    $summary = Read-Section $versionIndex
} elseif ($Preview -and $unreleasedIndex -ge 0) {
    $summary = Read-Section $unreleasedIndex
    $usingUnreleased = $true
} else {
    throw "No dated Changelog section for $version. Move the release summary out of Unreleased before tagging; use -Preview for a local draft."
}
if ([string]::IsNullOrWhiteSpace($summary)) { throw "The Changelog summary for $version is empty." }
if (-not $Preview -and $note -match '(?m)^(?:源码阶段记录，|尚未正式发布。|开发草稿，)') {
    throw "docs/releases/$Tag.md still says it is unreleased. Update its status before tagging."
}

# Changelog links are relative to the repository root. Release bodies need
# absolute links pinned to the tag, otherwise docs links resolve under /releases/.
$summary = [regex]::Replace($summary, '(?<prefix>!?\[[^\]\r\n]*\]\()(?<target>[^)\s]+)(?<suffix>\))', {
    param($match)
    $target = $match.Groups['target'].Value
    if ($target -match '^(?:[A-Za-z][A-Za-z0-9+.-]*:|//|#)') { return $match.Value }
    $parts = [regex]::Match($target, '^(?<path>[^?#]*)(?<tail>[?#].*)?$')
    $destination = [IO.Path]::GetFullPath((Join-Path $root $parts.Groups['path'].Value))
    if (-not $destination.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Changelog link escapes the repository: $target."
    }
    if (-not (Test-Path -LiteralPath $destination)) { throw "Changelog link does not exist: $target." }
    $relative = $destination.Substring($root.Length + 1).Replace('\', '/')
    $encoded = ($relative.Split('/') | ForEach-Object { [Uri]::EscapeDataString($_) }) -join '/'
    $absolute = "https://github.com/$Repository/blob/$Tag/$encoded" + $parts.Groups['tail'].Value
    return $match.Groups['prefix'].Value + $absolute + $match.Groups['suffix'].Value
})

$title = "KeyMouseStats $Tag"
$previewNotice = ''
if ($Preview) {
    $previewNotice = "> 本地发布预览，尚未上传。下载链接将在正式发布后生效。`n`n"
}
$download = "https://github.com/$Repository/releases/download/$Tag"
$body = @"
# $title

${previewNotice}适用于 Windows 10 / 11。选择一个 EXE 下载，双击运行，无需安装。

| 版本 | 下载 | 说明 |
|---|---|---|
| 完整版（推荐） | [KeyMouseStats.exe]($download/KeyMouseStats.exe) | 包含主题资源与 SQLite 事件分析 |
| 清爽版 | [KeyMouseStats.Clean.exe]($download/KeyMouseStats.Clean.exe) | 基础键鼠统计，不内嵌美术资源与 SQLite 事件库 |
| 文件校验 | [SHA256SUMS.txt]($download/SHA256SUMS.txt) | 两个 EXE 的 SHA-256 |

GitHub 下方的 Source code 是源码归档，用于开发，不能直接运行。

## 本次更新

$summary

## 升级

先退出旧程序，再替换所用版本的 EXE。用户数据独立保存；重要历史建议先在数据管理中备份。

[技术说明与限制](https://github.com/$Repository/blob/$Tag/docs/releases/$Tag.md) · [版本索引](https://github.com/$Repository/blob/$Tag/docs/releases/README.md)
"@

if (-not [IO.Path]::IsPathRooted($OutputPath)) { $OutputPath = Join-Path $root $OutputPath }
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
foreach ($sourcePath in @((Join-Path $root 'Version.cs'), (Join-Path $root 'CHANGELOG.md'), $notePath)) {
    if ($OutputPath.Equals($sourcePath, [StringComparison]::OrdinalIgnoreCase)) { throw 'OutputPath cannot overwrite release metadata.' }
}
[IO.Directory]::CreateDirectory((Split-Path -Parent $OutputPath)) | Out-Null
[IO.File]::WriteAllText($OutputPath, $body.TrimEnd() + "`n", (New-Object Text.UTF8Encoding($false)))
Write-Host "Release metadata verified: $Tag"
if ($usingUnreleased) { Write-Host 'Preview includes the complete Unreleased section.' }
Write-Host "Release body: $OutputPath"
