const vscode = require('vscode');
const github = require('./github');
const workspaces = require('./workspaces');
const launcher = require('./launcher');
const { isLaunchAllowed, isCheckFailed } = require('./treeProvider');

/**
 * 「対応」ボタンの処理。作業先の選択 → ブランチの準備 → Claude Code セッションの起動、までを行う。
 */

const CONFIG_SECTION = 'githubIssueLauncher';

/** PR に対してできる操作。fix / ciFix は作業ブランチを書き換えるので作成者の制限を受ける */
const PULL_REQUEST_ACTIONS = {
    fix: { label: '$(comment-discussion) レビュー指摘に対応', templateKey: 'promptTemplate.pullRequestFix', requiresAllowedAuthor: true },
    review: { label: '$(eye) レビューする', templateKey: 'promptTemplate.pullRequestReview', requiresAllowedAuthor: false },
    ciFix: { label: '$(debug) CI 失敗を直す', templateKey: 'promptTemplate.pullRequestCiFix', requiresAllowedAuthor: true },
};

/** 拡張の設定を返す */
function getConfig() {
    return vscode.workspace.getConfiguration(CONFIG_SECTION);
}

/** ワークスペースの状態を QuickPick の詳細行にする */
function describeWorkspaceForPick(workspace) {
    const parts = [
        workspace.changeCount === null ? '状態取得失敗' : (workspace.changeCount === 0 ? '未コミット変更なし' : `未コミット変更 ${workspace.changeCount} 件`),
        workspace.sessionCount === null ? 'セッション不明' : (workspace.sessionCount === 0 ? 'セッションなし' : `セッション動作中 ${workspace.sessionCount} 件`),
        workspace.onIdleBranch ? '待機ブランチ' : '作業ブランチ',
    ];
    return parts.join(' · ');
}

/**
 * 作業先のワークスペースを選ばせる。空いているものを先頭に並べ、先頭の空きに推奨を付ける。
 * キャンセル時は undefined。
 */
async function pickWorkspace(workspaceList, title) {
    const sorted = [...workspaceList].sort((a, b) => Number(b.isIdle) - Number(a.isIdle));
    const hasIdle = sorted.some(w => w.isIdle);
    const items = sorted.map((workspace, index) => ({
        label: `${workspace.isIdle ? '$(pass-filled)' : '$(circle-large-outline)'} ${workspace.name}`,
        description: `${workspace.branch}${index === 0 && workspace.isIdle ? '  (推奨)' : ''}`,
        detail: `${describeWorkspaceForPick(workspace)} — ${workspace.path}`,
        workspace,
    }));
    const picked = await vscode.window.showQuickPick(items, {
        title,
        placeHolder: hasIdle ? '作業先のワークスペースを選択' : '空いているワークスペースがありません。使用中のものから選ぶ場合は注意してください',
        matchOnDetail: true,
    });
    return picked && picked.workspace;
}

/** 動作中のセッションがあるワークスペースを選んだときに続行するか確認する */
async function confirmBusySession(workspace) {
    if (!workspace.sessionCount) return true;
    const answer = await vscode.window.showWarningMessage(
        `${workspace.name} では Claude セッションが動作中です。続けますか？`,
        { modal: true },
        '続ける',
    );
    return answer === '続ける';
}

/** git / gh の処理を進捗通知付きで実行する */
function withProgress(title, task) {
    return vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title }, task);
}

/** 現在のワークスペース一覧を取得する */
async function loadWorkspaces(repositoryFolder) {
    return workspaces.listWorkspaces(repositoryFolder, getConfig().get('idleBranchPatterns', ['worktree/*']));
}

/** ベースブランチを決める。設定が空ならリモートの既定ブランチ */
function resolveBaseBranch(repository, repositoryFolder) {
    const configured = vscode.workspace.getConfiguration(CONFIG_SECTION, vscode.Uri.file(repositoryFolder)).get('baseBranch', '');
    return configured || repository.defaultBranch;
}

/**
 * 作業ブランチ名を入力させる。git が受け付けない名前は入力欄でエラーにする。
 * キャンセル時は undefined。
 */
async function askBranchName(issue, cwd) {
    const initial = workspaces.expandBranchTemplate(getConfig().get('branchTemplate', 'feature/issue-{number}-{slug}'), issue.number, issue.title);
    const value = await vscode.window.showInputBox({
        title: `#${issue.number} の作業ブランチ`,
        prompt: '既に同名のブランチがあれば切り替えて再開する',
        value: initial,
        validateInput: async input => (await workspaces.isValidBranchName(input.trim(), cwd) ? undefined : 'ブランチ名として使えません'),
    });
    return value && value.trim();
}

/**
 * 作業先が汚れている場合にブランチを作らずに進めるか確認する。
 * 返り値: 'skip'（ブランチを作らずに起動）/ undefined（中止）
 */
async function confirmDirtyWorkspace(workspace) {
    const answer = await vscode.window.showWarningMessage(
        `${workspace.name} には未コミット変更があるため、ブランチを作成・切り替えできません。`,
        { modal: true, detail: `現在のブランチ ${workspace.branch} のままセッションを起動しますか？` },
        'ブランチを作らずに起動',
    );
    return answer ? 'skip' : undefined;
}

/**
 * Issue の「対応」: 作業先を選び、作業ブランチを用意して、プロンプト入りの Claude Code セッションを開く。
 * @param {{repository: object, folder: string}} target Issue のリポジトリと、gh・git を実行するフォルダ
 * @param {() => void} onWorkspacesChanged ブランチを切り替えた後に一覧を更新するためのコールバック
 */
async function startIssue(context, target, issue, onWorkspacesChanged) {
    const { repository, folder: repositoryFolder } = target;
    if (!isLaunchAllowed(issue)) {
        vscode.window.showWarningMessage(`#${issue.number} の作成者（${issue.authorAssociation}）は「対応」の対象外です。設定 allowedAuthorAssociations を確認してください。`);
        return;
    }
    const workspace = await pickWorkspace(await loadWorkspaces(repositoryFolder), `#${issue.number} ${issue.title} の作業先`);
    if (!workspace || !(await confirmBusySession(workspace))) return;

    let branch = workspace.branch;
    if (workspace.changeCount !== 0) {
        if (!(await confirmDirtyWorkspace(workspace))) return;
    } else {
        const branchName = await askBranchName(issue, workspace.path);
        if (!branchName) return;
        const baseBranch = resolveBaseBranch(repository, repositoryFolder);
        try {
            await withProgress(`${workspace.name}: ブランチ ${branchName} を準備中…`,
                () => workspaces.prepareBranch(workspace, branchName, baseBranch));
        } catch (error) {
            vscode.window.showErrorMessage(`ブランチの準備に失敗しました: ${error.message}`);
            return;
        }
        branch = branchName;
        onWorkspacesChanged();
    }

    const prompt = launcher.expandTemplate(getConfig().get('promptTemplate.issue'), {
        repo: repository.nameWithOwner,
        number: issue.number,
        title: issue.title,
        url: issue.url,
        branch,
        workspace: `${workspace.name}（${workspace.path}）`,
    });
    await launcher.launchSession(context, workspace.path, prompt);
}

/** PR に対してできる操作を選ばせる。キャンセル時は undefined */
async function pickPullRequestAction(pullRequest) {
    const allowed = isLaunchAllowed(pullRequest);
    const items = Object.entries(PULL_REQUEST_ACTIONS)
        .filter(([key]) => key !== 'ciFix' || isCheckFailed(pullRequest))
        .filter(([, action]) => allowed || !action.requiresAllowedAuthor)
        .map(([key, action]) => ({ label: action.label, key }));
    const picked = await vscode.window.showQuickPick(items, {
        title: `PR #${pullRequest.number} ${pullRequest.title}`,
        placeHolder: allowed ? '操作を選択' : '作成者が対象外のため、レビューのみ選べます',
    });
    return picked && picked.key;
}

/**
 * PR の head ブランチを checkout 済みのワークスペースを返す。
 * 無ければ作業先を選ばせて gh pr checkout する。失敗・キャンセル時は undefined。
 */
async function preparePullRequestWorkspace(pullRequest, repositoryFolder, onWorkspacesChanged) {
    const workspaceList = await loadWorkspaces(repositoryFolder);
    const existing = workspaceList.find(w => w.branch === pullRequest.headRefName);
    if (existing) return existing;

    const workspace = await pickWorkspace(workspaceList, `PR #${pullRequest.number} を checkout する作業先（${pullRequest.headRefName}）`);
    if (!workspace || !(await confirmBusySession(workspace))) return undefined;
    if (workspace.changeCount !== 0) {
        vscode.window.showErrorMessage(`${workspace.name} には未コミット変更があるため、PR のブランチを checkout できません。`);
        return undefined;
    }
    try {
        await withProgress(`${workspace.name}: PR #${pullRequest.number} を checkout 中…`,
            () => github.checkoutPullRequest(pullRequest.number, workspace.path));
    } catch (error) {
        vscode.window.showErrorMessage(`checkout に失敗しました: ${error.message}`);
        return undefined;
    }
    onWorkspacesChanged();
    return Object.assign({}, workspace, { branch: pullRequest.headRefName });
}

/**
 * PR の「対応」: 操作を選び、PR のブランチがあるワークスペースでプロンプト入りのセッションを開く。
 * @param {{repository: object, folder: string}} target PR のリポジトリと、gh・git を実行するフォルダ
 * @param {string} [actionKey] 詳細画面のボタンから呼ぶときに操作を直接指定する
 */
async function startPullRequest(context, target, pullRequest, onWorkspacesChanged, actionKey) {
    const { repository } = target;
    const key = actionKey || await pickPullRequestAction(pullRequest);
    if (!key) return;
    const action = PULL_REQUEST_ACTIONS[key];
    if (action.requiresAllowedAuthor && !isLaunchAllowed(pullRequest)) {
        vscode.window.showWarningMessage(`PR #${pullRequest.number} の作成者（${pullRequest.authorAssociation}）は「${action.label.replace(/^\$\([^)]*\) /, '')}」の対象外です。`);
        return;
    }
    const workspace = await preparePullRequestWorkspace(pullRequest, target.folder, onWorkspacesChanged);
    if (!workspace) return;

    // レビュー用テンプレートには第三者が書ける PR タイトルを入れない想定だが、{title} を使う設定も許す
    const prompt = launcher.expandTemplate(getConfig().get(action.templateKey), {
        repo: repository.nameWithOwner,
        number: pullRequest.number,
        title: pullRequest.title,
        url: pullRequest.url,
        branch: workspace.branch,
        workspace: `${workspace.name}（${workspace.path}）`,
    });
    await launcher.launchSession(context, workspace.path, prompt);
}

module.exports = { startIssue, startPullRequest };
