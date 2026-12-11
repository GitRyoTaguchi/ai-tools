const vscode = require('vscode');
const { IssueTreeProvider, getRepositoryFolder } = require('./treeProvider');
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
    const provider = new IssueTreeProvider(context);
    const treeView = vscode.window.createTreeView(VIEW_ID, { treeDataProvider: provider, showCollapseAll: true });
    provider.onDidLoad = () => {
        treeView.description = provider.describe();
    };

    const reloadWorkspaces = () => provider.reloadWorkspaces();
    const startIssue = async issue => actions.startIssue(context, await provider.getRepository(), issue, reloadWorkspaces);
    const startPullRequest = async (pullRequest, actionKey) =>
        actions.startPullRequest(context, await provider.getRepository(), pullRequest, reloadWorkspaces, actionKey);

    const detailPanel = new DetailPanel(context, {
        getRepository: () => provider.getRepository(),
        getRepositoryFolder,
        startIssue,
        startPullRequest,
    });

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
        detailPanel,
        refreshTimer,
        vscode.commands.registerCommand('githubIssueLauncher.refresh', () => provider.reload()),
        vscode.commands.registerCommand('githubIssueLauncher.filter', () => editFilter(context, () => provider.reload())),
        vscode.commands.registerCommand('githubIssueLauncher.start', guard(node =>
            (node.type === 'issue' ? startIssue(node.item) : startPullRequest(node.item)))),
        vscode.commands.registerCommand('githubIssueLauncher.openDetail', node => detailPanel.show(node.item.number)),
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
                || event.affectsConfiguration(`${CONFIG_SECTION}.allowedAuthorAssociations`)) reloadIfEnabled();
        }),
        vscode.workspace.onDidChangeWorkspaceFolders(reloadIfEnabled),
        // 既に開いていたウィンドウが vscode.openFolder で前面に出た場合は、フォーカス取得時に要求を拾う
        vscode.window.onDidChangeWindowState(state => {
            if (state.focused) consumePendingLaunches(context);
        }),
    );

    consumePendingLaunches(context);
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
