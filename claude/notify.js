#!/usr/bin/env node
/**
 * Claude Code の完了時・入力待ちのときに OS の通知を出す。
 * Windows: 通知領域のバルーン（PowerShell 経由） / Mac: osascript / Linux: notify-send（無ければ何もしない）
 *
 * settings.json の hooks から `node "<ホーム>/.claude/notify.js" --event stop` のように呼ぶ。
 *
 * オプション:
 *   --event <stop|notification>   通知の種類。既定は stop（notification 以外はすべて完了として扱う）
 *   --dry-run                     通知を出さず、実行するコマンドを表示する（動作確認用）
 */
const childProcess = require('child_process');
const { parseArgs } = require('util');

const BALLOON_MILLISECONDS = 5000;
/** バルーンが消える前にプロセスが終わるとアイコンごと消えるため、表示時間より少し長く待つ */
const BALLOON_WAIT_MILLISECONDS = 6000;

const MESSAGES = {
    notification: { title: 'Claude Code - 要対応', body: '質問・許可待ちで停止しています', level: 'Warning' },
    stop: { title: 'Claude Code - 完了', body: 'タスクが完了しました', level: 'Info' },
};

/**
 * イベント名から通知の文言を返す。notification 以外は完了扱いにする。
 */
function getMessage(event) {
    return event === 'notification' ? MESSAGES.notification : MESSAGES.stop;
}

/**
 * PowerShell の単一引用符の文字列リテラル用に、引用符をエスケープする。
 */
function escapeSingleQuoted(text) {
    return text.replace(/'/g, "''");
}

/**
 * AppleScript の二重引用符の文字列リテラル用にエスケープする。
 */
function escapeAppleScript(text) {
    return text.replace(/\\/g, '\\\\').replace(/"/g, '\\"');
}

/**
 * OS ごとに通知を出すコマンドを返す。通知の手段が無い OS では null を返す。
 * @param {{title: string, body: string, level: string}} message 通知の文言
 * @param {string} platformName process.platform の値
 * @returns {{command: string, args: string[]}|null}
 */
function buildNotifyCommand(message, platformName) {
    if (platformName === 'win32') {
        const script = [
            'Add-Type -AssemblyName System.Windows.Forms',
            'Add-Type -AssemblyName System.Drawing',
            '$n = New-Object System.Windows.Forms.NotifyIcon',
            '$n.Icon = [System.Drawing.SystemIcons]::Information',
            '$n.Visible = $true',
            `$n.ShowBalloonTip(${BALLOON_MILLISECONDS}, '${escapeSingleQuoted(message.title)}', '${escapeSingleQuoted(message.body)}', [System.Windows.Forms.ToolTipIcon]::${message.level})`,
            `Start-Sleep -Milliseconds ${BALLOON_WAIT_MILLISECONDS}`,
            '$n.Dispose()',
        ].join('; ');
        // 日本語を壊さずに渡すため、スクリプトは UTF-16LE の Base64（-EncodedCommand）にする
        const encoded = Buffer.from(script, 'utf16le').toString('base64');
        return { command: 'powershell.exe', args: ['-NoProfile', '-NonInteractive', '-EncodedCommand', encoded] };
    }
    if (platformName === 'darwin') {
        const script = `display notification "${escapeAppleScript(message.body)}" with title "${escapeAppleScript(message.title)}"`;
        return { command: 'osascript', args: ['-e', script] };
    }
    if (platformName === 'linux') {
        const urgency = message.level === 'Warning' ? 'critical' : 'normal';
        return { command: 'notify-send', args: ['--urgency', urgency, message.title, message.body] };
    }
    return null;
}

/**
 * 引数に従って通知を出す。通知コマンドが無い・失敗した場合も Claude Code を止めないよう黙って終わる。
 */
function main(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            event: { type: 'string', default: 'stop' },
            'dry-run': { type: 'boolean', default: false },
        },
    });
    const notify = buildNotifyCommand(getMessage(values.event), process.platform);
    if (!notify) return;
    if (values['dry-run']) {
        console.log(JSON.stringify(notify));
        return;
    }
    childProcess.spawnSync(notify.command, notify.args, { stdio: 'ignore', windowsHide: true });
}

if (require.main === module) {
    try {
        main(process.argv.slice(2));
    } catch (error) {
        console.error(error.message);
    }
}

module.exports = { getMessage, buildNotifyCommand };
