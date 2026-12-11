const { execFile } = require('child_process');

/**
 * gh CLI のラッパー。
 * 認証は gh に任せ、データはすべて GraphQL（gh api graphql）で取る。
 * gh issue list の --json には authorAssociation が無く「対応」ボタンの判定ができないため。
 */

/** 一覧で取得する最大件数（Issue / PR それぞれ） */
const ITEM_LIMIT = 50;

/** gh の出力上限。詳細取得で本文やコメントが多い場合に備えて大きめに取る */
const MAX_BUFFER_BYTES = 32 * 1024 * 1024;

const LIST_QUERY = `
query($issueQuery: String!, $pullRequestQuery: String!, $limit: Int!) {
  issues: search(query: $issueQuery, type: ISSUE, first: $limit) {
    issueCount
    nodes {
      ... on Issue {
        number title state url updatedAt authorAssociation
        author { login }
        labels(first: 20) { nodes { name } }
        assignees(first: 10) { nodes { login } }
        bodyText
      }
    }
  }
  pullRequests: search(query: $pullRequestQuery, type: ISSUE, first: $limit) {
    issueCount
    nodes {
      ... on PullRequest {
        number title state url updatedAt authorAssociation isDraft headRefName baseRefName reviewDecision
        author { login }
        labels(first: 20) { nodes { name } }
        assignees(first: 10) { nodes { login } }
        commits(last: 1) { nodes { commit { statusCheckRollup { state } } } }
        reviewThreads(first: 100) { nodes { isResolved } }
      }
    }
  }
}`;

const DETAIL_QUERY = `
query($owner: String!, $name: String!, $number: Int!) {
  repository(owner: $owner, name: $name) {
    issueOrPullRequest(number: $number) {
      __typename
      ... on Issue {
        number title state url createdAt authorAssociation bodyHTML
        author { login }
        labels(first: 20) { nodes { name } }
        assignees(first: 10) { nodes { login } }
        comments(first: 100) { nodes { author { login } authorAssociation bodyHTML createdAt url } }
      }
      ... on PullRequest {
        number title state url createdAt authorAssociation bodyHTML isDraft headRefName baseRefName reviewDecision
        author { login }
        labels(first: 20) { nodes { name } }
        assignees(first: 10) { nodes { login } }
        comments(first: 100) { nodes { author { login } authorAssociation bodyHTML createdAt url } }
        reviews(first: 50) { nodes { author { login } state bodyHTML submittedAt url } }
        reviewThreads(first: 100) {
          nodes {
            isResolved path line originalLine
            comments(first: 30) { nodes { author { login } bodyHTML createdAt url } }
          }
        }
        commits(last: 1) {
          nodes {
            commit {
              statusCheckRollup {
                state
                contexts(first: 50) {
                  nodes {
                    __typename
                    ... on CheckRun { name status conclusion detailsUrl }
                    ... on StatusContext { context state targetUrl }
                  }
                }
              }
            }
          }
        }
      }
    }
  }
}`;

/** gh 実行時のエラー。gh が見つからない場合は notInstalled が true になる */
class GhError extends Error {
    /**
     * @param {string} message 利用者に見せるメッセージ
     * @param {boolean} notInstalled gh が PATH に無いとき true
     */
    constructor(message, notInstalled = false) {
        super(message);
        this.notInstalled = notInstalled;
    }
}

/** gh を cwd で実行して標準出力を返す。失敗時は stderr を含む GhError を投げる */
function runGh(args, cwd) {
    return new Promise((resolve, reject) => {
        execFile('gh', args, { cwd, maxBuffer: MAX_BUFFER_BYTES, windowsHide: true }, (error, stdout, stderr) => {
            if (!error) {
                resolve(stdout);
                return;
            }
            if (error.code === 'ENOENT') {
                reject(new GhError('gh CLI が見つかりません。インストールして `gh auth login` を実行してください。', true));
                return;
            }
            reject(new GhError((stderr || error.message).trim()));
        });
    });
}

/**
 * GraphQL クエリを実行して data を返す。
 * 文字列変数は -f（@ をファイル指定と解釈させない）、数値変数は -F で渡す。
 */
async function runGraphQL(query, stringVariables, numberVariables, cwd) {
    const args = ['api', 'graphql', '-f', `query=${query}`];
    for (const [key, value] of Object.entries(stringVariables)) args.push('-f', `${key}=${value}`);
    for (const [key, value] of Object.entries(numberVariables)) args.push('-F', `${key}=${value}`);
    const response = JSON.parse(await runGh(args, cwd));
    if (response.errors && response.errors.length > 0) {
        throw new GhError(response.errors.map(e => e.message).join('\n'));
    }
    return response.data;
}

/** cwd のリポジトリの owner/name と既定ブランチを返す。GitHub リポジトリでなければ GhError を投げる */
async function resolveRepository(cwd) {
    const output = await runGh(['repo', 'view', '--json', 'nameWithOwner,defaultBranchRef,url'], cwd);
    const json = JSON.parse(output);
    const [owner, name] = json.nameWithOwner.split('/');
    return {
        owner,
        name,
        nameWithOwner: json.nameWithOwner,
        defaultBranch: (json.defaultBranchRef && json.defaultBranchRef.name) || 'main',
        url: json.url,
    };
}

/** ラベル名を検索クエリ用に引用符で囲む（空白を含むラベルに対応） */
function quoteLabel(label) {
    return `label:"${label.replace(/"/g, '')}"`;
}

/** フィルタから Issue / PR の検索クエリ文字列を組み立てる */
function buildSearchQueries(repository, filter) {
    const common = [`repo:${repository.nameWithOwner}`];
    if (filter.state === 'open') common.push('is:open');
    if (filter.state === 'closed') common.push('is:closed');
    for (const label of filter.labels) common.push(quoteLabel(label));
    if (filter.text) common.push(filter.text);
    common.push('sort:updated-desc');

    const issueTerms = ['is:issue', ...common];
    if (filter.assignee === 'me') issueTerms.push('assignee:@me');
    if (filter.assignee === 'none') issueTerms.push('no:assignee');

    const pullRequestTerms = ['is:pr', ...common];
    if (filter.pullRequestScope === 'mine') pullRequestTerms.push('author:@me');
    if (filter.pullRequestScope === 'reviewRequested') pullRequestTerms.push('review-requested:@me');
    if (!filter.includeDraft) pullRequestTerms.push('draft:false');

    return { issueQuery: issueTerms.join(' '), pullRequestQuery: pullRequestTerms.join(' ') };
}

/** GraphQL の connection（{ nodes: [...] }）から nodes を取り出す。null なら空配列 */
function nodesOf(connection) {
    return (connection && connection.nodes) || [];
}

/** 作成者ノードからログイン名を返す。アカウント削除済みなら代わりの表示名 */
function loginOf(actor) {
    return actor ? actor.login : '(削除済みユーザー)';
}

/** 一覧用の Issue ノードを扱いやすい形に変換する */
function toIssueSummary(node) {
    return {
        kind: 'issue',
        number: node.number,
        title: node.title,
        state: node.state,
        url: node.url,
        updatedAt: node.updatedAt,
        authorAssociation: node.authorAssociation,
        author: loginOf(node.author),
        labels: nodesOf(node.labels).map(l => l.name),
        assignees: nodesOf(node.assignees).map(a => a.login),
        bodyText: node.bodyText || '',
    };
}

/** 一覧用の PR ノードを扱いやすい形に変換する */
function toPullRequestSummary(node) {
    const lastCommit = nodesOf(node.commits)[0];
    const rollup = lastCommit && lastCommit.commit.statusCheckRollup;
    return {
        kind: 'pullRequest',
        number: node.number,
        title: node.title,
        state: node.state,
        url: node.url,
        updatedAt: node.updatedAt,
        authorAssociation: node.authorAssociation,
        author: loginOf(node.author),
        labels: nodesOf(node.labels).map(l => l.name),
        assignees: nodesOf(node.assignees).map(a => a.login),
        isDraft: node.isDraft,
        headRefName: node.headRefName,
        baseRefName: node.baseRefName,
        reviewDecision: node.reviewDecision,
        checkState: rollup ? rollup.state : null,
        unresolvedThreadCount: nodesOf(node.reviewThreads).filter(t => !t.isResolved).length,
    };
}

/** フィルタに合う Issue と PR を 1 回の gh 呼び出しでまとめて取得する */
async function listItems(repository, filter, cwd) {
    const { issueQuery, pullRequestQuery } = buildSearchQueries(repository, filter);
    const data = await runGraphQL(LIST_QUERY, { issueQuery, pullRequestQuery }, { limit: ITEM_LIMIT }, cwd);
    return {
        issues: data.issues.nodes.filter(n => n.number !== undefined).map(toIssueSummary),
        issueTotal: data.issues.issueCount,
        pullRequests: data.pullRequests.nodes.filter(n => n.number !== undefined).map(toPullRequestSummary),
        pullRequestTotal: data.pullRequests.issueCount,
    };
}

/** CheckRun / StatusContext を共通の { name, state, url } に揃える */
function toCheck(context) {
    if (context.__typename === 'CheckRun') {
        return { name: context.name, state: context.conclusion || context.status, url: context.detailsUrl };
    }
    return { name: context.context, state: context.state, url: context.targetUrl };
}

/** Issue / PR の詳細（本文・コメント・レビュー・チェック）を取得する。番号が無ければ GhError を投げる */
async function getItemDetail(repository, number, cwd) {
    const data = await runGraphQL(DETAIL_QUERY, { owner: repository.owner, name: repository.name }, { number }, cwd);
    const node = data.repository.issueOrPullRequest;
    if (!node) throw new GhError(`#${number} が見つかりません`);

    const detail = {
        kind: node.__typename === 'PullRequest' ? 'pullRequest' : 'issue',
        number: node.number,
        title: node.title,
        state: node.state,
        url: node.url,
        createdAt: node.createdAt,
        authorAssociation: node.authorAssociation,
        author: loginOf(node.author),
        bodyHTML: node.bodyHTML,
        labels: nodesOf(node.labels).map(l => l.name),
        assignees: nodesOf(node.assignees).map(a => a.login),
        comments: nodesOf(node.comments).map(c => ({
            author: loginOf(c.author),
            bodyHTML: c.bodyHTML,
            createdAt: c.createdAt,
            url: c.url,
        })),
    };
    if (detail.kind === 'issue') return detail;

    const lastCommit = nodesOf(node.commits)[0];
    const rollup = lastCommit && lastCommit.commit.statusCheckRollup;
    return Object.assign(detail, {
        isDraft: node.isDraft,
        headRefName: node.headRefName,
        baseRefName: node.baseRefName,
        reviewDecision: node.reviewDecision,
        checkState: rollup ? rollup.state : null,
        checks: rollup ? nodesOf(rollup.contexts).map(toCheck) : [],
        reviews: nodesOf(node.reviews).map(r => ({
            author: loginOf(r.author),
            state: r.state,
            bodyHTML: r.bodyHTML,
            submittedAt: r.submittedAt,
            url: r.url,
        })),
        reviewThreads: nodesOf(node.reviewThreads).map(t => ({
            isResolved: t.isResolved,
            path: t.path,
            line: t.line || t.originalLine,
            comments: nodesOf(t.comments).map(c => ({
                author: loginOf(c.author),
                bodyHTML: c.bodyHTML,
                createdAt: c.createdAt,
                url: c.url,
            })),
        })),
        unresolvedThreadCount: nodesOf(node.reviewThreads).filter(t => !t.isResolved).length,
    });
}

/** PR のブランチを cwd のワークスペースに checkout する */
async function checkoutPullRequest(number, cwd) {
    await runGh(['pr', 'checkout', String(number)], cwd);
}

module.exports = {
    GhError,
    resolveRepository,
    listItems,
    getItemDetail,
    checkoutPullRequest,
};
