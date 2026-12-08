$data = $input | Out-String | ConvertFrom-Json
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$model = $data.model.display_name
$dirname = Split-Path $data.workspace.current_dir -Leaf

# Prefer context_window.used_percentage when provided
$pct = $data.context_window.used_percentage
$usedTokens = $null
$maxTokens = $data.context_window.context_window_size
if ($null -eq $maxTokens -or $maxTokens -le 0) { $maxTokens = 200000 }

# Fallback: compute from the last assistant message usage in the transcript
if ($null -eq $pct -and $data.transcript_path -and (Test-Path $data.transcript_path)) {
    try {
        $lines = Get-Content $data.transcript_path -Tail 80 -Encoding UTF8
        for ($i = $lines.Count - 1; $i -ge 0; $i--) {
            if ($lines[$i] -notmatch '"usage"') { continue }
            try { $obj = $lines[$i] | ConvertFrom-Json } catch { continue }
            $u = $obj.message.usage
            if ($null -eq $u -or $null -eq $u.input_tokens) { continue }
            $usedTokens = [long]$u.input_tokens
            if ($u.cache_creation_input_tokens) { $usedTokens += [long]$u.cache_creation_input_tokens }
            if ($u.cache_read_input_tokens)     { $usedTokens += [long]$u.cache_read_input_tokens }
            $pct = [math]::Round($usedTokens * 100.0 / $maxTokens)
            break
        }
    } catch {}
}

$full = [string][char]0x2593   # dark shade block
$empty = [string][char]0x2591  # light shade block

if ($null -ne $pct) {
    $p = [math]::Floor($pct)
    $filled = [math]::Max(0, [math]::Min(10, [math]::Floor($p / 10)))
    $bar = ($full * $filled) + ($empty * (10 - $filled))
    $tok = ""
    if ($null -ne $usedTokens) {
        $tok = " ($([math]::Round($usedTokens / 1000))k/$([math]::Round($maxTokens / 1000))k)"
    }
    Write-Host "[$model] $dirname | $bar $p% ctx$tok"
} else {
    Write-Host "[$model] $dirname | ctx: -"
}
