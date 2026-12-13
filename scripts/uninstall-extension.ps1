<#
.SYNOPSIS
    シンボリックリンクまたは手作業のコピーで入れた拡張を、拡張ディレクトリから削除する。

.DESCRIPTION
    VSIX で入れた拡張は、AI Tools のツール管理ビューか VSCode の拡張ビューからアンインストールする。
    このスクリプトは -Link で入れた拡張や、publisher が local だった頃にコピーで入れた旧拡張の片付けに使う。

.PARAMETER Name
    vscode-extensions/ 配下のフォルダ名。既定は claude-config-viewer。

.PARAMETER Publisher
    削除する拡張の publisher。省略時は package.json の値。旧拡張を消すときは local を指定する。

.PARAMETER Editor
    削除するエディタ。vscode / cursor / windsurf。既定は vscode。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\uninstall-extension.ps1
    powershell -ExecutionPolicy Bypass -File scripts\uninstall-extension.ps1 -Publisher local
    powershell -ExecutionPolicy Bypass -File scripts\uninstall-extension.ps1 -Editor cursor
#>
[CmdletBinding()]
param(
    [string]$Name = 'claude-config-viewer',
    [string]$Publisher,
    [ValidateSet('vscode', 'cursor', 'windsurf')]
    [string]$Editor = 'vscode'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$manifestPath = Join-Path $repoRoot "vscode-extensions\$Name\package.json"
$manifest = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
if (-not $Publisher) { $Publisher = $manifest.publisher }

$extensionsRoot = switch ($Editor) {
    'vscode'   { Join-Path $env:USERPROFILE '.vscode\extensions' }
    'cursor'   { Join-Path $env:USERPROFILE '.cursor\extensions' }
    'windsurf' { Join-Path $env:USERPROFILE '.windsurf\extensions' }
}

$targets = Get-ChildItem $extensionsRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like "$Publisher.$($manifest.name)-*" }

if (-not $targets) {
    Write-Host "インストールされていません: $Publisher.$($manifest.name)"
    return
}

foreach ($dir in $targets) {
    Remove-Item $dir.FullName -Recurse -Force -Confirm:$false
    Write-Host "削除: $($dir.Name)"
}
Write-Host "エディタで 'Developer: Reload Window' を実行してください。"
