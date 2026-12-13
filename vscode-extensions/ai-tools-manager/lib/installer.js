const vscode = require('vscode');
const childProcess = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

/**
 * 拡張のインストール・更新・アンインストールを行う。
 * VSIX を `npx @vscode/vsce package` で作り、VSCode の組み込みコマンドで入れる。
 * 組み込みコマンドを使うのは、拡張一覧・extensions.json・依存関係の確認を VSCode に任せるため。
 */

/** vsce に渡す引数。LICENSE と repository が無くても対話プロンプトで止まらないようにする */
const VSCE_PACKAGE_ARGS = [
    '--yes', '@vscode/vsce', 'package',
    '--skip-license', '--allow-missing-repository', '--no-rewrite-relative-links',
];

/**
 * 引数をシェル用に二重引用符で囲む。npx は Windows では .cmd なので shell 経由で起動する必要がある。
 */
function quoteArgument(value) {
    return `"${String(value).replace(/"/g, '\\"')}"`;
}

/**
 * コマンドを実行し、出力を出力チャンネルへ流す。終了コードが 0 以外なら例外を投げる。
 * @param {string} command 実行するコマンド
 * @param {string[]} args 引数（空白を含むものは呼び出し側で quoteArgument する）
 * @param {string} cwd 作業フォルダ
 * @param {vscode.OutputChannel} output ログの出力先
 */
function runCommand(command, args, cwd, output) {
    output.appendLine(`> ${command} ${args.join(' ')}  (${cwd})`);
    return new Promise((resolve, reject) => {
        const child = childProcess.spawn(command, args, { cwd, shell: true, windowsHide: true });
        child.stdout.on('data', data => output.append(data.toString()));
        child.stderr.on('data', data => output.append(data.toString()));
        child.on('error', error => reject(new Error(`${command} を起動できませんでした: ${error.message}`)));
        child.on('close', code => {
            if (code === 0) {
                resolve();
            } else {
                reject(new Error(`${command} が終了コード ${code} で失敗しました`));
            }
        });
    });
}

/**
 * 拡張フォルダから VSIX を作り、そのパスを返す。Node.js が無い・vsce が失敗した場合は例外を投げる。
 * @param {object} tool catalog.scanTools の要素
 * @param {string} outputFolder VSIX を置く一時フォルダ
 * @param {vscode.OutputChannel} output ログの出力先
 */
async function buildVsix(tool, outputFolder, output) {
    const vsixPath = path.join(outputFolder, `${tool.name}-${tool.version}.vsix`);
    try {
        await runCommand('npx', [...VSCE_PACKAGE_ARGS, '--out', quoteArgument(vsixPath)], tool.folderPath, output);
    } catch (error) {
        // 最も多い原因は Node.js が無い（または VSCode の起動後に入れて PATH が古い）こと
        throw new Error(`VSIX を作れませんでした。Node.js（npx）が使えるか確認してください。${error.message}`);
    }
    return vsixPath;
}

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
