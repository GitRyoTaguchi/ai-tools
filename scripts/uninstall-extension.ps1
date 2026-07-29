<#
.SYNOPSIS
    インストール済みの拡張を拡張ディレクトリから削除する。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\uninstall-extension.ps1
    powershell -ExecutionPolicy Bypass -File scripts\uninstall-extension.ps1 -Editor cursor
#>
[CmdletBinding()]
param(
    [string]$Name = 'claude-config-viewer',
    [ValidateSet('vscode', 'cursor', 'windsurf')]
    [string]$Editor = 'vscode'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$manifestPath = Join-Path $repoRoot "vscode-extensions\$Name\package.json"
$manifest = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json

$extensionsRoot = switch ($Editor) {
    'vscode'   { Join-Path $env:USERPROFILE '.vscode\extensions' }
    'cursor'   { Join-Path $env:USERPROFILE '.cursor\extensions' }
    'windsurf' { Join-Path $env:USERPROFILE '.windsurf\extensions' }
}

$targets = Get-ChildItem $extensionsRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like "$($manifest.publisher).$($manifest.name)-*" }

if (-not $targets) {
    Write-Host "インストールされていません。"
    return
}

foreach ($dir in $targets) {
    Remove-Item $dir.FullName -Recurse -Force -Confirm:$false
    Write-Host "削除: $($dir.Name)"
}
Write-Host "VSCode で 'Developer: Reload Window' を実行してください。"
