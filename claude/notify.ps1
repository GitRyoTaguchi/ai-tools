param([string]$Event = "stop")

switch ($Event) {
  "notification" {
    $title = "Claude Code - 要対応"
    $body  = "質問・許可待ちで停止しています"
    $icon  = "Warning"
  }
  default {
    $title = "Claude Code - 完了"
    $body  = "タスクが完了しました"
    $icon  = "Info"
  }
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$n = New-Object System.Windows.Forms.NotifyIcon
$n.Icon = [System.Drawing.SystemIcons]::Information
$n.Visible = $true
$n.ShowBalloonTip(5000, $title, $body, [System.Windows.Forms.ToolTipIcon]::$icon)
Start-Sleep -Milliseconds 6000
$n.Dispose()
