<#
.SYNOPSIS
    claude/ 配下のスキル・エージェント・ルール・スクリプトを ~/.claude へコピーする。
    内容が異なる既存ファイルは ~/.claude/backups/ai-tools-<日時>/ へ退避してから上書きする。
.PARAMETER OverwriteSettings
    既存の settings.json もテンプレートで置き換える。指定しなければ、無い場合だけ作成する。
#>
[CmdletBinding()]
param([switch]$OverwriteSettings)

$ErrorActionPreference = 'Stop'

$source = Join-Path (Split-Path $PSScriptRoot -Parent) 'claude'
$target = Join-Path $env:USERPROFILE '.claude'
$backup = Join-Path $target ("backups\ai-tools-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))

# 内容が同じなら何もせず、違う場合は退避してから上書きする
function Install-File([string]$From, [string]$Relative) {
    $to = Join-Path $target $Relative
    if (Test-Path $to) {
        if ((Get-FileHash $From).Hash -eq (Get-FileHash $to).Hash) { return }
        $saved = Join-Path $backup $Relative
        New-Item -ItemType Directory -Force -Path (Split-Path $saved -Parent) | Out-Null
        Copy-Item $to $saved
    }
    New-Item -ItemType Directory -Force -Path (Split-Path $to -Parent) | Out-Null
    Copy-Item $From $to -Force
    Write-Host "installed: $Relative"
}

Get-ChildItem $source -Recurse -File | Where-Object Name -notin 'settings.template.json', 'README.md' | ForEach-Object {
    Install-File $_.FullName $_.FullName.Substring($source.Length + 1)
}

$settings = Join-Path $target 'settings.json'
if ($OverwriteSettings -or -not (Test-Path $settings)) {
    $homePath = $env:USERPROFILE.Replace('\', '/')
    $content = (Get-Content (Join-Path $source 'settings.template.json') -Raw -Encoding UTF8).Replace('{{HOME}}', $homePath)
    $generated = Join-Path $env:TEMP 'ai-tools-settings.json'
    [System.IO.File]::WriteAllText($generated, $content)
    Install-File $generated 'settings.json'
    Remove-Item $generated
}

if (Test-Path $backup) { Write-Host "backup: $backup" }
