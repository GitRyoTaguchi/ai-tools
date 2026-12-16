<#
.SYNOPSIS
    Unity が生成した csproj を dotnet build し、SARIF から対象ファイルの診断だけを取り出して、規約のルール ID ごとにまとめる。
.PARAMETER ProjectRoot
    Unity プロジェクトの直下。省略時はカレントフォルダ。
.PARAMETER Files
    対象の .cs（プロジェクト直下からの相対パスか絶対パス）。省略時は git の差分（-Base があればそこから、無ければ HEAD から）と未追跡の .cs。
.PARAMETER Base
    差分の基点（ブランチ名・コミット）。Files を省略したときだけ使う。
.PARAMETER OutDir
    結果（static-analysis.json / static-analysis.md）の出力先。resolve-code-rules.ps1 の rule-map.json もここから読む。
.OUTPUTS
    終了コード 0: 解析できた（指摘の有無は問わない） / 4: dotnet build で解析できない（uloop compile と get-logs に切り替える）
#>
[CmdletBinding()]
param(
    [string]$ProjectRoot = (Get-Location).Path,
    [string[]]$Files,
    [string]$Base,
    [string]$OutDir = (Join-Path $env:TEMP 'ai-tools-review')
)

$ErrorActionPreference = 'Stop'
# Git Bash などから呼ばれたときに日本語が化けないようにする
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$AnalyzerFileName = 'AIToolsAnalyzers.dll'
$CannotRunExitCode = 4

trap {
    Write-Host "静的解析に失敗した: $($_.Exception.Message)"
    Write-Host 'uloop compile と uloop get-logs に切り替える'
    exit $CannotRunExitCode
}

function Get-RelativePath([string]$Root, [string]$Path) {
    $full = [System.IO.Path]::GetFullPath($(if ([System.IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $Root $Path }))
    $prefix = $Root.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if ($full.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        $full = $full.Substring($prefix.Length)
    }
    return $full.Replace('\', '/')
}

function Get-ChangedFiles([string]$Root, [string]$BaseRef) {
    $changed = if ($BaseRef) { git -C $Root diff --name-only $BaseRef } else { git -C $Root diff --name-only HEAD }
    $untracked = git -C $Root ls-files --others --exclude-standard
    return @($changed) + @($untracked) | Where-Object { $_ }
}

# csproj の Compile 要素から、どの csproj がどのファイルをコンパイルするかを引く表を作る
function Get-CompileMap([string]$Root) {
    $map = @{}
    foreach ($project in Get-ChildItem -LiteralPath $Root -Filter '*.csproj' -File) {
        [xml]$xml = Get-Content -LiteralPath $project.FullName -Raw -Encoding UTF8
        foreach ($compile in $xml.GetElementsByTagName('Compile')) {
            $include = $compile.GetAttribute('Include')
            if ($include) { $map[(Get-RelativePath $Root $include).ToLowerInvariant()] = $project.FullName }
        }
    }
    return $map
}

function Invoke-DotnetBuild([string[]]$Arguments, [string]$LogPath) {
    # PowerShell 5.1 は native コマンドの標準エラー出力をエラー扱いにするので、この関数の中だけ止めない
    $ErrorActionPreference = 'Continue'
    & dotnet build @Arguments *>> $LogPath
    return $LASTEXITCODE
}

function Read-SarifResults([string]$SarifPath, [string]$Root) {
    $sarif = Get-Content -LiteralPath $SarifPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($run in @($sarif.runs)) {
        foreach ($result in @($run.results)) {
            # #pragma や SuppressMessage で抑制したものは違反として扱わない
            if ($result.suppressions) { continue }
            $location = @($result.locations)[0].physicalLocation
            if (-not $location) { continue }
            $path = ([System.Uri]$location.artifactLocation.uri).LocalPath
            [pscustomobject]@{
                File       = Get-RelativePath $Root $path
                Line       = [int]$location.region.startLine
                Column     = [int]$location.region.startColumn
                Diagnostic = [string]$result.ruleId
                Level      = if ($result.level) { [string]$result.level } else { 'warning' }
                Message    = [string]$result.message.text
            }
        }
    }
}

function Format-Finding($Finding) {
    $rule = if ($Finding.Rule) { "$($Finding.Rule) / " } else { '' }
    return "- $($Finding.File):$($Finding.Line) [$rule$($Finding.Diagnostic)] $($Finding.Message)"
}

function New-ResultMarkdown($Findings, [string[]]$Targets, [string[]]$NotInProject, [string[]]$ProjectsWithoutAnalyzer) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('## 0. 静的解析の結果')
    $lines.Add('')
    $lines.Add("対象: $($Targets.Count) ファイル（dotnet build + SARIF）")
    if ($NotInProject.Count -gt 0) {
        $lines.Add('')
        $lines.Add("csproj に含まれていないため未解析（Unity で csproj を再生成してから再実行する）: $($NotInProject -join ', ')")
    }
    if ($ProjectsWithoutAnalyzer.Count -gt 0) {
        $lines.Add('')
        $lines.Add("$AnalyzerFileName が入っていない csproj（AIT の診断は出ない。パッケージ導入後に Unity で csproj を再生成する）: $($ProjectsWithoutAnalyzer -join ', ')")
    }

    $lines.Add('')
    if ($Findings.Count -eq 0) {
        $lines.Add('指摘なし')
        return ($lines -join "`n") + "`n"
    }
    $lines.Add('| ルール | 診断 | 重大度 | 件数 |')
    $lines.Add('| --- | --- | --- | --- |')
    foreach ($group in $Findings | Group-Object Rule, Diagnostic, Level | Sort-Object Name) {
        $first = $group.Group[0]
        $rule = if ($first.Rule) { $first.Rule } else { '（規約外）' }
        $lines.Add("| $rule | $($first.Diagnostic) | $($first.Level) | $($group.Count) |")
    }

    $sections = @(
        @{ Title = '確定（static）: そのまま修正すべき点に入れる'; Items = @($Findings | Where-Object { $_.Check -eq 'static' }) },
        @{ Title = '候補（hybrid）: AI が採否を判断する'; Items = @($Findings | Where-Object { $_.Check -eq 'hybrid' }) },
        @{ Title = '規約外の診断（コンパイラ・既製アナライザ）'; Items = @($Findings | Where-Object { -not $_.Check }) }
    )
    foreach ($section in $sections | Where-Object { $_.Items.Count -gt 0 }) {
        $lines.Add('')
        $lines.Add("### $($section.Title)")
        $lines.Add('')
        foreach ($finding in $section.Items | Sort-Object File, Line) { $lines.Add((Format-Finding $finding)) }
    }
    return ($lines -join "`n") + "`n"
}

$root = (Resolve-Path -LiteralPath $ProjectRoot).Path
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# powershell -File ではカンマ区切りが配列にならず1つの文字列で届くので、ここで分ける
$Files = @($Files | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
if ($Files.Count -eq 0) { $Files = Get-ChangedFiles $root $Base }
$targets = @($Files | ForEach-Object { Get-RelativePath $root $_ } |
        Where-Object { $_.EndsWith('.cs') -and (Test-Path -LiteralPath (Join-Path $root $_)) } |
        Sort-Object -Unique)
if ($targets.Count -eq 0) {
    Write-Host '対象の .cs ファイルが無い'
    exit 0
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host 'dotnet が無いので解析できない。uloop compile と uloop get-logs に切り替える'
    exit $CannotRunExitCode
}
$compileMap = Get-CompileMap $root
if ($compileMap.Count -eq 0) {
    Write-Host 'Unity が生成した csproj が無いので解析できない。Unity で csproj を生成するか、uloop compile と uloop get-logs に切り替える'
    exit $CannotRunExitCode
}

$notInProject = @($targets | Where-Object { -not $compileMap.ContainsKey($_.ToLowerInvariant()) })
$projects = @($targets | ForEach-Object { $compileMap[$_.ToLowerInvariant()] } | Where-Object { $_ } | Sort-Object -Unique)
$projectsWithoutAnalyzer = @($projects | Where-Object { -not (Select-String -LiteralPath $_ -SimpleMatch $AnalyzerFileName -Quiet) } |
        ForEach-Object { [System.IO.Path]::GetFileName($_) })

$logPath = Join-Path $OutDir 'dotnet-build.log'
Set-Content -LiteralPath $logPath -Value '' -Encoding UTF8
$results = [System.Collections.Generic.List[object]]::new()
foreach ($project in $projects) {
    $name = [System.IO.Path]::GetFileNameWithoutExtension($project)
    $sarifPath = Join-Path $OutDir "$name.sarif"
    if (Test-Path -LiteralPath $sarifPath) { Remove-Item -LiteralPath $sarifPath }

    # 依存先を先に通常ビルドしておき、対象の csproj だけを作り直して SARIF を取る（依存先の SARIF で上書きされないようにする）
    Invoke-DotnetBuild @($project, '-nologo', '-v:q') $logPath | Out-Null
    Invoke-DotnetBuild @($project, '--no-dependencies', '--no-incremental', '-nologo', '-v:q', "-p:ErrorLog=$sarifPath%2Cversion=2.1") $logPath | Out-Null
    if (-not (Test-Path -LiteralPath $sarifPath)) {
        Write-Host "$name の解析結果（SARIF）が出なかった。ログ: $logPath"
        Write-Host 'uloop compile と uloop get-logs に切り替える'
        exit $CannotRunExitCode
    }
    foreach ($result in Read-SarifResults $sarifPath $root) { $results.Add($result) }
}

$ruleMapPath = Join-Path $OutDir 'rule-map.json'
$ruleMap = if (Test-Path -LiteralPath $ruleMapPath) { Get-Content -LiteralPath $ruleMapPath -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null }
$checkByRule = @{}
if ($ruleMap) { foreach ($rule in @($ruleMap.rules)) { $checkByRule[$rule.id] = $rule.check } }

$targetSet = @{}
foreach ($target in $targets) { $targetSet[$target.ToLowerInvariant()] = $true }
$findings = @($results | Where-Object { $targetSet.ContainsKey($_.File.ToLowerInvariant()) } |
        Sort-Object File, Line, Column, Diagnostic -Unique |
        ForEach-Object {
            $rule = if ($ruleMap) { $ruleMap.diagnostics.($_.Diagnostic) } else { $null }
            $_ | Add-Member -NotePropertyName Rule -NotePropertyValue $rule -PassThru |
                Add-Member -NotePropertyName Check -NotePropertyValue $(if ($rule) { $checkByRule[$rule] } else { $null }) -PassThru
        })

$utf8 = [System.Text.UTF8Encoding]::new($false)
$jsonPath = Join-Path $OutDir 'static-analysis.json'
$json = [ordered]@{
    targets                 = $targets
    notInProject            = $notInProject
    projectsWithoutAnalyzer = $projectsWithoutAnalyzer
    findings                = $findings
} | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($jsonPath, $json, $utf8)

$markdown = New-ResultMarkdown $findings $targets $notInProject $projectsWithoutAnalyzer
[System.IO.File]::WriteAllText((Join-Path $OutDir 'static-analysis.md'), $markdown, $utf8)
Write-Host $markdown
Write-Host "json: $jsonPath"
if (-not $ruleMap) { Write-Host "rule-map.json が無いのでルール ID を付けていない。先に resolve-code-rules.ps1 を実行する" }
exit 0
