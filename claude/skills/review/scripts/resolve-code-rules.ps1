<#
.SYNOPSIS
    共通規約（ai-tools パッケージの common.coderules.json）とプロジェクト規約（.ai-tools/code-rules.json）をマージし、
    .editorconfig の管理ブロック・AI レビュー観点（Markdown）・診断 ID とルールの対応表を作る。
.PARAMETER ProjectRoot
    Unity プロジェクトの直下。省略時はカレントフォルダ。
.PARAMETER CommonRules
    共通規約ファイルのパス。省略時は Packages/manifest.json の参照先、Packages/ 直下、Library/PackageCache の順に探す。
.PARAMETER OutDir
    AI レビュー観点（review-points.md）と対応表（rule-map.json）の出力先。
.PARAMETER Check
    .editorconfig を書き換えず、管理ブロックが古いかどうかだけを調べる。
.OUTPUTS
    終了コード 0: 成功（-Check では最新） / 1: -Check で管理ブロックが古い / 2: プロジェクト規約が無い / 3: 規約ファイルの誤りなどで解決できない
#>
[CmdletBinding()]
param(
    [string]$ProjectRoot = (Get-Location).Path,
    [string]$CommonRules,
    [string]$OutDir = (Join-Path $env:TEMP 'ai-tools-review'),
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
# Git Bash などから呼ばれたときに日本語が化けないようにする
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$PackageName = 'com.gitryotaguchi.ai-tools'
$BlockBegin = '# BEGIN ai-tools code-rules (generated)'
$BlockEnd = '# END ai-tools code-rules'
$ValidChecks = @('static', 'hybrid', 'ai', 'practice')
$ValidSeverities = @('error', 'warning', 'suggestion', 'silent', 'none')

# 規約ファイルの誤りは、どのファイルのどこかが分かるメッセージで止める
function Stop-WithRuleError([string]$Message) {
    throw [System.IO.InvalidDataException]::new($Message)
}

function Read-JsonFile([string]$Path) {
    return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Find-CommonRules([string]$Root) {
    $relative = 'CodeRules\common.coderules.json'
    $manifestPath = Join-Path $Root 'Packages\manifest.json'
    if (Test-Path -LiteralPath $manifestPath) {
        $reference = (Read-JsonFile $manifestPath).dependencies.$PackageName
        if ($reference -and $reference.StartsWith('file:')) {
            $packagePath = $reference.Substring(5)
            if (-not [System.IO.Path]::IsPathRooted($packagePath)) {
                $packagePath = Join-Path (Join-Path $Root 'Packages') $packagePath
            }
            $candidate = Join-Path $packagePath $relative
            if (Test-Path -LiteralPath $candidate) { return (Resolve-Path -LiteralPath $candidate).Path }
        }
    }

    $embedded = Join-Path $Root "Packages\$PackageName\$relative"
    if (Test-Path -LiteralPath $embedded) { return $embedded }

    $cache = Join-Path $Root 'Library\PackageCache'
    if (Test-Path -LiteralPath $cache) {
        # Git 参照のパッケージは <名前>@<ハッシュ> に展開される。更新直後は古いものが残るので新しい順に見る
        $found = Get-ChildItem -LiteralPath $cache -Directory -Filter "$PackageName@*" |
            Sort-Object LastWriteTime -Descending |
            ForEach-Object { Join-Path $_.FullName $relative } |
            Where-Object { Test-Path -LiteralPath $_ } |
            Select-Object -First 1
        if ($found) { return $found }
    }
    return $null
}

function Get-PropertyNames($Object) {
    if ($null -eq $Object) { return @() }
    return @($Object.PSObject.Properties | ForEach-Object Name)
}

function ConvertTo-SnakeCase([string]$Name) {
    return ([regex]::Replace($Name, '(?<=[a-z0-9])([A-Z])', '_$1')).ToLowerInvariant()
}

# .editorconfig の値は ; と # 以降がコメントとして捨てられるので、それらを含む値は書き出さない
function Format-OptionValue([string]$RuleId, [string]$Key, $Value) {
    if ($Value -is [bool]) {
        $text = $Value.ToString().ToLowerInvariant()
    }
    elseif ($Value -is [System.Array]) {
        if ($Value.Count -gt 0 -and $Value[0] -is [System.Management.Automation.PSCustomObject]) {
            $text = ($Value | ForEach-Object {
                    if ($_.message) { "$($_.symbol)=$($_.message)" } else { "$($_.symbol)" }
                }) -join '|'
        }
        else {
            $text = ($Value | ForEach-Object { [System.Convert]::ToString($_, [System.Globalization.CultureInfo]::InvariantCulture) }) -join ','
        }
    }
    else {
        $text = [System.Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture)
    }
    if ($text -match '[;#\r\n]') {
        Stop-WithRuleError "$RuleId の options.$Key に ; # 改行 は書けない（.editorconfig でコメント扱いになる）: $text"
    }
    return $text
}

function New-RuleEntry($Source, [string]$Origin) {
    if (-not $Source.id) { Stop-WithRuleError "$Origin に id の無いルールがある" }
    if ($ValidChecks -notcontains $Source.check) { Stop-WithRuleError "$($Source.id) の check が不正: $($Source.check)" }
    if ($Source.severity -and $ValidSeverities -notcontains $Source.severity) { Stop-WithRuleError "$($Source.id) の severity が不正: $($Source.severity)" }
    $diagnostics = @($Source.diagnostics | Where-Object { $_ })
    if (($Source.check -eq 'static' -or $Source.check -eq 'hybrid') -and $diagnostics.Count -eq 0) {
        Stop-WithRuleError "$($Source.id) は $($Source.check) なので diagnostics が要る"
    }

    $options = [ordered]@{}
    foreach ($name in Get-PropertyNames $Source.options) { $options[$name] = $Source.options.$name }
    return [pscustomobject]@{
        Id           = [string]$Source.id
        Title        = [string]$Source.title
        Check        = [string]$Source.check
        Diagnostics  = $diagnostics
        Severity     = if ($Source.severity) { [string]$Source.severity } else { 'warning' }
        OptionPrefix = [string]$Source.optionPrefix
        Options      = $options
        Review       = [string]$Source.review
        Origin       = $Origin
        Disabled     = $false
    }
}

function Merge-CodeRules($Common, $Project) {
    $rules = [System.Collections.Generic.List[object]]::new()
    $byId = @{}
    foreach ($source in @($Common.rules)) {
        $entry = New-RuleEntry $source 'common'
        if ($byId.ContainsKey($entry.Id)) { Stop-WithRuleError "共通規約でルール ID が重複している: $($entry.Id)" }
        $rules.Add($entry)
        $byId[$entry.Id] = $entry
    }

    # 共通規約に無い ID の指定は、タイプミスで規約が効かなくなるのを防ぐためエラーにする
    foreach ($id in Get-PropertyNames $Project.override) {
        if (-not $byId.ContainsKey($id)) { Stop-WithRuleError "override の $id は共通規約に無い" }
        $change = $Project.override.$id
        $target = $byId[$id]
        if ($change.severity) {
            if ($ValidSeverities -notcontains $change.severity) { Stop-WithRuleError "override の $id の severity が不正: $($change.severity)" }
            $target.Severity = [string]$change.severity
        }
        if ($change.review) { $target.Review = [string]$change.review }
        foreach ($name in Get-PropertyNames $change.options) { $target.Options[$name] = $change.options.$name }
    }

    foreach ($id in @($Project.disable | Where-Object { $_ })) {
        if (-not $byId.ContainsKey($id)) { Stop-WithRuleError "disable の $id は共通規約に無い" }
        $byId[$id].Disabled = $true
    }

    foreach ($source in @($Project.rules | Where-Object { $_ })) {
        $entry = New-RuleEntry $source 'project'
        if (-not $entry.Id.StartsWith('PJ-')) { Stop-WithRuleError "プロジェクトで追加するルールの ID は PJ- で始める: $($entry.Id)" }
        if ($byId.ContainsKey($entry.Id)) { Stop-WithRuleError "ルール ID が重複している: $($entry.Id)" }
        $rules.Add($entry)
        $byId[$entry.Id] = $entry
    }

    $owners = @{}
    foreach ($rule in $rules | Where-Object { -not $_.Disabled }) {
        foreach ($diagnostic in $rule.Diagnostics) {
            if ($owners.ContainsKey($diagnostic)) { Stop-WithRuleError "診断 $diagnostic が $($owners[$diagnostic]) と $($rule.Id) の両方にある" }
            $owners[$diagnostic] = $rule.Id
        }
    }
    return $rules
}

function Get-SectionLines($Rules) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('ai_tools.enabled = true')
    $written = @{}
    foreach ($rule in $Rules | Where-Object { -not $_.Disabled -and $_.OptionPrefix }) {
        foreach ($name in $rule.Options.Keys) {
            $value = $rule.Options[$name]
            if ($null -eq $value) { continue }
            $key = "$($rule.OptionPrefix).$(ConvertTo-SnakeCase $name)"
            if ($written.ContainsKey($key)) { Stop-WithRuleError "$key が $($written[$key]) と $($rule.Id) の両方で指定されている" }
            $written[$key] = $rule.Id
            $lines.Add("$key = $(Format-OptionValue $rule.Id $name $value)")
        }
    }
    foreach ($rule in $Rules) {
        $severity = if ($rule.Disabled) { 'none' } else { $rule.Severity }
        foreach ($diagnostic in $rule.Diagnostics) {
            $lines.Add("dotnet_diagnostic.$diagnostic.severity = $severity")
        }
    }
    return $lines
}

function New-EditorConfigBlock($Rules, $Scope, [string]$NewLine) {
    $includes = @($Scope.include | Where-Object { $_ })
    if ($includes.Count -eq 0) { Stop-WithRuleError 'プロジェクト規約の scope.include が空' }

    $body = Get-SectionLines $Rules
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add($BlockBegin)
    $lines.Add('# resolve-code-rules.ps1 が .ai-tools/code-rules.json と共通規約から生成する。手で編集しない')
    foreach ($pattern in $includes) {
        $lines.Add('')
        $lines.Add("[$pattern]")
        $lines.AddRange([string[]]$body)
    }
    foreach ($pattern in @($Scope.generated | Where-Object { $_ })) {
        $lines.Add('')
        $lines.Add("[$pattern]")
        $lines.Add('generated_code = true')
    }
    foreach ($pattern in @($Scope.exclude | Where-Object { $_ })) {
        $lines.Add('')
        $lines.Add("[$pattern]")
        $lines.Add('ai_tools.enabled = false')
    }
    $lines.Add('')
    $lines.Add($BlockEnd)
    return ($lines -join $NewLine)
}

# 管理ブロックの外で同じ診断の重大度を手書きしていると、規約ファイルとずれるので知らせる
function Write-HandWrittenSeverityWarnings([string]$Outside, $Rules) {
    $managed = @{}
    foreach ($rule in $Rules) { foreach ($diagnostic in $rule.Diagnostics) { $managed[$diagnostic] = $rule.Id } }
    foreach ($match in [regex]::Matches($Outside, '(?m)^\s*dotnet_diagnostic\.([A-Za-z0-9]+)\.severity')) {
        $id = $match.Groups[1].Value
        if ($managed.ContainsKey($id)) {
            Write-Warning ".editorconfig の管理ブロック外で $id（$($managed[$id])）の重大度を指定している。規約ファイルで管理する"
        }
    }
}

# 戻り値: 'up-to-date' / 'updated' / 'stale'
function Update-EditorConfig([string]$Path, $Rules, $Scope, [bool]$CheckOnly) {
    $existing = if (Test-Path -LiteralPath $Path) { [System.IO.File]::ReadAllText($Path) } else { $null }
    $newLine = if ($existing -and $existing.Contains("`r`n")) { "`r`n" } else { "`n" }
    $block = New-EditorConfigBlock $Rules $Scope $newLine

    if ($null -eq $existing) {
        $updated = "root = true$newLine$newLine$block$newLine"
        $outside = ''
    }
    else {
        $begin = $existing.IndexOf($BlockBegin)
        $end = $existing.IndexOf($BlockEnd)
        if ($begin -ge 0 -and $end -gt $begin) {
            $after = $end + $BlockEnd.Length
            $updated = $existing.Substring(0, $begin) + $block + $existing.Substring($after)
            $outside = $existing.Substring(0, $begin) + $existing.Substring($after)
        }
        else {
            $separator = if ($existing.EndsWith($newLine)) { $newLine } else { "$newLine$newLine" }
            $updated = $existing + $separator + $block + $newLine
            $outside = $existing
        }
    }
    Write-HandWrittenSeverityWarnings $outside $Rules

    if ($updated -eq $existing) { return 'up-to-date' }
    if ($CheckOnly) { return 'stale' }
    [System.IO.File]::WriteAllText($Path, $updated, [System.Text.UTF8Encoding]::new($false))
    return 'updated'
}

function New-ReviewMarkdown($Rules, [string]$CommonPath, [string]$ProjectPath) {
    $active = @($Rules | Where-Object { -not $_.Disabled })
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('# AI レビュー観点（規約ファイルから生成）')
    $lines.Add('')
    $lines.Add("- 共通規約: $CommonPath")
    $lines.Add("- プロジェクト規約: $ProjectPath")
    $lines.Add('')
    $lines.Add('## 見る観点')
    $lines.Add('')
    $lines.Add('指摘には、どのルールに基づくかをルール ID で付ける。')
    foreach ($rule in $active | Where-Object { $_.Check -eq 'ai' -or $_.Check -eq 'hybrid' }) {
        $lines.Add('')
        if ($rule.Check -eq 'hybrid') {
            $lines.Add("### $($rule.Id): $($rule.Title)（候補＋AI: $($rule.Diagnostics -join ', ')）")
            $lines.Add('')
            $lines.Add("静的解析が挙げた候補（$($rule.Diagnostics -join ', ')）の採否を判断する。採用したものだけを指摘にする。")
        }
        else {
            $lines.Add("### $($rule.Id): $($rule.Title)")
        }
        if ($rule.Review) {
            $lines.Add('')
            $lines.Add($rule.Review)
        }
    }

    $lines.Add('')
    $lines.Add('## 静的解析で判定済みのルール（AI は見ない・grep などで探し直さない）')
    $lines.Add('')
    $lines.Add('静的解析の結果を事実として扱い、修正案だけを書く。')
    $lines.Add('')
    $lines.Add('| ルール | 内容 | 診断 ID |')
    $lines.Add('| --- | --- | --- |')
    foreach ($rule in $active | Where-Object { $_.Check -eq 'static' }) {
        $lines.Add("| $($rule.Id) | $($rule.Title) | $($rule.Diagnostics -join ', ') |")
    }

    $disabled = @($Rules | Where-Object { $_.Disabled })
    if ($disabled.Count -gt 0) {
        $lines.Add('')
        $lines.Add('## プロジェクトで無効にしたルール（指摘しない）')
        $lines.Add('')
        foreach ($rule in $disabled) { $lines.Add("- $($rule.Id): $($rule.Title)") }
    }
    return ($lines -join "`n") + "`n"
}

function New-RuleMap($Rules) {
    $diagnostics = [ordered]@{}
    foreach ($rule in $Rules | Where-Object { -not $_.Disabled }) {
        foreach ($diagnostic in $rule.Diagnostics) { $diagnostics[$diagnostic] = $rule.Id }
    }
    $ruleList = @($Rules | ForEach-Object {
            [ordered]@{
                id          = $_.Id
                title       = $_.Title
                check       = $_.Check
                severity    = if ($_.Disabled) { 'none' } else { $_.Severity }
                diagnostics = @($_.Diagnostics)
                disabled    = $_.Disabled
            }
        })
    return [ordered]@{ rules = $ruleList; diagnostics = $diagnostics } | ConvertTo-Json -Depth 5
}

try {
    $root = (Resolve-Path -LiteralPath $ProjectRoot).Path
    $projectPath = Join-Path $root '.ai-tools\code-rules.json'
    if (-not (Test-Path -LiteralPath $projectPath)) {
        Write-Host "プロジェクト規約が無い: $projectPath"
        exit 2
    }
    if (-not $CommonRules) { $CommonRules = Find-CommonRules $root }
    if (-not $CommonRules -or -not (Test-Path -LiteralPath $CommonRules)) {
        Stop-WithRuleError "共通規約（$PackageName の CodeRules/common.coderules.json）が見つからない。-CommonRules で指定する"
    }

    $common = Read-JsonFile $CommonRules
    $project = Read-JsonFile $projectPath
    foreach ($file in @(@{ Path = $CommonRules; Json = $common }, @{ Path = $projectPath; Json = $project })) {
        if ($file.Json.version -ne 1) { Stop-WithRuleError "$($file.Path) の version は 1 にする" }
    }
    if (-not $project.scope) { Stop-WithRuleError "$projectPath に scope が無い" }

    $rules = Merge-CodeRules $common $project
    $state = Update-EditorConfig (Join-Path $root '.editorconfig') $rules $project.scope $Check.IsPresent

    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $reviewPath = Join-Path $OutDir 'review-points.md'
    $mapPath = Join-Path $OutDir 'rule-map.json'
    $utf8 = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($reviewPath, (New-ReviewMarkdown $rules $CommonRules $projectPath), $utf8)
    [System.IO.File]::WriteAllText($mapPath, (New-RuleMap $rules), $utf8)

    Write-Host "editorconfig: $state"
    Write-Host "review-points: $reviewPath"
    Write-Host "rule-map: $mapPath"
    if ($state -eq 'stale') {
        Write-Host '.editorconfig の管理ブロックが規約ファイルと合っていない。-Check を外して実行すると更新する'
        exit 1
    }
    exit 0
}
catch [System.IO.InvalidDataException] {
    Write-Host "規約ファイルの誤り: $($_.Exception.Message)"
    exit 3
}
catch {
    Write-Host "規約の解決に失敗した: $($_.Exception.Message)"
    exit 3
}
