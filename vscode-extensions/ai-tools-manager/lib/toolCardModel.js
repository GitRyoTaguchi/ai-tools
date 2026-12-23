/**
 * status.evaluateAll の結果を、ツール管理ビューのカードに出すデータに変える。
 * VSCode の API には依存しない（テストで直接呼ぶため）。状態の値は status.State と同じ文字列を使う。
 */

/** 状態ごとの表示。kind は Webview 側の色分けに使う */
const STATE_PRESENTATION = Object.freeze({
    notInstalled: { label: '未インストール', kind: 'muted' },
    upToDate: { label: '最新', kind: 'ok' },
    updateAvailable: { label: '更新あり', kind: 'info' },
    orphaned: { label: 'リポジトリに無い', kind: 'warning' },
});

/** カードの「…」メニューに出す操作。順番どおりに並べる */
const MENU_ACTIONS = Object.freeze([
    { action: 'moveView', label: 'ビューの場所を変える…', description: 'サイドバー・パネル・アクティビティバーの新しいアイコンなどへ移す' },
    { action: 'uninstall', label: 'アンインストール' },
    { action: 'openReadme', label: 'README を開く' },
    { action: 'openFolder', label: 'リポジトリのフォルダを開く' },
    { action: 'showInExtensions', label: 'VSCode の拡張ページを開く' },
]);

/**
 * ビューの when 句のうち、設定（config.*）で決まる部分を評価する。
 * 「&&」だけでつながった単純な形のときだけ評価し、それ以外の条件は分からないものとして残す。
 * @param {string|null} when ビューの when 句
 * @param {(key: string) => unknown} getConfig 設定値を返す関数
 * @returns {{offSetting: string|null, hasOtherConditions: boolean}} offSetting はオフになっている設定キー
 */
function evaluateViewWhen(when, getConfig) {
    if (!when || !when.trim()) return { offSetting: null, hasOtherConditions: false };
    // || や括弧があると部分ごとに判定できないので、設定も含めて「分からない条件」とする
    if (/\|\||[()]/.test(when)) return { offSetting: null, hasOtherConditions: true };

    let hasOtherConditions = false;
    for (const term of when.split('&&').map(part => part.trim())) {
        const match = /^config\.([\w.-]+)$/.exec(term);
        if (!match) {
            hasOtherConditions = true;
            continue;
        }
        if (!getConfig(match[1])) return { offSetting: match[1], hasOtherConditions };
    }
    return { offSetting: null, hasOtherConditions };
}

/**
 * カードを押したときにビューへ移動できるかと、できないときの理由を返す。
 * @param {object} entry status.evaluateAll の要素
 * @param {boolean} isSelf マネージャー自身か
 * @param {(key: string) => unknown} getConfig 設定値を返す関数
 * @returns {{available: boolean, reason: string|null, note: string|null}}
 */
function resolveFocus(entry, isSelf, getConfig) {
    const unavailable = reason => ({ available: false, reason, note: null });
    if (isSelf) return unavailable('このビューです');
    if (entry.pending === 'uninstall') return unavailable('再読み込みするとアンインストールされます');
    if (!entry.installedVersion) return unavailable('インストールされていません');
    if (entry.pending === 'install' && !entry.viewId) return unavailable('再読み込みすると開けます');
    if (!entry.viewId) return unavailable('この拡張にはビューがありません');
    if (!entry.enabled) return unavailable('無効になっています');

    const condition = evaluateViewWhen(entry.viewWhen, getConfig);
    if (condition.offSetting) {
        return unavailable(condition.offSetting === entry.enabledSetting
            ? '無効になっています'
            : `設定 ${condition.offSetting} がオフのため、ビューが表示されていません`);
    }
    return {
        available: true,
        reason: null,
        note: condition.hasOtherConditions ? 'ビューに表示条件があります。条件を満たさないときは開きません' : null,
    };
}

/**
 * 表示名の頭文字を返す。アイコンが無いときに出す。
 */
function getInitial(displayName) {
    const first = Array.from(String(displayName || '?').trim())[0];
    return first ? first.toUpperCase() : '?';
}

/**
 * バージョンの表示を作る。
 */
function buildVersionText(entry) {
    if (entry.pending === 'install') return `v${entry.version}（再読み込みで反映）`;
    if (entry.pending === 'uninstall') return `v${entry.installedVersion}（再読み込みで削除）`;
    if (entry.state === 'notInstalled') return `v${entry.version}`;
    if (entry.state === 'updateAvailable') return `v${entry.installedVersion} → v${entry.version}`;
    return `v${entry.installedVersion}`;
}

/**
 * 1 枚のカードのデータを作る。
 * @param {object} entry status.evaluateAll の要素
 * @param {{selfId: string, getConfig: (key: string) => unknown}} options selfId はマネージャー自身の拡張 ID（小文字）
 */
function buildCard(entry, options) {
    const isSelf = entry.id.toLowerCase() === options.selfId;
    const installed = Boolean(entry.installedVersion) && entry.pending !== 'uninstall';
    const presentation = entry.pending
        ? { label: '再読み込み待ち', kind: 'info' }
        : STATE_PRESENTATION[entry.state] || { label: entry.state, kind: 'muted' };

    let primaryAction = null;
    if (!entry.pending && entry.state === 'notInstalled') primaryAction = 'install';
    if (!entry.pending && entry.state === 'updateAvailable') primaryAction = 'update';

    const canUninstall = installed && !entry.pending && !isSelf;
    const focus = resolveFocus(entry, isSelf, options.getConfig);
    // 開けないビュー（無効・未インストールなど）は移しても見えないため、ドラッグとメニューには出さない
    const canMoveView = focus.available;
    const menuActions = MENU_ACTIONS.filter(item => {
        switch (item.action) {
            case 'moveView': return canMoveView;
            case 'uninstall': return canUninstall;
            case 'openReadme':
            case 'openFolder': return Boolean(entry.folderPath);
            case 'showInExtensions': return installed;
            default: return false;
        }
    }).map(item => item.action);

    return {
        id: entry.id,
        displayName: entry.displayName,
        description: entry.description || '',
        category: entry.category || '',
        initial: getInitial(entry.displayName),
        hasIcon: Boolean(entry.iconPath),
        versionText: buildVersionText(entry),
        stateLabel: presentation.label,
        stateKind: presentation.kind,
        isSelf,
        enabled: entry.enabled,
        canToggle: installed && Boolean(entry.enabledSetting),
        canMoveView,
        primaryAction,
        menuActions,
        focus,
    };
}

/**
 * 全カードを、カテゴリが最初に出てきた順にまとめる（並び順は evaluateAll の順を保つ）。
 * @param {object[]} entries status.evaluateAll の結果
 * @param {{selfId: string, getConfig: (key: string) => unknown}} options
 * @returns {{name: string, cards: object[]}[]}
 */
function buildCardGroups(entries, options) {
    const groups = new Map();
    for (const entry of entries) {
        const card = buildCard(entry, options);
        const name = card.category || 'その他';
        if (!groups.has(name)) groups.set(name, []);
        groups.get(name).push(card);
    }
    return Array.from(groups, ([name, cards]) => ({ name, cards }));
}

module.exports = { MENU_ACTIONS, evaluateViewWhen, resolveFocus, getInitial, buildCard, buildCardGroups };
