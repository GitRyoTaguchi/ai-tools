const childProcess = require('child_process');
const path = require('path');

/**
 * 拡張フォルダから VSIX を `npx @vscode/vsce package` で作る。
 * マネージャー（lib/installer.js）と scripts/install-extension.js の両方から使うため、vscode モジュールに依存しない。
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
 * コマンドを shell 経由で実行し、出力をログへ流す。終了コードが 0 以外なら例外を投げる。
 * @param {string} command 実行するコマンド
 * @param {string[]} args 引数（空白を含むものは呼び出し側で quoteArgument する）
 * @param {string} cwd 作業フォルダ
 * @param {{append: function(string): void, appendLine: function(string): void}} log ログの出力先
 */
function runCommand(command, args, cwd, log) {
    log.appendLine(`> ${command} ${args.join(' ')}  (${cwd})`);
    return new Promise((resolve, reject) => {
        // 引数の配列と shell を併用すると Node.js 24 以降で警告が出るので、1つのコマンド文字列にして渡す
        const child = childProcess.spawn([command, ...args].join(' '), { cwd, shell: true, windowsHide: true });
        child.stdout.on('data', data => log.append(data.toString()));
        child.stderr.on('data', data => log.append(data.toString()));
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
 * @param {{name: string, version: string, folderPath: string}} tool 拡張の名前・バージョン・フォルダ
 * @param {string} outputFolder VSIX を置くフォルダ
 * @param {{append: function(string): void, appendLine: function(string): void}} log ログの出力先
 */
async function buildVsix(tool, outputFolder, log) {
    const vsixPath = path.join(outputFolder, `${tool.name}-${tool.version}.vsix`);
    try {
        await runCommand('npx', [...VSCE_PACKAGE_ARGS, '--out', quoteArgument(vsixPath)], tool.folderPath, log);
    } catch (error) {
        // 最も多い原因は Node.js が無い（または VSCode の起動後に入れて PATH が古い）こと
        throw new Error(`VSIX を作れませんでした。Node.js（npx）が使えるか確認してください。${error.message}`);
    }
    return vsixPath;
}

module.exports = { VSCE_PACKAGE_ARGS, buildVsix };
