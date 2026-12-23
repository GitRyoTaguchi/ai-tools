const assert = require('node:assert/strict');
const path = require('path');
const test = require('node:test');
const catalog = require('../vscode-extensions/ai-tools-manager/lib/catalog');
const cards = require('../vscode-extensions/ai-tools-manager/lib/toolCardModel');
const { createTempFolder, writeFile } = require('./helpers');

const SELF_ID = 'gitryotaguchi.ai-tools-manager';

/** テスト用の行（status.evaluateAll の要素）を作る */
function makeEntry(overrides) {
    return {
        id: 'gitryotaguchi.sample-tool',
        name: 'sample-tool',
        displayName: 'Sample Tool',
        description: '説明',
        version: '0.2.0',
        folderPath: path.join('repo', 'vscode-extensions', 'sample-tool'),
        category: 'Sample',
        order: 10,
        enabledSetting: 'aiTools.tools.sampleTool.enabled',
        iconPath: path.join('repo', 'vscode-extensions', 'sample-tool', 'media', 'icon.svg'),
        viewId: 'sampleTool.view',
        viewWhen: 'config.aiTools.tools.sampleTool.enabled',
        state: 'upToDate',
        installedVersion: '0.2.0',
        enabled: true,
        pending: null,
        ...overrides,
    };
}

/** 設定値を返す関数を作る */
function configOf(values) {
    return key => values[key];
}

const ENABLED = configOf({ 'aiTools.tools.sampleTool.enabled': true });

test('when 句の設定部分を評価し、それ以外の条件は分からないものとして残す', () => {
    const config = configOf({ 'a.enabled': true, 'b.enabled': false });
    assert.deepEqual(cards.evaluateViewWhen(null, config), { offSetting: null, hasOtherConditions: false });
    assert.deepEqual(cards.evaluateViewWhen('config.a.enabled', config), { offSetting: null, hasOtherConditions: false });
    assert.deepEqual(cards.evaluateViewWhen('config.a.enabled && config.b.enabled', config), { offSetting: 'b.enabled', hasOtherConditions: false });
    assert.deepEqual(cards.evaluateViewWhen('config.a.enabled && unity.hasProject', config), { offSetting: null, hasOtherConditions: true });
    assert.deepEqual(cards.evaluateViewWhen('config.b.enabled || other', config), { offSetting: null, hasOtherConditions: true });
});

test('ビューへ移動できない理由を状態ごとに返す', () => {
    const reasonOf = (overrides, config = ENABLED, isSelf = false) => cards.resolveFocus(makeEntry(overrides), isSelf, config);
    assert.deepEqual(reasonOf({}), { available: true, reason: null, note: null });
    assert.equal(reasonOf({}, ENABLED, true).reason, 'このビューです');
    assert.equal(reasonOf({ state: 'notInstalled', installedVersion: null }).reason, 'インストールされていません');
    assert.equal(reasonOf({ pending: 'uninstall' }).reason, '再読み込みするとアンインストールされます');
    assert.equal(reasonOf({ viewId: null }).reason, 'この拡張にはビューがありません');
    assert.equal(reasonOf({ enabled: false }).reason, '無効になっています');
    assert.match(reasonOf({ viewWhen: 'config.other.flag' }).reason, /other\.flag がオフ/);

    const conditional = reasonOf({ viewWhen: 'config.aiTools.tools.sampleTool.enabled && unityAssetUsages.hasUnityProject' });
    assert.equal(conditional.available, true);
    assert.match(conditional.note, /表示条件/);
});

test('状態に応じてカードのボタンとメニューを出し分ける', () => {
    const options = { selfId: SELF_ID, getConfig: ENABLED };

    const notInstalled = cards.buildCard(makeEntry({ state: 'notInstalled', installedVersion: null }), options);
    assert.equal(notInstalled.primaryAction, 'install');
    assert.equal(notInstalled.canToggle, false);
    assert.deepEqual(notInstalled.menuActions, ['openReadme', 'openFolder']);
    assert.equal(notInstalled.canMoveView, false);
    assert.equal(notInstalled.versionText, 'v0.2.0');

    const update = cards.buildCard(makeEntry({ state: 'updateAvailable', installedVersion: '0.1.0' }), options);
    assert.equal(update.primaryAction, 'update');
    assert.equal(update.versionText, 'v0.1.0 → v0.2.0');
    assert.equal(update.stateKind, 'info');
    assert.deepEqual(update.menuActions, ['moveView', 'uninstall', 'openReadme', 'openFolder', 'showInExtensions']);

    const upToDate = cards.buildCard(makeEntry({}), options);
    assert.equal(upToDate.primaryAction, null);
    assert.equal(upToDate.canToggle, true);
    assert.equal(upToDate.stateLabel, '最新');
    assert.equal(upToDate.canMoveView, true);
    assert.equal(cards.buildCard(makeEntry({ viewId: null }), options).canMoveView, false);
    const disabled = cards.buildCard(makeEntry({ enabled: false }), options);
    assert.equal(disabled.canMoveView, false);
    assert.equal(disabled.menuActions.includes('moveView'), false);

    const pending = cards.buildCard(makeEntry({ state: 'updateAvailable', installedVersion: '0.1.0', pending: 'install' }), options);
    assert.equal(pending.primaryAction, null);
    assert.equal(pending.stateLabel, '再読み込み待ち');
    assert.equal(pending.menuActions.includes('uninstall'), false);

    const orphan = cards.buildCard(makeEntry({ state: 'orphaned', version: null, folderPath: null }), options);
    assert.equal(orphan.stateKind, 'warning');
    assert.deepEqual(orphan.menuActions, ['moveView', 'uninstall', 'showInExtensions']);
});

test('マネージャー自身はアンインストールとビューの移動を出さない', () => {
    const self = cards.buildCard(makeEntry({ id: 'GitRyoTaguchi.ai-tools-manager', enabledSetting: null, viewWhen: null }), { selfId: SELF_ID, getConfig: ENABLED });
    assert.equal(self.isSelf, true);
    assert.equal(self.canToggle, false);
    assert.equal(self.focus.available, false);
    assert.equal(self.menuActions.includes('uninstall'), false);
    assert.equal(self.menuActions.includes('moveView'), false);
    assert.equal(self.canMoveView, false);
});

test('カテゴリが最初に出てきた順にまとめ、行の順番は保つ', () => {
    const groups = cards.buildCardGroups([
        makeEntry({ id: 'p.a', displayName: 'A', category: 'マネージャー' }),
        makeEntry({ id: 'p.b', displayName: 'B', category: 'Claude' }),
        makeEntry({ id: 'p.c', displayName: 'C', category: 'マネージャー' }),
        makeEntry({ id: 'p.d', displayName: 'D', category: '' }),
    ], { selfId: SELF_ID, getConfig: ENABLED });
    assert.deepEqual(groups.map(group => [group.name, group.cards.map(card => card.displayName)]), [
        ['マネージャー', ['A', 'C']],
        ['Claude', ['B']],
        ['その他', ['D']],
    ]);
});

test('アイコンが無いときの頭文字', () => {
    assert.equal(cards.getInitial('claude config'), 'C');
    assert.equal(cards.getInitial('日本語ツール'), '日');
    assert.equal(cards.getInitial(''), '?');
    assert.equal(cards.buildCard(makeEntry({ iconPath: null }), { selfId: SELF_ID, getConfig: ENABLED }).hasIcon, false);
});

test('package.json からアイコンと開くビューを読む', context => {
    const folder = createTempFolder(context);
    writeFile(path.join(folder, 'media', 'icon.svg'), '<svg/>');
    writeFile(path.join(folder, 'media', 'custom.png'), '');
    const views = { aiTools: [{ id: 'tool.first', when: 'config.x' }, { id: 'tool.second' }], explorer: [{ id: 'tool.third' }] };

    assert.deepEqual(catalog.readPresentation(folder, { contributes: { views } }), {
        iconPath: path.join(folder, 'media', 'icon.svg'),
        viewId: 'tool.first',
        viewWhen: 'config.x',
    });
    assert.deepEqual(catalog.readPresentation(folder, { aiTools: { icon: 'media/custom.png', focusView: 'tool.third' }, contributes: { views } }), {
        iconPath: path.join(folder, 'media', 'custom.png'),
        viewId: 'tool.third',
        viewWhen: null,
    });
    assert.deepEqual(catalog.readPresentation(folder, { aiTools: { icon: 'missing.svg', focusView: 'no.such.view' } }), {
        iconPath: null,
        viewId: null,
        viewWhen: null,
    });
});

test('リポジトリの拡張はすべてカード用のアイコンとビューを持つ', () => {
    const repository = path.resolve(__dirname, '..');
    const tools = catalog.scanTools(repository);
    assert.ok(tools.length >= 4);
    for (const tool of tools) {
        assert.ok(tool.iconPath, `${tool.id} のアイコンが無い`);
        assert.ok(tool.viewId, `${tool.id} のビューが無い`);
    }
});
