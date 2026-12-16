const assert = require('node:assert/strict');
const fs = require('fs');
const path = require('path');
const test = require('node:test');
const platform = require('../scripts/lib/platform');
const { createTempFolder, writeFile } = require('./helpers');

test('拡張ディレクトリはホーム直下のエディタごとのフォルダ', () => {
    const home = path.join(path.sep, 'home', 'user');
    assert.equal(platform.getExtensionsRoot('vscode', home), path.join(home, '.vscode', 'extensions'));
    assert.equal(platform.getExtensionsRoot('cursor', home), path.join(home, '.cursor', 'extensions'));
    assert.equal(platform.getExtensionsRoot('windsurf', home), path.join(home, '.windsurf', 'extensions'));
});

test('対応していないエディタは例外になる', () => {
    assert.throws(() => platform.getExtensionsRoot('notepad'), /vscode \/ cursor \/ windsurf/);
});

test('VSCode の CLI は既定のインストール先を PATH より先に探す', () => {
    const candidates = platform.getEditorCliCandidates('vscode', { LOCALAPPDATA: 'C:\\Local', ProgramFiles: 'C:\\Program Files' });
    assert.equal(candidates[candidates.length - 1], 'code');
    if (platform.IS_WINDOWS) {
        assert.ok(candidates[0].endsWith(path.join('Microsoft VS Code', 'bin', 'code.cmd')));
    } else if (platform.IS_MAC) {
        assert.equal(candidates[0], '/Applications/Visual Studio Code.app/Contents/Resources/app/bin/code');
    }
    assert.deepEqual(platform.getEditorCliCandidates('cursor', {}), ['cursor']);
});

test('PATH から実行ファイルを探す（Windows では PATHEXT を補う）', context => {
    const folder = createTempFolder(context);
    const fileName = platform.IS_WINDOWS ? 'fake-tool.cmd' : 'fake-tool';
    const toolPath = path.join(folder, fileName);
    writeFile(toolPath, platform.IS_WINDOWS ? '@echo off\r\n' : '#!/bin/sh\n');
    fs.chmodSync(toolPath, 0o755);

    const environment = { PATH: folder, PATHEXT: '.EXE;.CMD' };
    // Windows は大文字小文字を区別しないので、PATHEXT の表記のまま返ってもよい
    assert.equal(platform.findExecutable('fake-tool', environment).toLowerCase(), toolPath.toLowerCase());
    assert.equal(platform.findExecutable('missing-tool', environment), null);
});

test('リンクを外してもリンク先の中身は残る', context => {
    const folder = createTempFolder(context);
    const target = path.join(folder, 'source');
    writeFile(path.join(target, 'package.json'), '{}');
    const link = path.join(folder, 'link');

    const kind = platform.createDirectoryLink(target, link);
    assert.ok(kind === 'symlink' || kind === 'junction');
    assert.ok(fs.existsSync(path.join(link, 'package.json')));

    platform.removePath(link);
    assert.equal(fs.existsSync(link), false);
    assert.ok(fs.existsSync(path.join(target, 'package.json')));
});

test('removePath は無いパスでは何もせず、フォルダは中身ごと消す', context => {
    const folder = createTempFolder(context);
    platform.removePath(path.join(folder, 'missing'));
    const copied = path.join(folder, 'copied');
    writeFile(path.join(copied, 'a', 'b.txt'), 'x');
    platform.removePath(copied);
    assert.equal(fs.existsSync(copied), false);
});

test('runCommand は終了コードを返す', () => {
    assert.equal(platform.runCommand(process.execPath, ['-e', 'process.exit(3)']), 3);
    assert.equal(platform.runCommand(process.execPath, ['-e', '']), 0);
});

test('readJsonFile は BOM 付きの JSON も読める', context => {
    const filePath = path.join(createTempFolder(context), 'package.json');
    writeFile(filePath, '\uFEFF{"name":"日本語"}');
    assert.deepEqual(platform.readJsonFile(filePath), { name: '日本語' });
});
