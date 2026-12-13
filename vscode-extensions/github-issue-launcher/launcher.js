const vscode = require('vscode');
const fs = require('fs');
const path = require('path');
const { isSamePath } = require('./workspaces');

/**
 * Claude Code セッションの起動と、別ウィンドウへの起動要求の受け渡し。
 *
 * Claude Code のチャットタブ（URI ハンドラ）は「フォーカス中のウィンドウのフォルダ」でしか開けない。
 * そのため作業先が別のフォルダなら、要求をファイルに書いてからそのフォルダをウィンドウで開き、
 * 開いた側のウィンドウで動いているこの拡張が要求を拾って起動する。
 * 受け渡しには globalState ではなく globalStorage 配下のファイルを使う。
 * globalState は他ウィンドウでの更新が即時に見える保証が無いため。
 */

const CONFIG_SECTION = 'githubIssueLauncher';
const CLAUDE_EXTENSION_ID = 'anthropic.claude-code';
const PENDING_FILE_NAME = 'pending-launches.json';

/** 受け渡し要求の有効期限。ウィンドウが開くまでの時間より十分長く、放置された要求が後で暴発しない程度 */
const PENDING_TTL_MS = 5 * 60 * 1000;

/** {name} 形式のプレースホルダを values の値で置き換える。未定義のものはそのまま残す */
function expandTemplate(template, values) {
    return template.replace(/\{(\w+)\}/g, (match, key) => (key in values ? String(values[key]) : match));
}

/** 起動要求ファイルのパス */
function pendingFilePath(context) {
    return path.join(context.globalStorageUri.fsPath, PENDING_FILE_NAME);
}

/** 起動要求を読む。無い・壊れている場合は空配列 */
function readPendingLaunches(context) {
    try {
        const list = JSON.parse(fs.readFileSync(pendingFilePath(context), 'utf8'));
        return Array.isArray(list) ? list : [];
    } catch {
        return [];
    }
}

/** 起動要求を書き戻す */
function writePendingLaunches(context, list) {
    fs.mkdirSync(context.globalStorageUri.fsPath, { recursive: true });
    fs.writeFileSync(pendingFilePath(context), JSON.stringify(list, null, 2), 'utf8');
}

/** folderPath がこのウィンドウで開いているワークスペースフォルダか */
function isOpenInThisWindow(folderPath) {
    return (vscode.workspace.workspaceFolders || []).some(folder => isSamePath(folder.uri.fsPath, folderPath));
}

/** チャットタブ方式: Claude Code の URI ハンドラでプロンプト入力済みのタブを開く（自動送信はされない） */
async function openChatTab(prompt) {
    if (!vscode.extensions.getExtension(CLAUDE_EXTENSION_ID)) {
        vscode.window.showErrorMessage('Claude Code 拡張（anthropic.claude-code）がインストールされていません。');
        return;
    }
    // Uri.from + encodeURIComponent にしておくと、改行や & を含むプロンプトでも 1 つの値として届く
    const uri = vscode.Uri.from({
        scheme: vscode.env.uriScheme,
        authority: CLAUDE_EXTENSION_ID,
        path: '/open',
        query: `prompt=${encodeURIComponent(prompt)}`,
    });
    await vscode.env.openExternal(uri);
}

/** ターミナル方式: 統合ターミナルで claude CLI をプロンプト付きで起動する（CLI はプロンプトを即送信する） */
function openTerminal(folderPath, prompt) {
    const config = vscode.workspace.getConfiguration(CONFIG_SECTION);
    // シェルを経由させないことで、改行や引用符を含むプロンプトをエスケープなしで渡す
    const terminal = vscode.window.createTerminal({
        name: `Claude: ${path.basename(folderPath)}`,
        cwd: folderPath,
        shellPath: config.get('terminalCommand', 'claude'),
        shellArgs: [...config.get('terminalArgs', ['--permission-mode', 'plan']), prompt],
    });
    terminal.show();
}

/** このウィンドウで、設定された方式でセッションを開く */
async function launchHere(folderPath, prompt) {
    const mode = vscode.workspace.getConfiguration(CONFIG_SECTION).get('launchMode', 'chatTab');
    if (mode === 'terminal') {
        openTerminal(folderPath, prompt);
    } else {
        await openChatTab(prompt);
    }
}

/**
 * folderPath でプロンプト入りの Claude Code セッションを開く。
 * 別フォルダなら要求を保存してそのフォルダをウィンドウで開き、開いた側で起動させる。
 */
async function launchSession(context, folderPath, prompt) {
    if (isOpenInThisWindow(folderPath)) {
        await launchHere(folderPath, prompt);
        return;
    }

    const now = Date.now();
    const pending = readPendingLaunches(context)
        .filter(request => now - request.createdAt < PENDING_TTL_MS && !isSamePath(request.folderPath, folderPath));
    pending.push({ folderPath, prompt, createdAt: now });
    writePendingLaunches(context, pending);

    vscode.window.showInformationMessage(
        `${path.basename(folderPath)} をウィンドウで開きます。開いたウィンドウで Claude Code が起動します。`
        + '（既に開いているウィンドウが前面に出ない場合は、そのウィンドウをクリックしてください）'
    );
    await vscode.commands.executeCommand('vscode.openFolder', vscode.Uri.file(folderPath), { forceNewWindow: true });
}

/**
 * このウィンドウ宛ての起動要求があれば取り出して起動する。
 * 起動直後と、ウィンドウがフォーカスを得たとき（既存ウィンドウが前面に出た場合）に呼ぶ。
 */
async function consumePendingLaunches(context) {
    const pending = readPendingLaunches(context);
    if (pending.length === 0) return;

    const now = Date.now();
    const alive = pending.filter(request => now - request.createdAt < PENDING_TTL_MS);
    const mine = alive.filter(request => isOpenInThisWindow(request.folderPath));
    if (mine.length === 0 && alive.length === pending.length) return;
    // 他ウィンドウの要求を消さないよう、自分宛てと期限切れだけを取り除いて書き戻す
    writePendingLaunches(context, alive.filter(request => !mine.includes(request)));

    for (const request of mine) {
        await launchHere(request.folderPath, request.prompt);
    }
}

module.exports = {
    expandTemplate,
    launchSession,
    consumePendingLaunches,
};
