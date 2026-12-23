const vscode = require('vscode');
const crypto = require('crypto');
const github = require('./github');
const { isInside } = require('./workspaces');
const { isLaunchAllowed, isCheckFailed, formatDateTime, CHECK_LABELS, REVIEW_LABELS } = require('./treeProvider');

/**
 * Issue / PR の詳細を表示する Webview。パネルは 1 枚を使い回す。
 * 本文は GitHub がサニタイズ済みの bodyHTML を使い、CSP で自前の nonce 付きスクリプト以外を禁止する。
 */

const VIEW_TYPE = 'githubIssueLauncher.detail';

const REVIEW_STATE_LABELS = {
    APPROVED: '承認',
    CHANGES_REQUESTED: '変更要求',
    COMMENTED: 'コメント',
    DISMISSED: '却下',
    PENDING: '保留中',
};

/** HTML 特殊文字をエスケープする */
function escapeHtml(text) {
    return String(text)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

/** ボタン 1 つ分の HTML。data-* はスクリプトがそのまま postMessage する */
function button(label, data) {
    const attributes = Object.entries(data).map(([key, value]) => `data-${key}="${escapeHtml(value)}"`).join(' ');
    return `<button ${attributes}>${escapeHtml(label)}</button>`;
}

/** コメント 1 件分の HTML（作成者・日時・本文） */
function renderComment(author, createdAt, bodyHTML, extraHeader = '') {
    return `<article class="comment">
<header><strong>${escapeHtml(author)}</strong> <span class="muted">${escapeHtml(formatDateTime(createdAt))}</span>${extraHeader}</header>
<div class="markdown-body">${bodyHTML || '<p class="muted">(本文なし)</p>'}</div>
</article>`;
}

/** 上部の操作ボタン群の HTML */
function renderActions(detail) {
    const buttons = [];
    const allowed = isLaunchAllowed(detail);
    if (detail.kind === 'issue') {
        if (allowed) buttons.push(button('対応', { action: 'startIssue' }));
    } else {
        if (allowed) buttons.push(button('レビュー指摘に対応', { action: 'startPullRequest', key: 'fix' }));
        buttons.push(button('レビューする', { action: 'startPullRequest', key: 'review' }));
        if (allowed && isCheckFailed(detail)) buttons.push(button('CI 失敗を直す', { action: 'startPullRequest', key: 'ciFix' }));
    }
    buttons.push(button('ブラウザで開く', { action: 'openExternal' }));
    buttons.push(button('再読み込み', { action: 'reload' }));
    const note = allowed ? '' : `<span class="muted">作成者（${escapeHtml(detail.authorAssociation)}）が対象外のため、修正系のボタンは出していません</span>`;
    return `<div class="actions">${buttons.join('')}${note}</div>`;
}

/** PR 固有の節（ブランチ・CI・レビュー・インラインコメント）の HTML */
function renderPullRequestSections(detail) {
    const checks = detail.checks.length === 0
        ? '<p class="muted">チェックなし</p>'
        : `<ul class="checks">${detail.checks.map(check => `<li class="check-${escapeHtml(String(check.state).toLowerCase())}">
${escapeHtml(check.state)} — ${check.url ? `<a href="${escapeHtml(check.url)}">${escapeHtml(check.name)}</a>` : escapeHtml(check.name)}</li>`).join('')}</ul>`;

    const reviews = detail.reviews.filter(r => r.bodyHTML || r.state !== 'COMMENTED');
    const reviewHtml = reviews.length === 0
        ? '<p class="muted">レビューなし</p>'
        : reviews.map(r => renderComment(r.author, r.submittedAt, r.bodyHTML,
            ` <span class="badge">${escapeHtml(REVIEW_STATE_LABELS[r.state] || r.state)}</span>`)).join('');

    const threads = detail.reviewThreads.length === 0
        ? '<p class="muted">インラインコメントなし</p>'
        : detail.reviewThreads.map(thread => `<section class="thread${thread.isResolved ? ' resolved' : ''}">
<header>${button(`${thread.path}${thread.line ? `:${thread.line}` : ''}`, { action: 'openFile', path: thread.path, line: thread.line || 1 })}
<span class="badge">${thread.isResolved ? '解決済み' : '未解決'}</span></header>
${thread.comments.map(c => renderComment(c.author, c.createdAt, c.bodyHTML)).join('')}
</section>`).join('');

    return `<p>ブランチ: <code>${escapeHtml(detail.headRefName)}</code> → <code>${escapeHtml(detail.baseRefName)}</code>
${detail.isDraft ? ' <span class="badge">Draft</span>' : ''}
 · CI: ${escapeHtml(CHECK_LABELS[detail.checkState] || 'なし')}
 · レビュー: ${escapeHtml(REVIEW_LABELS[detail.reviewDecision] || '-')}</p>
<h2>CI チェック</h2>${checks}
<h2>レビュー</h2>${reviewHtml}
<h2>インラインレビューコメント（未解決 ${detail.unresolvedThreadCount}）</h2>${threads}`;
}

/** 詳細全体の HTML を組み立てる */
function renderHtml(webview, extensionUri, detail) {
    const nonce = crypto.randomBytes(16).toString('base64');
    const styleUri = webview.asWebviewUri(vscode.Uri.joinPath(extensionUri, 'media', 'detail.css'));
    const scriptUri = webview.asWebviewUri(vscode.Uri.joinPath(extensionUri, 'media', 'detail.js'));
    const csp = [
        "default-src 'none'",
        `img-src ${webview.cspSource} https: data:`,
        `style-src ${webview.cspSource}`,
        `script-src 'nonce-${nonce}'`,
    ].join('; ');
    const meta = [
        `${detail.state}`,
        `作成者: ${detail.author}（${detail.authorAssociation}）`,
        `作成: ${formatDateTime(detail.createdAt)}`,
        detail.labels.length > 0 ? `ラベル: ${detail.labels.join(', ')}` : '',
        detail.assignees.length > 0 ? `担当: ${detail.assignees.join(', ')}` : '',
    ].filter(s => s).map(escapeHtml).join(' · ');
    const comments = detail.comments.length === 0
        ? '<p class="muted">コメントなし</p>'
        : detail.comments.map(c => renderComment(c.author, c.createdAt, c.bodyHTML)).join('');

    return `<!DOCTYPE html>
<html lang="ja">
<head>
<meta charset="UTF-8">
<meta http-equiv="Content-Security-Policy" content="${csp}">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<link rel="stylesheet" href="${styleUri}">
</head>
<body>
<h1>#${detail.number} ${escapeHtml(detail.title)}</h1>
<p class="muted">${meta}</p>
${renderActions(detail)}
${detail.kind === 'pullRequest' ? renderPullRequestSections(detail) : ''}
<h2>本文</h2>
${renderComment(detail.author, detail.createdAt, detail.bodyHTML)}
<h2>コメント（${detail.comments.length}）</h2>
${comments}
<script nonce="${nonce}" src="${scriptUri}"></script>
</body>
</html>`;
}

/** 読み込み中・エラー表示用の簡易 HTML */
function renderMessageHtml(message) {
    return `<!DOCTYPE html><html lang="ja"><head><meta charset="UTF-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'"></head>
<body><p>${escapeHtml(message)}</p></body></html>`;
}

/** 詳細 Webview パネルの管理と、パネル上のボタンの処理 */
class DetailPanel {
    /**
     * @param {vscode.ExtensionContext} context media の読み込みに使う
     * @param {object} handlers ボタンから呼ぶ処理 { startIssue(detail, target), startPullRequest(detail, target, key) }
     */
    constructor(context, handlers) {
        this.context = context;
        this.handlers = handlers;
        /** @type {vscode.WebviewPanel | null} */
        this.panel = null;
        /** 表示中の詳細。ボタンの処理対象になる */
        this.detail = null;
        /** 表示中の番号。読み込み中に別の番号が開かれたら古い結果を捨てるために使う */
        this.number = null;
        /** 表示中の項目のリポジトリと、gh・git を実行するフォルダ { key, repository, folder } */
        this.target = null;
    }

    /**
     * 番号の詳細を取得して表示する（パネルが無ければ作る）。
     * @param {number} number Issue / PR の番号
     * @param {{key: string, repository: object, folder: string}} target 項目のリポジトリ
     */
    async show(number, target) {
        this.ensurePanel();
        this.number = number;
        this.target = target;
        this.detail = null;
        this.panel.title = `${target.repository.name} #${number}`;
        this.panel.webview.html = renderMessageHtml(`#${number} を読み込み中…`);
        this.panel.reveal();
        try {
            const detail = await github.getItemDetail(target.repository, number, target.folder);
            if (this.number !== number || this.target !== target || !this.panel) return;
            this.detail = detail;
            this.panel.title = `${target.repository.name} #${detail.number} ${detail.title}`;
            this.panel.webview.html = renderHtml(this.panel.webview, this.context.extensionUri, detail);
        } catch (error) {
            if (this.number !== number || this.target !== target || !this.panel) return;
            this.panel.webview.html = renderMessageHtml(`読み込みに失敗しました: ${error.message}`);
        }
    }

    /** パネルが無ければ作り、メッセージの受け口を登録する */
    ensurePanel() {
        if (this.panel) return;
        this.panel = vscode.window.createWebviewPanel(VIEW_TYPE, '詳細', vscode.ViewColumn.Active, {
            enableScripts: true,
            localResourceRoots: [vscode.Uri.joinPath(this.context.extensionUri, 'media')],
        });
        this.panel.onDidDispose(() => {
            this.panel = null;
            this.detail = null;
        });
        this.panel.webview.onDidReceiveMessage(message => this.handleMessage(message));
    }

    /** Webview のボタンからのメッセージを処理する */
    async handleMessage(message) {
        switch (message.action) {
            case 'openExternal':
                if (this.detail) vscode.env.openExternal(vscode.Uri.parse(this.detail.url));
                return;
            case 'reload':
                if (this.number !== null && this.target) this.show(this.number, this.target);
                return;
            case 'openFile':
                await this.openFile(message.path, Number(message.line));
                return;
            case 'startIssue':
                if (this.detail) await this.handlers.startIssue(this.detail, this.target);
                return;
            case 'startPullRequest':
                if (this.detail) await this.handlers.startPullRequest(this.detail, this.target, message.key);
                return;
        }
    }

    /** レビューコメントのファイルをリポジトリ内で開き、該当行を選択する。無ければエラー表示 */
    async openFile(relativePath, line) {
        if (!this.target) return;
        const root = vscode.Uri.file(this.target.folder);
        const target = vscode.Uri.joinPath(root, relativePath);
        // パスに .. を含めてリポジトリ外を開かせない
        if (!isInside(target.fsPath, root.fsPath)) return;
        try {
            const document = await vscode.workspace.openTextDocument(target);
            const position = new vscode.Position(Math.max(0, line - 1), 0);
            await vscode.window.showTextDocument(document, {
                viewColumn: vscode.ViewColumn.Beside,
                selection: new vscode.Range(position, position),
            });
        } catch {
            vscode.window.showErrorMessage(`${relativePath} を開けませんでした（このワークスペースに無い可能性があります）。`);
        }
    }

    /** パネルを閉じる */
    dispose() {
        if (this.panel) this.panel.dispose();
    }
}

module.exports = { DetailPanel };
