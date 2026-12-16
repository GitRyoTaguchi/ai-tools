#!/usr/bin/env node
/**
 * シンボリックリンクまたは手作業のコピーで入れた拡張を、拡張ディレクトリから削除する。
 *
 * VSIX で入れた拡張は、AI Tools のツール管理ビューか VSCode の拡張ビューからアンインストールする。
 * このスクリプトは --link で入れた拡張や、publisher が local だった頃にコピーで入れた旧拡張の片付けに使う。
 * リンクはリンクだけを外し、リポジトリ側のフォルダは消さない。
 *
 * 使い方:
 *   node scripts/uninstall-extension.js
 *   node scripts/uninstall-extension.js --publisher local
 *   node scripts/uninstall-extension.js --editor cursor
 *
 * オプション:
 *   --name <フォルダ名>        vscode-extensions/ 配下のフォルダ名。既定は claude-config-viewer
 *   --publisher <publisher>    削除する拡張の publisher。省略時は package.json の値。旧拡張を消すときは local
 *   --editor <エディタ>        vscode / cursor / windsurf。既定は vscode
 *   --extensions-dir <パス>    拡張ディレクトリ。既定は <ホーム>/.vscode/extensions など（動作確認用）
 *
 * 終了コード: 0 成功（インストールされていない場合も含む） / 1 失敗
 */
const path = require('path');
const { parseArgs } = require('util');
const platform = require('./lib/platform');
const { findInstalledFolders } = require('./install-extension');

const DEFAULT_NAME = 'claude-config-viewer';
const REPOSITORY_ROOT = path.resolve(__dirname, '..');

/**
 * コマンドライン引数を読む。不正なら例外を投げる。
 */
function parseOptions(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            name: { type: 'string', default: DEFAULT_NAME },
            publisher: { type: 'string' },
            editor: { type: 'string', default: 'vscode' },
            'extensions-dir': { type: 'string' },
        },
    });
    platform.assertEditor(values.editor);
    return {
        name: values.name,
        publisher: values.publisher,
        extensionsRoot: values['extensions-dir'] || platform.getExtensionsRoot(values.editor),
    };
}

/**
 * 引数に従って拡張のフォルダ（またはリンク）を削除する。
 */
function main(argv) {
    const options = parseOptions(argv);
    const manifest = platform.readJsonFile(path.join(REPOSITORY_ROOT, 'vscode-extensions', options.name, 'package.json'));
    const publisher = options.publisher || manifest.publisher;

    const targets = findInstalledFolders(options.extensionsRoot, `${publisher}.${manifest.name}-`);
    if (targets.length === 0) {
        console.log(`インストールされていません: ${publisher}.${manifest.name}`);
        return;
    }
    for (const name of targets) {
        platform.removePath(path.join(options.extensionsRoot, name));
        console.log(`削除: ${name}`);
    }
    console.log("エディタで 'Developer: Reload Window' を実行してください。");
}

if (require.main === module) {
    try {
        main(process.argv.slice(2));
    } catch (error) {
        console.error(error.message);
        process.exitCode = 1;
    }
}

module.exports = { parseOptions, main };
