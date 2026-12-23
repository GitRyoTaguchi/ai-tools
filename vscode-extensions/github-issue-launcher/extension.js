const vscode = require('vscode');
const { IssueTreeProvider } = require('./treeProvider');
const { DetailPanel } = require('./detailPanel');
const { editFilter } = require('./filters');
const actions = require('./actions');
const launcher = require('./launcher');
const { TOOL_ENABLED_SETTING, isToolEnabled } = require('./enabledSetting');

/**
 * Issue / PR ランチャーの入口。ツリー・詳細・コマンドを登録し、
 * 別ウィンドウから渡された起動要求を拾う。
 */

const VIEW_ID = 'githubIssueLauncher.items';
const CONFIG_SECTION = 'githubIssueLauncher';

/** ビューが見えている間だけ、設定間隔で一覧を更新するタイマー */
class RefreshTimer {
    /**
     * @param {vscode.TreeView} treeView 表示状態の判定に使う
     * @param {() => void} refresh 定期的に呼ぶ処理
     */
    constructor(treeView, refresh) {
        this.treeView = treeView;
        this.refresh = refresh;
        this.timer = null;
    }

    /** 設定・有効/無効・表示状態に合わせてタイマーを張り直す */
    restart() {
        this.stop();
        const minutes = vscode.workspace.getConfiguration(CONFIG_SECTION).get('refreshIntervalMinutes', 5);
        if (minutes <= 0 || !isToolEnabled() || !this.treeView.visible) return;
        this.timer = setInterval(this.refresh, minutes * 60 * 1000);
    }

    /** タイマーを止める */
    stop() {
        if (this.timer) {
            clearInterval(this.timer);
            this.timer = null;
        }
    }

    /** 拡張の終了時に止める */
    dispose() {
        this.stop();
    }
}

/** 拡張を起動する */
function activate(context) {
    const output = vscode.window.createOutputChannel('Issue / PR ランチャー');
    const provider = new IssueTreeProvider(context, output);
    const treeView = vscode.window.createTreeView(VIEW_ID, { treeDataProvider: provider, showCollapseAll: true });
    provider.onDidLoad = () => {
        treeView.description = provider.describe();
    };

    /** 項目のリポジトリで操作する。ブランチを切り替えたら、そのリポジトリのワークスペース節だけ取り直す */
    const startIssue = (issue, target) =>
        actions.startIssue(context, target, issue, () => provider.reloadWorkspaces(target.key));
    const startPullRequest = (pullRequest, target, actionKey) =>
        actions.startPullRequest(context, target, pullRequest, () => provider.reloadWorkspaces(target.key), actionKey);

    const detailPanel = new DetailPanel(context, { startIssue, startPullRequest });

    const refreshTimer = new RefreshTimer(treeView, () => provider.reload());
    refreshTimer.restart();

    /** 無効のときは gh・git を呼ばないよう、自動の再読み込みを止める */
    const reloadIfEnabled = () => {
        if (isToolEnabled()) provider.reload();
    };

    /** コマンドの失敗（gh 未ログインなど）をエラー通知にする */
    const guard = task => async (...args) => {
        try {
            await task(...args);
        } catch (error) {
            vscode.window.showErrorMessage(error.message);
        }
    };

    context.subscriptions.push(
        treeView,
        output,
        detailPanel,
        refreshTimer,
        vscode.commands.registerCommand('githubIssueLauncher.refresh', () => provider.reload()),
        vscode.commands.registerCommand('githubIssueLauncher.filter', () => editFilter(context, () => provider.reload())),
        vscode.commands.registerCommand('githubIssueLauncher.start', guard(node => {
            const target = provider.getRepositoryContext(node.repoKey);
            return node.type === 'issue' ? startIssue(node.item, target) : startPullRequest(node.item, target);
        })),
        vscode.commands.registerCommand('githubIssueLauncher.openDetail', guard(node =>
            detailPanel.show(node.item.number, provider.getRepositoryContext(node.repoKey)))),
        vscode.commands.registerCommand('githubIssueLauncher.selectRepositories', guard(() => selectRepositories(provider))),
        vscode.commands.registerCommand('githubIssueLauncher.openInBrowser', node => vscode.env.openExternal(vscode.Uri.parse(node.item.url))),
        vscode.commands.registerCommand('githubIssueLauncher.copyUrl', async node => {
            await vscode.env.clipboard.writeText(node.item.url);
            vscode.window.setStatusBarMessage(`${node.item.url} をコピーしました`, 3000);
        }),
        vscode.commands.registerCommand('githubIssueLauncher.openWorkspace', node =>
            vscode.commands.executeCommand('vscode.openFolder', vscode.Uri.file(node.workspace.path), { forceNewWindow: true })),
        treeView.onDidChangeVisibility(() => refreshTimer.restart()),
        vscode.workspace.onDidChangeConfiguration(event => {
            if (event.affectsConfiguration(TOOL_ENABLED_SETTING)) {
                refreshTimer.restart();
                reloadIfEnabled();
                consumePendingLaunches(context);
                return;
            }
            if (event.affectsConfiguration(`${CONFIG_SECTION}.refreshIntervalMinutes`)) refreshTimer.restart();
            if (event.affectsConfiguration(`${CONFIG_SECTION}.idleBranchPatterns`)
                || event.affectsConfiguration(`${CONFIG_SECTION}.allowedAuthorAssociations`)
                || event.affectsConfiguration(`${CONFIG_SECTION}.hiddenRepositories`)) reloadIfEnabled();
        }),
        vscode.workspace.onDidChangeWorkspaceFolders(() => {
            provider.invalidateRepositories();
            reloadIfEnabled();
        }),
        // 既に開いていたウィンドウが vscode.openFolder で前面に出た場合は、フォーカス取得時に要求を拾う
        vscode.window.onDidChangeWindowState(state => {
            if (state.focused) consumePendingLaunches(context);
        }),
    );

    consumePendingLaunches(context);
}

/**
 * 表示するリポジトリを複数選択で選ばせ、選ばなかったものを hiddenRepositories に書く。
 * ワークスペースを開いていればワークスペースの設定に、無ければユーザー設定に書く。
 */
async function selectRepositories(provider) {
    if (provider.allRepositories.length === 0) {
        vscode.window.showInformationMessage('ワークスペースに GitHub のリポジトリがありません。');
        return;
    }
    const config = vscode.workspace.getConfiguration(CONFIG_SECTION);
    const hidden = new Set(config.get('hiddenRepositories', []).map(name => String(name).toLowerCase()));
    const items = provider.allRepositories.map(repository => ({
        label: repository.repository.nameWithOwner,
        description: repository.folders.join('、'),
        picked: !hidden.has(repository.key),
        key: repository.key,
    }));
    const picked = await vscode.window.showQuickPick(items, { canPickMany: true, title: '表示するリポジトリを選択' });
    if (!picked) return;
    const pickedKeys = new Set(picked.map(item => item.key));
    // ワークスペースに無いリポジトリの設定は、別のワークスペース用かもしれないので残す
    const known = new Set(items.map(item => item.key));
    const kept = config.get('hiddenRepositories', []).filter(name => !known.has(String(name).toLowerCase()));
    const nextHidden = kept.concat(items.filter(item => !pickedKeys.has(item.key)).map(item => item.label));
    const target = vscode.workspace.workspaceFile || (vscode.workspace.workspaceFolders || []).length > 0
        ? vscode.ConfigurationTarget.Workspace
        : vscode.ConfigurationTarget.Global;
    await config.update('hiddenRepositories', nextHidden, target);
}

/** 他ウィンドウからの起動要求を処理する。無効のときは何もしない。失敗は通知するだけにして拡張の動作は止めない */
async function consumePendingLaunches(context) {
    if (!isToolEnabled()) return;
    try {
        await launcher.consumePendingLaunches(context);
    } catch (error) {
        vscode.window.showErrorMessage(`Claude Code セッションの起動に失敗しました: ${error.message}`);
    }
}

/** 拡張を停止する（購読はすべて context.subscriptions で破棄される） */
function deactivate() {}

module.exports = { activate, deactivate };
