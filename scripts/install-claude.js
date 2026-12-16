#!/usr/bin/env node
/**
 * claude/ 配下のスキル・エージェント・ルール・スクリプトを ~/.claude へコピーする。
 * 内容が異なる既存ファイルは ~/.claude/backups/ai-tools-<日時>/ へ退避してから上書きする。
 *
 * 使い方:
 *   node scripts/install-claude.js
 *   node scripts/install-claude.js --overwrite-settings
 *
 * オプション:
 *   --overwrite-settings   既存の settings.json もテンプレートで置き換える。指定しなければ、無い場合だけ作成する
 *   --target <パス>        配置先。既定は <ホーム>/.claude（動作確認用）
 *
 * 終了コード: 0 成功 / 1 失敗
 */
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');

const SOURCE_ROOT = path.resolve(__dirname, '..', 'claude');
const SETTINGS_TEMPLATE = 'settings.template.json';
/** 配置しないファイル名（どの階層にあっても除く） */
const EXCLUDED_NAMES = new Set([SETTINGS_TEMPLATE, 'README.md']);
const HOME_PLACEHOLDER = '{{HOME}}';

/**
 * 日時を yyyyMMdd-HHmmss にする（退避フォルダ名に使う）。
 */
function formatTimestamp(date) {
    const pad = value => String(value).padStart(2, '0');
    return `${date.getFullYear()}${pad(date.getMonth() + 1)}${pad(date.getDate())}`
        + `-${pad(date.getHours())}${pad(date.getMinutes())}${pad(date.getSeconds())}`;
}

/**
 * フォルダ配下のファイルを、フォルダからの相対パスで再帰的に列挙する。各フォルダのファイルを先に、名前順で返す。
 */
function listFiles(root, relative = '') {
    const entries = fs.readdirSync(path.join(root, relative), { withFileTypes: true })
        .sort((a, b) => a.name.localeCompare(b.name, 'en', { sensitivity: 'accent' }));
    const files = entries.filter(entry => entry.isFile()).map(entry => path.join(relative, entry.name));
    for (const entry of entries.filter(item => item.isDirectory())) {
        files.push(...listFiles(root, path.join(relative, entry.name)));
    }
    return files;
}

/**
 * 配置するファイルの相対パスを返す。テンプレートと README は除く。
 */
function listInstallFiles(sourceRoot) {
    return listFiles(sourceRoot).filter(relative => !EXCLUDED_NAMES.has(path.basename(relative)));
}

/**
 * settings.template.json の {{HOME}} をホームフォルダ（区切りは / ）に置き換えた内容を返す。
 */
function renderSettings(template, homeDirectory) {
    return template.split(HOME_PLACEHOLDER).join(homeDirectory.replace(/\\/g, '/'));
}

/**
 * ファイル内容の SHA-256 を返す。
 */
function hashOf(content) {
    return crypto.createHash('sha256').update(content).digest('hex');
}

/**
 * 1ファイルを配置する。内容が同じなら何もせず、違う場合は退避してから上書きする。
 * @param {Buffer} content 書き込む内容
 * @param {string} relative 配置先からの相対パス
 * @param {{target: string, backup: string}} folders 配置先と退避先
 * @returns {boolean} 書き込んだら true
 */
function installContent(content, relative, folders) {
    const destination = path.join(folders.target, relative);
    if (fs.existsSync(destination)) {
        const existing = fs.readFileSync(destination);
        if (hashOf(existing) === hashOf(content)) return false;
        const saved = path.join(folders.backup, relative);
        fs.mkdirSync(path.dirname(saved), { recursive: true });
        fs.writeFileSync(saved, existing);
    }
    fs.mkdirSync(path.dirname(destination), { recursive: true });
    fs.writeFileSync(destination, content);
    console.log(`installed: ${relative}`);
    return true;
}

/**
 * claude/ の内容と settings.json を配置先へ入れる。
 * @param {{sourceRoot: string, target: string, homeDirectory: string, overwriteSettings: boolean, now: Date}} options
 * @returns {{installed: string[], backup: string|null}} 書き込んだファイルと、退避した場合の退避先
 */
function installClaude(options) {
    const folders = {
        target: options.target,
        backup: path.join(options.target, 'backups', `ai-tools-${formatTimestamp(options.now)}`),
    };
    const installed = [];
    for (const relative of listInstallFiles(options.sourceRoot)) {
        if (installContent(fs.readFileSync(path.join(options.sourceRoot, relative)), relative, folders)) {
            installed.push(relative);
        }
    }

    const settingsPath = path.join(options.target, 'settings.json');
    if (options.overwriteSettings || !fs.existsSync(settingsPath)) {
        const template = fs.readFileSync(path.join(options.sourceRoot, SETTINGS_TEMPLATE), 'utf8').replace(/^\uFEFF/, '');
        const content = Buffer.from(renderSettings(template, options.homeDirectory), 'utf8');
        if (installContent(content, 'settings.json', folders)) installed.push('settings.json');
    }
    return { installed, backup: fs.existsSync(folders.backup) ? folders.backup : null };
}

/**
 * 引数に従って配置する。
 */
function main(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            'overwrite-settings': { type: 'boolean', default: false },
            target: { type: 'string' },
        },
    });
    const homeDirectory = os.homedir();
    const result = installClaude({
        sourceRoot: SOURCE_ROOT,
        target: values.target ? path.resolve(values.target) : path.join(homeDirectory, '.claude'),
        homeDirectory,
        overwriteSettings: values['overwrite-settings'],
        now: new Date(),
    });
    if (result.backup) console.log(`backup: ${result.backup}`);
}

if (require.main === module) {
    try {
        main(process.argv.slice(2));
    } catch (error) {
        console.error(error.message);
        process.exitCode = 1;
    }
}

module.exports = { formatTimestamp, listInstallFiles, renderSettings, installClaude };
