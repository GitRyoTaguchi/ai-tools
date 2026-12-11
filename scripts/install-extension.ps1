<#
.SYNOPSIS
    このリポジトリの VSCode 拡張（既定は AI Tools マネージャー）をエディタへインストールする。

.DESCRIPTION
    最初にマネージャーを入れるためのスクリプト。以降の拡張の追加・更新はマネージャーのサイドバーから行う。

    既定では `npx @vscode/vsce package` で VSIX を作り、エディタの CLI（code / cursor / windsurf）の
    --install-extension で入れる。VSCode の正規の手順なので、拡張一覧や依存関係の管理は VSCode に任せられる。

    -Link を付けると、VSIX を作らずに拡張ディレクトリへシンボリックリンクを張る（開発用）。
    VSCode は <拡張ディレクトリ>/<publisher>.<name>-<version> というフォルダ名しか認識しないため、
    package.json の値からフォルダ名を組み立てる。同じ拡張の古いバージョンは先に削除する。

.PARAMETER Name
    vscode-extensions/ 配下のフォルダ名。既定は ai-tools-manager。

.PARAMETER Editor
    インストール先のエディタ。vscode / cursor / windsurf。既定は vscode。

.PARAMETER Link
    VSIX の代わりにシンボリックリンクを張る。リポジトリを編集すればそのまま反映される
    （開発者モードが有効か、管理者権限が必要）。Node.js は不要。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1
    powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1 -Editor cursor
    powershell -ExecutionPolicy Bypass -File scripts\install-extension.ps1 -Name claude-config-viewer -Link
#>
[CmdletBinding()]
param(
    [string]$Name = 'ai-tools-manager',
    [ValidateSet('vscode', 'cursor', 'windsurf')]
    [string]$Editor = 'vscode',
    [switch]$Link
)

$ErrorActionPreference = 'Stop'

# マネージャー（lib/installer.js）と同じ引数。LICENSE と repository が無くても対話プロンプトで止まらないようにする
$vscePackageArgs = @('--yes', '@vscode/vsce', 'package', '--skip-license', '--allow-missing-repository', '--no-rewrite-relative-links')

<#
.SYNOPSIS
    エディタの CLI のパスを返す。見つからなければ例外を投げる。
.DESCRIPTION
    PATH の code が Cursor など別のエディタを指していることがあるため、VSCode は既定のインストール先を優先する。
#>
function Get-EditorCli([string]$editor) {
    $candidates = switch ($editor) {
        'vscode' {
            @(
                (Join-Path $env:LOCALAPPDATA 'Programs\Microsoft VS Code\bin\code.cmd'),
                (Join-Path $env:ProgramFiles 'Microsoft VS Code\bin\code.cmd'),
                'code'
            )
        }
        'cursor'   { @('cursor') }
        'windsurf' { @('windsurf') }
    }
    foreach ($candidate in $candidates) {
        $command = Get-Command $candidate -ErrorAction SilentlyContinue
        if ($command) { return $command.Source }
    }
    throw "$editor の CLI が見つかりません。エディタのコマンドパレットで 'Shell Command: Install ... command in PATH' を実行してください。"
}

<#
.SYNOPSIS
    拡張ディレクトリへシンボリックリンクを張る。同じ拡張の別バージョンのフォルダは先に削除する。
#>
function Install-ByLink($source, $manifest, [string]$editor) {
    $extensionsRoot = switch ($editor) {
        'vscode'   { Join-Path $env:USERPROFILE '.vscode\extensions' }
        'cursor'   { Join-Path $env:USERPROFILE '.cursor\extensions' }
        'windsurf' { Join-Path $env:USERPROFILE '.windsurf\extensions' }
    }
    if (-not (Test-Path $extensionsRoot)) {
        throw "$editor の拡張ディレクトリが見つかりません: $extensionsRoot"
    }

    # 同一拡張の別バージョンが並存すると VSCode の読み込みが不定になる
    $stale = Get-ChildItem $extensionsRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "$($manifest.publisher).$($manifest.name)-*" }
    foreach ($dir in $stale) {
        Write-Host "既存を削除: $($dir.Name)"
        Remove-Item $dir.FullName -Recurse -Force -Confirm:$false
    }

    $destination = Join-Path $extensionsRoot "$($manifest.publisher).$($manifest.name)-$($manifest.version)"
    New-Item -ItemType SymbolicLink -Path $destination -Target $source | Out-Null
    Write-Host "リンクを作成: $destination -> $source"
}

<#
.SYNOPSIS
    VSIX を作り、エディタの CLI でインストールする。Node.js が無い・vsce が失敗した場合は例外を投げる。
#>
function Install-ByVsix($source, $manifest, [string]$editor) {
    # npx.ps1 は実行ポリシーで止まることがあるため、npx.cmd を直接呼ぶ
    $npx = Get-Command npx.cmd -ErrorAction SilentlyContinue
    if (-not $npx) {
        throw 'npx が見つかりません。Node.js をインストールするか、-Link を付けて実行してください。'
    }
    $cli = Get-EditorCli $editor

    $workFolder = Join-Path ([System.IO.Path]::GetTempPath()) "ai-tools-manager-$([guid]::NewGuid())"
    New-Item -ItemType Directory -Path $workFolder | Out-Null
    try {
        $vsixPath = Join-Path $workFolder "$($manifest.name)-$($manifest.version).vsix"
        Push-Location $source
        try {
            & $npx.Source @vscePackageArgs --out $vsixPath
            if ($LASTEXITCODE -ne 0) { throw "VSIX の作成に失敗しました（終了コード $LASTEXITCODE）" }
        } finally {
            Pop-Location
        }

        # 同じバージョンでも中身を入れ直せるように --force を付ける
        & $cli --install-extension $vsixPath --force
        if ($LASTEXITCODE -ne 0) { throw "インストールに失敗しました（終了コード $LASTEXITCODE）" }
    } finally {
        Remove-Item $workFolder -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$repoRoot = Split-Path $PSScriptRoot -Parent
$source = Join-Path $repoRoot "vscode-extensions\$Name"
if (-not (Test-Path $source)) {
    throw "拡張が見つかりません: $source"
}

# PowerShell 5.1 の Get-Content は ANSI 既定で日本語を壊すため UTF-8 で明示的に読む
$manifest = [System.IO.File]::ReadAllText((Join-Path $source 'package.json'), [System.Text.Encoding]::UTF8) | ConvertFrom-Json

if ($Link) {
    Install-ByLink $source $manifest $Editor
} else {
    Install-ByVsix $source $manifest $Editor
}

Write-Host ''
Write-Host "インストールしました: $($manifest.publisher).$($manifest.name) v$($manifest.version)"
Write-Host "エディタで 'Developer: Reload Window' を実行すると有効になります。"
