<#
.SYNOPSIS
    自作アナライザをテストしてから Release でビルドし、Unity パッケージ（unity-AITools/Analyzers）へ DLL をコピーする。
    .meta は既存のものを使う（RoslynAnalyzer ラベルとプラットフォーム設定を保つため、DLL だけを差し替える）。
.PARAMETER SkipTests
    テストを省く。
#>
[CmdletBinding()]
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'

$analyzersRoot = $PSScriptRoot
$project = Join-Path $analyzersRoot 'AIToolsAnalyzers\AIToolsAnalyzers.csproj'
$destination = Join-Path (Split-Path $analyzersRoot -Parent) 'unity-AITools\Analyzers\AIToolsAnalyzers.dll'

if (-not $SkipTests) {
    dotnet test (Join-Path $analyzersRoot 'AIToolsAnalyzers.sln') -nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw 'テストが失敗した' }
}

dotnet build $project -c Release -nologo -v:q
if ($LASTEXITCODE -ne 0) { throw 'ビルドが失敗した' }

Copy-Item (Join-Path $analyzersRoot 'AIToolsAnalyzers\bin\Release\netstandard2.0\AIToolsAnalyzers.dll') $destination -Force
Write-Host "copied: $destination"
