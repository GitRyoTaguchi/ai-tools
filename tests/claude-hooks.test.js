const assert = require('node:assert/strict');
const path = require('path');
const test = require('node:test');
const { buildNotifyCommand, getMessage } = require('../claude/notify');
const { formatStatusLine, readTailLines, roundHalfEven } = require('../claude/statusline');
const { createTempFolder, writeFile, runScript } = require('./helpers');

test('偶数丸めで .5 は偶数側に寄せる', () => {
    assert.deepEqual([0.5, 1.5, 2.5, 2.4, 2.6, 68.0].map(roundHalfEven), [0, 2, 2, 2, 3, 68]);
});

test('used_percentage があればそれでバーを出す', () => {
    const line = formatStatusLine({
        model: { display_name: 'Opus' },
        workspace: { current_dir: 'D:\\work\\proj\\' },
        context_window: { used_percentage: 34.7 },
    });
    assert.equal(line, '[Opus] proj | ▓▓▓░░░░░░░ 34% ctx');
});

test('100% を超えてもバーは 10 マスまで', () => {
    const line = formatStatusLine({ model: { display_name: 'S' }, workspace: { current_dir: '/a/b' }, context_window: { used_percentage: 120 } });
    assert.equal(line, '[S] b | ▓▓▓▓▓▓▓▓▓▓ 120% ctx');
});

test('使用量が分からなければ ctx: - を出す', () => {
    assert.equal(formatStatusLine({}), '[]  | ctx: -');
    assert.equal(formatStatusLine({ model: { display_name: 'S' }, transcript_path: '/no/such/file' }), '[S]  | ctx: -');
});

test('トランスクリプトの最後の usage から使用量を計算する', context => {
    const transcript = path.join(createTempFolder(context), 'session.jsonl');
    const lines = [];
    for (let index = 0; index < 300; index++) lines.push(JSON.stringify({ type: 'user', message: { content: 'あ'.repeat(index * 40) } }));
    lines.push(JSON.stringify({ message: { usage: { input_tokens: 2500, cache_creation_input_tokens: 500, cache_read_input_tokens: 65000 } } }));
    lines.push('{"broken": "usage"');
    writeFile(transcript, `${lines.join('\r\n')}\r\n`);

    const line = formatStatusLine({ model: { display_name: 'S' }, workspace: { current_dir: '/x/y' }, transcript_path: transcript });
    assert.equal(line, '[S] y | ▓▓▓░░░░░░░ 34% ctx (68k/200k)');
});

test('末尾の行だけを読む（日本語がチャンクの境目にあっても壊さない）', context => {
    const filePath = path.join(createTempFolder(context), 'tail.txt');
    const lines = Array.from({ length: 5000 }, (_, index) => `${index}:${'日本語'.repeat(index % 50)}`);
    writeFile(filePath, `${lines.join('\n')}\n`);
    assert.deepEqual(readTailLines(filePath, 80), lines.slice(-80));
    assert.deepEqual(readTailLines(filePath, 10000), lines);
});

test('statusline.js は標準入力の JSON を読んで1行出す', () => {
    const input = JSON.stringify({ model: { display_name: 'Opus' }, workspace: { current_dir: '/p/q' }, context_window: { used_percentage: 5 } });
    const result = runScript('claude/statusline.js', [], { input });
    assert.equal(result.code, 0);
    assert.equal(result.stdout, '[Opus] q | ░░░░░░░░░░ 5% ctx\n');
    assert.equal(runScript('claude/statusline.js', [], { input: 'not json' }).stdout, '[]  | ctx: -\n');
});

test('通知の文言は notification だけが要対応で、ほかは完了', () => {
    assert.equal(getMessage('notification').title, 'Claude Code - 要対応');
    assert.equal(getMessage('stop').title, 'Claude Code - 完了');
    assert.equal(getMessage('other').title, 'Claude Code - 完了');
});

test('OS ごとの通知コマンド', () => {
    const message = { title: "It's \"T\"", body: '本文', level: 'Warning' };

    const windows = buildNotifyCommand(message, 'win32');
    assert.equal(windows.command, 'powershell.exe');
    const script = Buffer.from(windows.args[windows.args.length - 1], 'base64').toString('utf16le');
    assert.match(script, /ShowBalloonTip\(5000, 'It''s "T"', '本文', \[System\.Windows\.Forms\.ToolTipIcon\]::Warning\)/);

    assert.deepEqual(buildNotifyCommand(message, 'darwin'), {
        command: 'osascript',
        args: ['-e', 'display notification "本文" with title "It\'s \\"T\\""'],
    });
    assert.deepEqual(buildNotifyCommand(message, 'linux'), { command: 'notify-send', args: ['--urgency', 'critical', "It's \"T\"", '本文'] });
    assert.equal(buildNotifyCommand(message, 'aix'), null);
});

test('notify.js --dry-run は通知を出さずにコマンドを表示する', () => {
    const result = runScript('claude/notify.js', ['--event', 'notification', '--dry-run']);
    assert.equal(result.code, 0);
    if (['win32', 'darwin', 'linux'].includes(process.platform)) assert.ok(JSON.parse(result.stdout).command);
});
