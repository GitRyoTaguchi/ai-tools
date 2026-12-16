#!/usr/bin/env node
/**
 * このリポジトリの VSCode 拡張（既定は AI Tools マネージャー）をエディタへインストールする。
 *
 * 最初にマネージャーを入れるためのスクリプト。以降の拡張の追加・更新はマネージャーのサイドバーから行う。
 *
 * 既定では `npx @vscode/vsce package` で VSIX を作り、エディタの CLI（code / cursor / windsurf）の
 * --install-extension で入れる。VSCode の正規の手順なので、拡張一覧や依存関係の管理は VSCode に任せられる。
 *
 * --link を付けると、VSIX を作らずに拡張ディレクトリへシンボリックリンクを張る（開発用）。
 * VSCode は <拡張ディレクトリ>/<publisher>.<name>-<version> というフォルダ名しか認識しないため、
 * package.json の値からフォルダ名を組み立てる。同じ拡張の古いバージョンは先に削除する。
 *
 * 使い方:
 *   node scripts/install-extension.js
 *   node scripts/install-extension.js --editor cursor
 *   node scripts/install-extension.js --name claude-config-viewer --link
 *
 * オプション:
 *   --name <フォルダ名>        vscode-extensions/ 配下のフォルダ名。既定は ai-tools-manager
 *   --editor <エディタ>        vscode / cursor / windsurf。既定は vscode
 *   --link                     VSIX の代わりにシンボリックリンクを張る（npx は不要）
 *   --extensions-dir <パス>    --link の張り先の拡張ディレクトリ。既定は <ホーム>/.vscode/extensions など（動作確認用）
 *
 * 終了コード: 0 成功 / 1 失敗
 */
const fs = require('fs');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');
const platform = require('./lib/platform');
const { buildVsix } = require('../vscode-extensions/ai-tools-manager/lib/vsixBuilder');

const DEFAULT_NAME = 'ai-tools-manager';
const REPOSITORY_ROOT = path.resolve(__dirname, '..');

/** 端末へ出すログ。vsixBuilder の出力先の形（append / appendLine）に合わせる */
const consoleLog = {
    append: text => process.stdout.write(text),
    appendLine: text => process.stdout.write(`${text}\n`),
};

/**
 * コマンドライン引数を読む。不正なら例外を投げる。
 */
function parseOptions(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            name: { type: 'string', default: DEFAULT_NAME },
            editor: { type: 'string', default: 'vscode' },
            link: { type: 'boolean', default: false },
            'extensions-dir': { type: 'string' },
        },
    });
    platform.assertEditor(values.editor);
    return {
        name: values.name,
        editor: values.editor,
        link: values.link,
        extensionsRoot: values['extensions-dir'] || platform.getExtensionsRoot(values.editor),
    };
}

/**
 * 拡張ディレクトリから、同じ拡張（<publisher>.<name>-*）のフォルダを探して返す。大文字小文字は区別しない。
 * @param {string} extensionsRoot 拡張ディレクトリ
 * @param {string} prefix "<publisher>.<name>-"
 */
function findInstalledFolders(extensionsRoot, prefix) {
    let entries;
    try {
        entries = fs.readdirSync(extensionsRoot, { withFileTypes: true });
    } catch {
        return [];
    }
    const lowerPrefix = prefix.toLowerCase();
    // リンクで入れたものも対象にするため、ディレクトリとシンボリックリンクの両方を見る
    return entries
        .filter(entry => entry.isDirectory() || entry.isSymbolicLink())
        .filter(entry => entry.name.toLowerCase().startsWith(lowerPrefix))
        .map(entry => entry.name);
}

/**
 * 拡張ディレクトリへシンボリックリンクを張る。同じ拡張の別バージョンのフォルダは先に削除する。
 */
function installByLink(source, manifest, extensionsRoot) {
    if (!fs.existsSync(extensionsRoot)) {
        throw new Error(`拡張ディレクトリが見つかりません: ${extensionsRoot}`);
    }
    // 同一拡張の別バージョンが並存すると VSCode の読み込みが不定になる
    for (const name of findInstalledFolders(extensionsRoot, `${manifest.publisher}.${manifest.name}-`)) {
        console.log(`既存を削除: ${name}`);
        platform.removePath(path.join(extensionsRoot, name));
    }
    const destination = path.join(extensionsRoot, `${manifest.publisher}.${manifest.name}-${manifest.version}`);
    const kind = platform.createDirectoryLink(source, destination);
    console.log(`リンクを作成${kind === 'junction' ? '（ジャンクション）' : ''}: ${destination} -> ${source}`);
}

/**
 * VSIX を作り、エディタの CLI でインストールする。npx が無い・vsce やインストールが失敗した場合は例外を投げる。
 */
async function installByVsix(source, manifest, editor) {
    if (!platform.findExecutable('npx')) {
        throw new Error('npx が見つかりません。Node.js をインストールするか、--link を付けて実行してください。');
    }
    const cli = platform.findEditorCli(editor);
    const workFolder = fs.mkdtempSync(path.join(os.tmpdir(), 'ai-tools-manager-'));
    try {
        const tool = { name: manifest.name, version: manifest.version, folderPath: source };
        const vsixPath = await buildVsix(tool, workFolder, consoleLog);
        // 同じバージョンでも中身を入れ直せるように --force を付ける
        const code = platform.runCommand(cli, ['--install-extension', vsixPath, '--force']);
        if (code !== 0) throw new Error(`インストールに失敗しました（終了コード ${code}）`);
    } finally {
        fs.rmSync(workFolder, { recursive: true, force: true });
    }
}

/**
 * 引数に従って拡張をインストールする。
 */
async function main(argv) {
    const options = parseOptions(argv);
    const source = path.join(REPOSITORY_ROOT, 'vscode-extensions', options.name);
    if (!fs.existsSync(source)) {
        throw new Error(`拡張が見つかりません: ${source}`);
    }
    const manifest = platform.readJsonFile(path.join(source, 'package.json'));

    if (options.link) {
        installByLink(source, manifest, options.extensionsRoot);
    } else {
        await installByVsix(source, manifest, options.editor);
    }

    console.log('');
    console.log(`インストールしました: ${manifest.publisher}.${manifest.name} v${manifest.version}`);
    console.log("エディタで 'Developer: Reload Window' を実行すると有効になります。");
}

if (require.main === module) {
    main(process.argv.slice(2)).catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}

module.exports = { parseOptions, findInstalledFolders, installByLink };
