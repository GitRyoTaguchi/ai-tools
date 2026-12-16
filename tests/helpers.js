const childProcess = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

/** リポジトリのルート */
const REPOSITORY_ROOT = path.resolve(__dirname, '..');

/**
 * テスト用の一時フォルダを作り、テストの終わりに消す。
 * @param {import('node:test').TestContext} context テストのコンテキスト
 */
function createTempFolder(context) {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'ai-tools-test-'));
    context.after(() => fs.rmSync(folder, { recursive: true, force: true }));
    return folder;
}

/**
 * ファイルを書き込む。親フォルダが無ければ作る。
 */
function writeFile(filePath, content) {
    fs.mkdirSync(path.dirname(filePath), { recursive: true });
    fs.writeFileSync(filePath, content);
}

/**
 * Node.js でスクリプトを実行し、終了コードと出力を返す。
 * @param {string} script リポジトリのルートからのスクリプトのパス
 * @param {string[]} args 引数
 * @param {object} [options] input・env など spawnSync に渡すオプション
 */
function runScript(script, args, options = {}) {
    const result = childProcess.spawnSync(process.execPath, [path.join(REPOSITORY_ROOT, script), ...args], {
        encoding: 'utf8',
        ...options,
    });
    return { code: result.status, stdout: result.stdout, stderr: result.stderr };
}

/**
 * コマンドが PATH から起動できるかを返す（dotnet が要るテストを飛ばす判定に使う）。
 */
function canRun(command, args) {
    return !childProcess.spawnSync(command, args, { stdio: 'ignore' }).error;
}

module.exports = { REPOSITORY_ROOT, createTempFolder, writeFile, runScript, canRun };
