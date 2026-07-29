<#
.SYNOPSIS
    このリポジトリ内の VSCode 拡張を、エディタの拡張ディレクトリへインストールする。

.DESCRIPTION
    VSCode は <拡張ディレクトリ>/<publisher>.<name>-<version> というフォルダ名しか認識しないため、
    package.json の値からフォルダ名を組み立てて配置する。
    同じ拡張の古いバージョンが残っていると VSCode がどちらを読むか不定になるので、事前に削除する。

.PARAMETER Name
    vscode-extensions/ 配下のフォルダ名。既定は claude-config-viewer。

.PARAMETER Editor
    配置先エディタ。vscode / cursor / windsurf。既定は vscode。

.PARAMETER Link
    コピーの代わりにシンボリックリンクを張る。リポジトリを編集すればそのまま反映される
    （開発者モードが有効か、管理者権限が必要）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1
    powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1 -Editor cursor -Link
#>
[CmdletBinding()]
param(
    [string]$Name = 'claude-config-viewer',
    [ValidateSet('vscode', 'cursor', 'windsurf')]
    [string]$Editor = 'vscode',
    [switch]$Link
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$source = Join-Path $repoRoot "vscode-extensions\$Name"
if (-not (Test-Path $source)) {
    throw "拡張が見つかりません: $source"
}

$manifestPath = Join-Path $source 'package.json'
# PowerShell 5.1 の Get-Content は ANSI 既定で日本語を壊すため UTF-8 で明示的に読む
$manifest = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$folderName = "$($manifest.publisher).$($manifest.name)-$($manifest.version)"

$extensionsRoot = switch ($Editor) {
    'vscode'   { Join-Path $env:USERPROFILE '.vscode\extensions' }
    'cursor'   { Join-Path $env:USERPROFILE '.cursor\extensions' }
    'windsurf' { Join-Path $env:USERPROFILE '.windsurf\extensions' }
}
if (-not (Test-Path $extensionsRoot)) {
    throw "$Editor の拡張ディレクトリが見つかりません: $extensionsRoot"
}

# 同一拡張の別バージョンが並存すると VSCode の読み込みが不定になる
$stale = Get-ChildItem $extensionsRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like "$($manifest.publisher).$($manifest.name)-*" }
foreach ($dir in $stale) {
    Write-Host "既存を削除: $($dir.Name)"
    Remove-Item $dir.FullName -Recurse -Force -Confirm:$false
}

$destination = Join-Path $extensionsRoot $folderName
if ($Link) {
    New-Item -ItemType SymbolicLink -Path $destination -Target $source | Out-Null
    Write-Host "リンクを作成: $destination -> $source"
} else {
    Copy-Item $source $destination -Recurse
    Write-Host "コピーしました: $destination"
}

Write-Host ''
Write-Host "VSCode で 'Developer: Reload Window' を実行すると有効になります。"
