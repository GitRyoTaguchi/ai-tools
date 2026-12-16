const assert = require('node:assert/strict');
const fs = require('fs');
const path = require('path');
const test = require('node:test');
const { formatTimestamp, installClaude, listInstallFiles, renderSettings } = require('../scripts/install-claude');
const { findInstalledFolders } = require('../scripts/install-extension');
const { REPOSITORY_ROOT, createTempFolder, writeFile, runScript } = require('./helpers');

const NOW = new Date(2026, 0, 2, 3, 4, 5);

/**
 * install-claude の配置元に見立てたフォルダを作る。
 */
function createSource(folder) {
    const source = path.join(folder, 'claude');
    writeFile(path.join(source, 'CLAUDE.md'), 'rules');
    writeFile(path.join(source, 'README.md'), 'readme');
    writeFile(path.join(source, 'skills', 'review', 'SKILL.md'), 'skill');
    writeFile(path.join(source, 'skills', 'review', 'README.md'), 'readme');
    writeFile(path.join(source, 'settings.template.json'), '{"command": "node \\"{{HOME}}/.claude/notify.js\\""}');
    return source;
}

test('日時は yyyyMMdd-HHmmss にする', () => {
    assert.equal(formatTimestamp(NOW), '20260102-030405');
});

test('settings.json の {{HOME}} は / 区切りのホームに置き換える', () => {
    assert.equal(renderSettings('"{{HOME}}/a" "{{HOME}}"', 'C:\\Users\\me'), '"C:/Users/me/a" "C:/Users/me"');
});

test('README とテンプレートは配置しない', context => {
    const source = createSource(createTempFolder(context));
    assert.deepEqual(listInstallFiles(source), ['CLAUDE.md', path.join('skills', 'review', 'SKILL.md')]);
});

test('内容が違うファイルだけ退避してから上書きし、settings.json は無いときだけ作る', context => {
    const folder = createTempFolder(context);
    const source = createSource(folder);
    const target = path.join(folder, 'home', '.claude');
    writeFile(path.join(target, 'CLAUDE.md'), 'old rules');
    writeFile(path.join(target, 'skills', 'review', 'SKILL.md'), 'skill');
    const options = { sourceRoot: source, target, homeDirectory: path.join(folder, 'home'), overwriteSettings: false, now: NOW };

    const first = installClaude(options);
    assert.deepEqual(first.installed, ['CLAUDE.md', 'settings.json']);
    assert.equal(fs.readFileSync(path.join(first.backup, 'CLAUDE.md'), 'utf8'), 'old rules');
    assert.equal(fs.readFileSync(path.join(target, 'CLAUDE.md'), 'utf8'), 'rules');
    const home = path.join(folder, 'home').replace(/\\/g, '/');
    assert.equal(fs.readFileSync(path.join(target, 'settings.json'), 'utf8'), `{"command": "node \\"${home}/.claude/notify.js\\""}`);

    writeFile(path.join(target, 'settings.json'), '{"mine": true}');
    const second = installClaude({ ...options, now: new Date(2026, 0, 2, 3, 4, 6) });
    assert.deepEqual(second.installed, []);
    assert.equal(second.backup, null);
    assert.equal(fs.readFileSync(path.join(target, 'settings.json'), 'utf8'), '{"mine": true}');

    const third = installClaude({ ...options, overwriteSettings: true, now: new Date(2026, 0, 2, 3, 4, 7) });
    assert.deepEqual(third.installed, ['settings.json']);
    assert.equal(fs.readFileSync(path.join(third.backup, 'settings.json'), 'utf8'), '{"mine": true}');
});

test('install-claude.js は --target に配置する', context => {
    const target = path.join(createTempFolder(context), '.claude');
    const result = runScript('scripts/install-claude.js', ['--target', target]);
    assert.equal(result.code, 0, result.stderr);
    assert.ok(fs.existsSync(path.join(target, 'statusline.js')));
    assert.ok(fs.existsSync(path.join(target, 'skills', 'review', 'scripts', 'resolve-code-rules.js')));
    assert.equal(fs.existsSync(path.join(target, 'README.md')), false);
    const settings = JSON.parse(fs.readFileSync(path.join(target, 'settings.json'), 'utf8'));
    assert.match(settings.statusLine.command, /^node ".+\/\.claude\/statusline\.js"$/);
});

test('同じ拡張のフォルダを大文字小文字を区別せずに探す', context => {
    const root = createTempFolder(context);
    fs.mkdirSync(path.join(root, 'Publisher.Tool-0.1.0'));
    fs.mkdirSync(path.join(root, 'publisher.tool-other-0.1.0'));
    fs.mkdirSync(path.join(root, 'publisher.toolbox-0.1.0'));
    writeFile(path.join(root, 'publisher.tool-file'), '');
    assert.deepEqual(findInstalledFolders(root, 'publisher.tool-').sort(), ['Publisher.Tool-0.1.0', 'publisher.tool-other-0.1.0']);
    assert.deepEqual(findInstalledFolders(path.join(root, 'missing'), 'a-'), []);
});

test('--link で張ったリンクを張り直し、アンインストールでリンクだけを外す', context => {
    const extensionsRoot = createTempFolder(context);
    const manifest = JSON.parse(fs.readFileSync(path.join(REPOSITORY_ROOT, 'vscode-extensions', 'claude-config-viewer', 'package.json'), 'utf8'));
    const folderName = `${manifest.publisher}.${manifest.name}-${manifest.version}`;
    fs.mkdirSync(path.join(extensionsRoot, `${manifest.publisher}.${manifest.name}-0.0.1`));
    const args = ['--name', 'claude-config-viewer', '--extensions-dir', extensionsRoot];

    const installed = runScript('scripts/install-extension.js', [...args, '--link']);
    assert.equal(installed.code, 0, installed.stderr);
    assert.deepEqual(fs.readdirSync(extensionsRoot), [folderName]);
    assert.ok(fs.existsSync(path.join(extensionsRoot, folderName, 'package.json')));

    const uninstalled = runScript('scripts/uninstall-extension.js', args);
    assert.equal(uninstalled.code, 0, uninstalled.stderr);
    assert.deepEqual(fs.readdirSync(extensionsRoot), []);
    assert.ok(fs.existsSync(path.join(REPOSITORY_ROOT, 'vscode-extensions', 'claude-config-viewer', 'package.json')));

    const again = runScript('scripts/uninstall-extension.js', args);
    assert.equal(again.code, 0);
    assert.match(again.stdout, /インストールされていません/);
});

test('引数の誤りは終了コード 1', () => {
    assert.equal(runScript('scripts/install-extension.js', ['--editor', 'notepad']).code, 1);
    assert.equal(runScript('scripts/install-extension.js', ['--name', 'no-such-extension', '--link']).code, 1);
    assert.equal(runScript('scripts/uninstall-extension.js', ['--unknown']).code, 1);
    assert.equal(runScript('scripts/install-claude.js', ['--unknown']).code, 1);
});
