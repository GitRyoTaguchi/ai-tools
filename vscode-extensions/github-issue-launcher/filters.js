const vscode = require('vscode');

/**
 * 一覧のフィルタ。ワークスペース単位で workspaceState に保存する。
 */

const STATE_KEY = 'githubIssueLauncher.filter';

const DEFAULT_FILTER = {
    state: 'open',
    assignee: 'all',
    pullRequestScope: 'all',
    includeDraft: true,
    labels: [],
    text: '',
};

const STATE_LABELS = { open: 'Open', closed: 'Closed', all: 'すべて' };
const ASSIGNEE_LABELS = { all: '全員', me: '自分', none: '未割り当て' };
const SCOPE_LABELS = { all: 'すべて', mine: '自分の PR', reviewRequested: 'レビュー依頼されたもの' };

/** 保存済みのフィルタを返す。未保存の項目は既定値で埋める */
function loadFilter(context) {
    return Object.assign({}, DEFAULT_FILTER, context.workspaceState.get(STATE_KEY, {}));
}

/** フィルタを保存する */
function saveFilter(context, filter) {
    return context.workspaceState.update(STATE_KEY, filter);
}

/** ツリーの見出しに出す、既定から変えているフィルタの要約。既定のままなら空文字 */
function describeFilter(filter) {
    const parts = [];
    if (filter.state !== DEFAULT_FILTER.state) parts.push(STATE_LABELS[filter.state]);
    if (filter.assignee !== 'all') parts.push(`担当: ${ASSIGNEE_LABELS[filter.assignee]}`);
    if (filter.pullRequestScope !== 'all') parts.push(SCOPE_LABELS[filter.pullRequestScope]);
    if (!filter.includeDraft) parts.push('Draft 除外');
    if (filter.labels.length > 0) parts.push(`ラベル: ${filter.labels.join(', ')}`);
    if (filter.text) parts.push(`"${filter.text}"`);
    return parts.join(' · ');
}

/** 選択肢の中から 1 つ選ばせる。キャンセル時は undefined */
async function pickOption(labels, current, placeHolder) {
    const items = Object.entries(labels).map(([value, label]) => ({
        label,
        description: value === current ? '選択中' : '',
        value,
    }));
    const picked = await vscode.window.showQuickPick(items, { placeHolder });
    return picked && picked.value;
}

/**
 * フィルタ編集の QuickPick を出す。項目を選ぶたびに保存し、閉じるまで繰り返す。
 * @param {() => void} onChanged 変更のたびに呼ぶ（一覧の再読み込み用）
 */
async function editFilter(context, onChanged) {
    for (;;) {
        const filter = loadFilter(context);
        const items = [
            { label: '状態', description: STATE_LABELS[filter.state], key: 'state' },
            { label: 'Issue の担当', description: ASSIGNEE_LABELS[filter.assignee], key: 'assignee' },
            { label: 'PR の範囲', description: SCOPE_LABELS[filter.pullRequestScope], key: 'pullRequestScope' },
            { label: 'Draft PR を含める', description: filter.includeDraft ? 'はい' : 'いいえ', key: 'includeDraft' },
            { label: 'ラベル', description: filter.labels.join(', ') || '(指定なし)', key: 'labels' },
            { label: '検索文字列', description: filter.text || '(指定なし)', key: 'text' },
            { label: '$(clear-all) すべてリセット', key: 'reset' },
        ];
        const picked = await vscode.window.showQuickPick(items, { placeHolder: '変更するフィルタを選択（Esc で閉じる）' });
        if (!picked) return;

        let value;
        switch (picked.key) {
            case 'state':
                value = await pickOption(STATE_LABELS, filter.state, '状態');
                break;
            case 'assignee':
                value = await pickOption(ASSIGNEE_LABELS, filter.assignee, 'Issue の担当');
                break;
            case 'pullRequestScope':
                value = await pickOption(SCOPE_LABELS, filter.pullRequestScope, 'PR の範囲');
                break;
            case 'includeDraft':
                value = !filter.includeDraft;
                break;
            case 'labels': {
                const input = await vscode.window.showInputBox({
                    prompt: 'ラベル（カンマ区切り。すべてに一致するものを表示。空で解除）',
                    value: filter.labels.join(', '),
                });
                if (input !== undefined) value = input.split(',').map(s => s.trim()).filter(s => s.length > 0);
                break;
            }
            case 'text':
                value = await vscode.window.showInputBox({
                    prompt: '検索文字列（GitHub の検索構文をそのまま使える。空で解除）',
                    value: filter.text,
                });
                if (value !== undefined) value = value.trim();
                break;
            case 'reset':
                await saveFilter(context, Object.assign({}, DEFAULT_FILTER));
                onChanged();
                continue;
        }
        if (value === undefined) continue;
        await saveFilter(context, Object.assign(filter, { [picked.key]: value }));
        onChanged();
    }
}

module.exports = { loadFilter, describeFilter, editFilter };
