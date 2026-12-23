const vscode = require('vscode');
const github = require('./github');
const workspaces = require('./workspaces');
const repositories = require('./repositories');
const { loadFilter, describeFilter } = require('./filters');

/**
 * ワークスペースの GitHub リポジトリごとに、Issue / PR / ワークスペースの 3 節を持つツリー。
 * リポジトリが 1 つだけのときはリポジトリの節を省く。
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

/** このウィンドウのワークスペースフォルダのパス（並び順どおり） */
function getWorkspaceFolderPaths() {
    return (vscode.workspace.workspaceFolders || []).map(folder => folder.uri.fsPath);
}

/** 非表示にするリポジトリ（owner/name）の設定値 */
function getHiddenRepositories() {
    const value = vscode.workspace.getConfiguration(CONFIG_SECTION).get('hiddenRepositories', []);
    return Array.isArray(value) ? value : [];
}

/** 「空き」とみなす待機ブランチのパターン */
function getIdleBranchPatterns() {
    return vscode.workspace.getConfiguration(CONFIG_SECTION).get('idleBranchPatterns', ['worktree/*']);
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
function createItemTreeItem(node, description, tooltipLines) {
    const item = node.item;
    const treeItem = new vscode.TreeItem(`#${item.number} ${item.title}`, vscode.TreeItemCollapsibleState.None);
    treeItem.description = description;
    const tooltip = new vscode.MarkdownString();
    tooltip.appendMarkdown(`**#${item.number} ${item.title.replace(/[\\`*_[\]<>]/g, '\\$&')}**\n\n`);
    tooltip.appendText(tooltipLines.join('\n'));
    treeItem.tooltip = tooltip;
    treeItem.command = { command: 'githubIssueLauncher.openDetail', title: '詳細を開く', arguments: [node] };
    return treeItem;
}

/** Issue / PR / ワークスペースのツリーのデータ提供元。gh・git の結果をキャッシュして返す */
class IssueTreeProvider {
    /**
     * @param {vscode.ExtensionContext} context フィルタの読み込みに使う
     * @param {vscode.OutputChannel} output GitHub のリポジトリとして読めなかったフォルダを書く
     */
    constructor(context, output) {
        this.context = context;
        this.output = output;
        this.emitter = new vscode.EventEmitter();
        this.onDidChangeTreeData = this.emitter.event;
        /** フォルダのパス → リポジトリの解決結果。ワークスペースフォルダが変わったら空にする */
        this.repositoryCache = new Map();
        /** 読めなかった理由を出力済みのフォルダ（定期更新のたびに同じ内容を書かないため） */
        this.reportedFolders = new Set();
        /** ワークスペースの全リポジトリ（非表示のものも含む）。「表示するリポジトリを選択」で使う */
        this.allRepositories = [];
        /** 表示するリポジトリごとの状態 { key, repository, folder, folders, issues, issueTotal, pullRequests, pullRequestTotal, workspaceList, errorMessage } */
        this.repositoryStates = [];
        /** 読み込み失敗時（リポジトリが 1 つも無いなど）に一覧の代わりに出すメッセージ */
        this.errorMessage = null;
        this.loading = false;
        this.loaded = false;
        /** reload が重なったとき、古い結果で新しい結果を上書きしないための世代番号 */
        this.generation = 0;
        /** ビューの見出し（説明欄）を更新するためのコールバック */
        this.onDidLoad = () => {};
    }

    /** ワークスペースフォルダが変わったときに、リポジトリの解決結果を捨てる */
    invalidateRepositories() {
        this.repositoryCache.clear();
        this.reportedFolders.clear();
    }

    /**
     * リポジトリの情報と、gh・git を実行するフォルダを返す。見つからなければ GhError を投げる。
     * @param {string} key リポジトリのキー（owner/name の小文字）
     * @returns {{key: string, repository: object, folder: string}}
     */
    getRepositoryContext(key) {
        const state = this.repositoryStates.find(candidate => candidate.key === key);
        if (!state) throw new github.GhError('リポジトリの情報がありません。一覧を更新してからやり直してください。');
        return { key: state.key, repository: state.repository, folder: state.folder };
    }

    /** gh と git から一覧を取り直してツリーを更新する */
    async reload() {
        const generation = ++this.generation;
        this.loading = true;
        this.emitter.fire(undefined);
        let states = [];
        let errorMessage = null;
        try {
            const folders = getWorkspaceFolderPaths();
            if (folders.length === 0) throw new github.GhError('フォルダが開かれていません。');
            const collected = await repositories.collectRepositories(folders, this.repositoryCache);
            this.reportSkippedFolders(collected.skipped);
            const visible = repositories.filterHidden(collected.repositories, getHiddenRepositories());
            if (generation !== this.generation) return;
            this.allRepositories = collected.repositories;
            if (collected.repositories.length === 0) {
                errorMessage = 'ワークスペースに GitHub のリポジトリがありません（詳細は出力パネルの「Issue / PR ランチャー」）。';
            } else if (visible.length === 0) {
                errorMessage = 'すべてのリポジトリが非表示です（「表示するリポジトリを選択」で変えられます）。';
            } else {
                const filter = loadFilter(this.context);
                states = await repositories.mapWithLimit(visible, repositories.MAX_PARALLEL,
                    repository => this.loadRepository(repository, filter));
            }
        } catch (error) {
            errorMessage = error.message;
        }
        if (generation !== this.generation) return;
        this.repositoryStates = states;
        this.errorMessage = errorMessage;
        this.loading = false;
        this.loaded = true;
        this.onDidLoad();
        this.emitter.fire(undefined);
    }

    /**
     * 1 つのリポジトリの一覧とワークスペースを取得する。失敗しても例外にせず、状態の errorMessage に入れる。
     * @param {{key: string, repository: object, folder: string, folders: string[]}} repository
     */
    async loadRepository(repository, filter) {
        const state = {
            ...repository,
            issues: [],
            issueTotal: 0,
            pullRequests: [],
            pullRequestTotal: 0,
            workspaceList: [],
            errorMessage: null,
        };
        try {
            const [items, workspaceList] = await Promise.all([
                github.listItems(repository.repository, filter, repository.folder),
                workspaces.listWorkspaces(repository.folder, getIdleBranchPatterns()),
            ]);
            Object.assign(state, {
                issues: items.issues,
                issueTotal: items.issueTotal,
                pullRequests: items.pullRequests,
                pullRequestTotal: items.pullRequestTotal,
                workspaceList,
            });
        } catch (error) {
            state.errorMessage = error.message;
        }
        return state;
    }

    /** GitHub のリポジトリとして読めなかったフォルダを、初めてのときだけ出力パネルに書く */
    reportSkippedFolders(skipped) {
        for (const entry of skipped) {
            if (this.reportedFolders.has(entry.folder)) continue;
            this.reportedFolders.add(entry.folder);
            this.output.appendLine(`一覧に出さないフォルダ: ${entry.folder}（${entry.error}）`);
        }
    }

    /**
     * ワークスペース節だけを取り直す（「対応」でブランチを切り替えた後など）。
     * @param {string} [key] リポジトリのキー。省略するとすべて
     */
    async reloadWorkspaces(key) {
        const targets = this.repositoryStates.filter(state => !key || state.key === key);
        await Promise.all(targets.map(async state => {
            try {
                state.workspaceList = await workspaces.listWorkspaces(state.folder, getIdleBranchPatterns());
            } catch {
                // 取れなかったときは前の一覧のままにする
            }
        }));
        this.emitter.fire(undefined);
    }

    /** ビュー見出しの説明欄に出す文字列（リポジトリ名またはリポジトリ数と、フィルタ） */
    describe() {
        const count = this.repositoryStates.length;
        if (count === 0) return '';
        const target = count === 1 ? this.repositoryStates[0].repository.nameWithOwner : `${count} リポジトリ`;
        const filter = describeFilter(loadFilter(this.context));
        return filter ? `${target} · ${filter}` : target;
    }

    /** ノードを TreeItem にする */
    getTreeItem(node) {
        switch (node.type) {
            case 'repository':
                return this.createRepositoryItem(node);
            case 'group':
                return this.createGroupItem(node);
            case 'issue':
                return this.createIssueItem(node);
            case 'pullRequest':
                return this.createPullRequestItem(node);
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
            // リポジトリが 1 つだけなら、リポジトリの節を省いて今までと同じ形で出す
            if (this.repositoryStates.length === 1) return this.getRepositoryChildren(this.repositoryStates[0]);
            return this.repositoryStates.map((state, index) => ({ type: 'repository', repoKey: state.key, index }));
        }
        const state = this.repositoryStates.find(candidate => candidate.key === node.repoKey);
        if (!state) return [];
        if (node.type === 'repository') return this.getRepositoryChildren(state);
        if (node.type !== 'group') return [];

        const repoKey = state.key;
        const children = {
            issues: () => state.issues.map(item => ({ type: 'issue', item, repoKey })),
            pullRequests: () => state.pullRequests.map(item => ({ type: 'pullRequest', item, repoKey })),
            workspaces: () => state.workspaceList.map(workspace => ({ type: 'workspace', workspace, repoKey })),
        }[node.group]();
        return children.length > 0 ? children : [{ type: 'message', label: '(なし)', icon: 'circle-slash' }];
    }

    /** リポジトリの下の 3 節を返す。取得に失敗していればエラーを出す */
    getRepositoryChildren(state) {
        if (state.errorMessage) return [{ type: 'message', label: state.errorMessage, icon: 'error' }];
        return ['issues', 'pullRequests', 'workspaces'].map(group => ({ type: 'group', group, repoKey: state.key }));
    }

    /** リポジトリの節の見出し行を作る。最初のリポジトリだけ開いた状態にし、以降は VSCode が開閉を覚える */
    createRepositoryItem(node) {
        const state = this.repositoryStates.find(candidate => candidate.key === node.repoKey);
        const collapsed = node.index === 0 ? vscode.TreeItemCollapsibleState.Expanded : vscode.TreeItemCollapsibleState.Collapsed;
        const treeItem = new vscode.TreeItem(state.repository.nameWithOwner, collapsed);
        treeItem.id = `repo:${state.key}`;
        treeItem.iconPath = new vscode.ThemeIcon(state.errorMessage ? 'warning' : 'repo');
        treeItem.description = state.errorMessage
            ? '読み込みに失敗'
            : `Issue ${state.issueTotal} · PR ${state.pullRequestTotal}`;
        treeItem.tooltip = [state.repository.nameWithOwner, `フォルダ: ${state.folders.join('、')}`, state.errorMessage || '']
            .filter(line => line).join('\n');
        treeItem.contextValue = 'repository';
        return treeItem;
    }

    /** 節の見出し行を作る。件数が上限を超えたら「表示数/総数」にする */
    createGroupItem(node) {
        const state = this.repositoryStates.find(candidate => candidate.key === node.repoKey);
        const definitions = {
            issues: { label: 'Issue', icon: 'issues', shown: state.issues.length, total: state.issueTotal },
            pullRequests: { label: 'PR', icon: 'git-pull-request', shown: state.pullRequests.length, total: state.pullRequestTotal },
            workspaces: { label: 'ワークスペース', icon: 'folder-library', shown: state.workspaceList.length, total: state.workspaceList.length },
        };
        const definition = definitions[node.group];
        const treeItem = new vscode.TreeItem(definition.label, vscode.TreeItemCollapsibleState.Expanded);
        treeItem.id = `group:${state.key}:${node.group}`;
        treeItem.iconPath = new vscode.ThemeIcon(definition.icon);
        treeItem.description = definition.total > definition.shown
            ? `${definition.shown}/${definition.total}`
            : String(definition.shown);
        return treeItem;
    }

    /** Issue 行を作る */
    createIssueItem(node) {
        const issue = node.item;
        const description = [
            issue.labels.join(', '),
            issue.assignees.length > 0 ? `@${issue.assignees.join(' @')}` : '',
            formatDateTime(issue.updatedAt),
        ].filter(s => s).join(' · ');
        const treeItem = createItemTreeItem(node, description, [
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
    createPullRequestItem(node) {
        const pullRequest = node.item;
        const description = [
            pullRequest.isDraft ? 'Draft' : '',
            CHECK_LABELS[pullRequest.checkState] || '',
            REVIEW_LABELS[pullRequest.reviewDecision] || '',
            pullRequest.unresolvedThreadCount > 0 ? `未解決 ${pullRequest.unresolvedThreadCount}` : '',
            pullRequest.headRefName,
        ].filter(s => s).join(' · ');
        const treeItem = createItemTreeItem(node, description, [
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

module.exports = { IssueTreeProvider, isLaunchAllowed, isCheckFailed, formatDateTime, CHECK_LABELS, REVIEW_LABELS };
