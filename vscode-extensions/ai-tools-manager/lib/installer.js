const vscode = require('vscode');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { buildVsix } = require('./vsixBuilder');

/**
 * 拡張のインストール・更新・アンインストールを行う。
 * VSIX を `npx @vscode/vsce package`（lib/vsixBuilder.js）で作り、VSCode の組み込みコマンドで入れる。
 * 組み込みコマンドを使うのは、拡張一覧・extensions.json・依存関係の確認を VSCode に任せるため。
 */

/**
 * 拡張の VSIX を作ってインストールする。更新も同じ手順（VSCode が上書きする）。
 * @param {object} tool catalog.scanTools の要素
 * @param {vscode.OutputChannel} output ログの出力先
 */
async function installTool(tool, output) {
    const outputFolder = fs.mkdtempSync(path.join(os.tmpdir(), 'ai-tools-manager-'));
    try {
        output.appendLine(`--- ${tool.displayName} v${tool.version} をインストール ---`);
        const vsixPath = await buildVsix(tool, outputFolder, output);
        await vscode.commands.executeCommand('workbench.extensions.installExtension', vscode.Uri.file(vsixPath));
        output.appendLine(`インストールしました: ${tool.id} v${tool.version}`);
    } finally {
        fs.rmSync(outputFolder, { recursive: true, force: true });
    }
}

/**
 * 拡張をアンインストールする。見つからない・組み込み拡張の場合は VSCode が例外を投げる。
 * @param {string} id 拡張 ID
 * @param {vscode.OutputChannel} output ログの出力先
 */
async function uninstallExtension(id, output) {
    output.appendLine(`--- ${id} をアンインストール ---`);
    await vscode.commands.executeCommand('workbench.extensions.uninstallExtension', id);
    output.appendLine(`アンインストールしました: ${id}`);
}

/**
 * ウィンドウの再読み込みを促す通知を出す。
 * @param {string} message 通知の本文
 */
async function promptReload(message) {
    const reload = 'ウィンドウを再読み込み';
    const picked = await vscode.window.showInformationMessage(message, reload);
    if (picked === reload) {
        await vscode.commands.executeCommand('workbench.action.reloadWindow');
    }
}

module.exports = { installTool, uninstallExtension, promptReload };
