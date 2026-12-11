const vscode = require('vscode');
const github = require('./github');
const workspaces = require('./workspaces');
const { loadFilter, describeFilter } = require('./filters');

/**
 * Issue / PR / ワークスペースの 3 節を持つツリー。
 * データは reload() でまとめて取り直し、getChildren はキャッシュから返す。
 */

const CONFIG_SECTION = 'githubIssueLauncher';

const CHECK_LABELS = {
    SUCCESS: 'CI 成功',
    FAILURE: 'CI 失敗',
    ERROR: 'CI エラー',
    PENDING: 'CI 実行中',
    EXPECTED: 'CI 待ち',
};

const REVIEW_LABELS = {
    APPROVED: '承認済み',
    CHANGES_REQUESTED: '変更要求',
    REVIEW_REQUIRED: 'レビュー待ち',
};

/** このウィンドウの先頭のワークスペースフォルダ（gh と git の cwd に使う）。無ければ null */
function getRepositoryFolder() {
    const folders = vscode.workspace.workspaceFolders || [];
    return folders.length > 0 ? folders[0].uri.fsPath : null;
}

/** 「対応」系ボタンを出してよい作成者か。公開リポジトリで第三者の指示を Claude に流さないための制限 */
function isLaunchAllowed(item) {
    const allowed = vscode.workspace.getConfiguration(CONFIG_SECTION)
        .get('allowedAuthorAssociations', ['OWNER', 'MEMBER', 'COLLABORATOR']);
    return allowed.includes(item.authorAssociation);
}

/** PR の CI が失敗しているか */
function isCheckFailed(pullRequest) {
    return pullRequest.checkState === 'FAILURE' || pullRequest.checkState === 'ERROR';
}

/** ISO 日時を「YYYY/MM/DD HH:mm」にする */
function formatDateTime(isoString) {
    const date = new Date(isoString);
    if (isNaN(date.getTime())) return '';
    return date.toLocaleString('ja-JP', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' });
}

/** 本文をツールチップ用に先頭だけ切り出す */
function excerpt(text, maxLength = 300) {
    const trimmed = text.trim();
    return trimmed.length > maxLength ? `${trimmed.slice(0, maxLength)}…` : trimmed;
}

/** ワークスペースの状態を「ブランチ · 変更 · セッション」の 1 行にする */
function describeWorkspace(workspace) {
    const parts = [workspace.branch];
    if (workspace.changeCount === null) parts.push('状態取得失敗');
    else parts.push(workspace.changeCount === 0 ? 'クリーン' : `変更あり(${workspace.changeCount})`);
    if (workspace.sessionCount === null) parts.push('セッション不明');
    else if (workspace.sessionCount > 0) parts.push(`セッション動作中(${workspace.sessionCount})`);
    parts.push(workspace.isIdle ? '空き' : '使用中');
    return parts.join(' · ');
}

/** 一覧の 1 行を TreeItem にする（Issue / PR 共通部分） */
function createItemTreeItem(item, description, tooltipLines) {
    const treeItem = new vscode.TreeItem(`#${item.number} ${item.title}`, vscode.TreeItemCollapsibleState.None);
    treeItem.description = description;
    const tooltip = new vscode.MarkdownString();
    tooltip.appendMarkdown(`**#${item.number} ${item.title.replace(/[\\`*_[\]<>]/g, '\\$&')}**\n\n`);
    tooltip.appendText(tooltipLines.join('\n'));
    treeItem.tooltip = tooltip;
    treeItem.command = { command: 'githubIssueLauncher.openDetail', title: '詳細を開く', arguments: [{ type: item.kind, item }] };
    return treeItem;
}

/** Issue / PR / ワークスペースのツリーのデータ提供元。gh・git の結果をキャッシュして返す */
class IssueTreeProvider {
    /** @param {vscode.ExtensionContext} context フィルタの読み込みに使う */
    constructor(context) {
        this.context = context;
        this.emitter = new vscode.EventEmitter();
        this.onDidChangeTreeData = this.emitter.event;
        /** 解決済みのリポジトリ情報。フォルダが変わったら null に戻す */
        this.repository = null;
        this.repositoryFolder = null;
        this.issues = [];
        this.issueTotal = 0;
        this.pullRequests = [];
        this.pullRequestTotal = 0;
        this.workspaceList = [];
        /** 読み込み失敗時に一覧の代わりに出すメッセージ */
        this.errorMessage = null;
        this.loading = false;
        this.loaded = false;
        /** reload が重なったとき、古い結果で新しい結果を上書きしないための世代番号 */
        this.generation = 0;
        /** ビューの見出し（説明欄）を更新するためのコールバック */
        this.onDidLoad = () => {};
    }

    /** 現在のリポジトリ情報を返す。未解決なら解決する。GitHub リポジトリでなければ GhError を投げる */
    async getRepository() {
        const folder = getRepositoryFolder();
        if (!folder) throw new github.GhError('フォルダが開かれていません。');
        if (!this.repository || this.repositoryFolder !== folder) {
            this.repository = await github.resolveRepository(folder);
            this.repositoryFolder = folder;
        }
        return this.repository;
    }

    /** gh と git から一覧を取り直してツリーを更新する */
    async reload() {
        const generation = ++this.generation;
        this.loading = true;
        this.emitter.fire(undefined);
        try {
            const repository = await this.getRepository();
            const config = vscode.workspace.getConfiguration(CONFIG_SECTION);
            const [items, workspaceList] = await Promise.all([
                github.listItems(repository, loadFilter(this.context), this.repositoryFolder),
                workspaces.listWorkspaces(this.repositoryFolder, config.get('idleBranchPatterns', ['worktree/*'])),
            ]);
            if (generation !== this.generation) return;
            this.issues = items.issues;
            this.issueTotal = items.issueTotal;
            this.pullRequests = items.pullRequests;
            this.pullRequestTotal = items.pullRequestTotal;
            this.workspaceList = workspaceList;
            this.errorMessage = null;
        } catch (error) {
            if (generation !== this.generation) return;
            this.errorMessage = error.message;
        }
        this.loading = false;
        this.loaded = true;
        this.onDidLoad();
        this.emitter.fire(undefined);
    }

    /** ワークスペース節だけを取り直す（「対応」でブランチを切り替えた後など） */
    async reloadWorkspaces() {
        if (!this.repositoryFolder) return;
        const config = vscode.workspace.getConfiguration(CONFIG_SECTION);
        try {
            this.workspaceList = await workspaces.listWorkspaces(this.repositoryFolder, config.get('idleBranchPatterns', ['worktree/*']));
        } catch {
            return;
        }
        this.emitter.fire(undefined);
    }

    /** ビュー見出しの説明欄に出す文字列（リポジトリ名とフィルタ） */
    describe() {
        if (!this.repository) return '';
        const filter = describeFilter(loadFilter(this.context));
        return filter ? `${this.repository.nameWithOwner} · ${filter}` : this.repository.nameWithOwner;
    }

    /** ノードを TreeItem にする */
    getTreeItem(node) {
        switch (node.type) {
            case 'group':
                return this.createGroupItem(node);
            case 'issue':
                return this.createIssueItem(node.item);
            case 'pullRequest':
                return this.createPullRequestItem(node.item);
            case 'workspace':
                return this.createWorkspaceItem(node.workspace);
            default: {
                const treeItem = new vscode.TreeItem(node.label, vscode.TreeItemCollapsibleState.None);
                treeItem.iconPath = new vscode.ThemeIcon(node.icon);
                treeItem.tooltip = node.label;
                return treeItem;
            }
        }
    }

    /** 子ノードを返す。初回は読み込みを始めて「読み込み中」を返す */
    getChildren(node) {
        if (!node) {
            if (!this.loaded) {
                if (!this.loading) this.reload();
                return [{ type: 'message', label: '読み込み中…', icon: 'loading~spin' }];
            }
            if (this.errorMessage) return [{ type: 'message', label: this.errorMessage, icon: 'error' }];
            return [
                { type: 'group', group: 'issues' },
                { type: 'group', group: 'pullRequests' },
                { type: 'group', group: 'workspaces' },
            ];
        }
        if (node.type !== 'group') return [];

        const children = {
            issues: () => this.issues.map(item => ({ type: 'issue', item })),
            pullRequests: () => this.pullRequests.map(item => ({ type: 'pullRequest', item })),
            workspaces: () => this.workspaceList.map(workspace => ({ type: 'workspace', workspace })),
        }[node.group]();
        return children.length > 0 ? children : [{ type: 'message', label: '(なし)', icon: 'circle-slash' }];
    }

    /** 節の見出し行を作る。件数が上限を超えたら「表示数/総数」にする */
    createGroupItem(node) {
        const definitions = {
            issues: { label: 'Issue', icon: 'issues', shown: this.issues.length, total: this.issueTotal },
            pullRequests: { label: 'PR', icon: 'git-pull-request', shown: this.pullRequests.length, total: this.pullRequestTotal },
            workspaces: { label: 'ワークスペース', icon: 'folder-library', shown: this.workspaceList.length, total: this.workspaceList.length },
        };
        const definition = definitions[node.group];
        const treeItem = new vscode.TreeItem(definition.label, vscode.TreeItemCollapsibleState.Expanded);
        treeItem.id = `group:${node.group}`;
        treeItem.iconPath = new vscode.ThemeIcon(definition.icon);
        treeItem.description = definition.total > definition.shown
            ? `${definition.shown}/${definition.total}`
            : String(definition.shown);
        return treeItem;
    }

    /** Issue 行を作る */
    createIssueItem(issue) {
        const description = [
            issue.labels.join(', '),
            issue.assignees.length > 0 ? `@${issue.assignees.join(' @')}` : '',
            formatDateTime(issue.updatedAt),
        ].filter(s => s).join(' · ');
        const treeItem = createItemTreeItem(issue, description, [
            `状態: ${issue.state}　作成者: ${issue.author}（${issue.authorAssociation}）`,
            `更新: ${formatDateTime(issue.updatedAt)}`,
            '',
            excerpt(issue.bodyText),
        ]);
        treeItem.iconPath = new vscode.ThemeIcon(issue.state === 'OPEN' ? 'issues' : 'issue-closed');
        treeItem.contextValue = isLaunchAllowed(issue) ? 'issue launchable' : 'issue';
        return treeItem;
    }

    /** PR 行を作る */
    createPullRequestItem(pullRequest) {
        const description = [
            pullRequest.isDraft ? 'Draft' : '',
            CHECK_LABELS[pullRequest.checkState] || '',
            REVIEW_LABELS[pullRequest.reviewDecision] || '',
            pullRequest.unresolvedThreadCount > 0 ? `未解決 ${pullRequest.unresolvedThreadCount}` : '',
            pullRequest.headRefName,
        ].filter(s => s).join(' · ');
        const treeItem = createItemTreeItem(pullRequest, description, [
            `状態: ${pullRequest.state}${pullRequest.isDraft ? '（Draft）' : ''}　作成者: ${pullRequest.author}（${pullRequest.authorAssociation}）`,
            `ブランチ: ${pullRequest.headRefName} → ${pullRequest.baseRefName}`,
            `CI: ${CHECK_LABELS[pullRequest.checkState] || 'なし'}　レビュー: ${REVIEW_LABELS[pullRequest.reviewDecision] || '-'}`,
            `未解決のレビューコメント: ${pullRequest.unresolvedThreadCount}`,
            `更新: ${formatDateTime(pullRequest.updatedAt)}`,
        ]);
        const icon = { MERGED: 'git-merge', CLOSED: 'git-pull-request-closed' }[pullRequest.state]
            || (pullRequest.isDraft ? 'git-pull-request-draft' : 'git-pull-request');
        treeItem.iconPath = new vscode.ThemeIcon(icon);
        // 「対応」ボタンは常に出す（レビューは誰の PR でもできる）。修正系の可否は押した後に判定する
        treeItem.contextValue = 'pullRequest launchable';
        return treeItem;
    }

    /** ワークスペース行を作る */
    createWorkspaceItem(workspace) {
        const treeItem = new vscode.TreeItem(workspace.name, vscode.TreeItemCollapsibleState.None);
        treeItem.description = describeWorkspace(workspace);
        treeItem.tooltip = `${workspace.path}\n${describeWorkspace(workspace)}`;
        treeItem.iconPath = new vscode.ThemeIcon(workspace.isIdle ? 'pass-filled' : 'circle-large-outline');
        treeItem.contextValue = 'workspace';
        return treeItem;
    }
}

module.exports = { IssueTreeProvider, getRepositoryFolder, isLaunchAllowed, isCheckFailed, formatDateTime, CHECK_LABELS, REVIEW_LABELS };
