const { execFile } = require('child_process');
const fs = require('fs');
const path = require('path');
const os = require('os');

/**
 * メイン / worktree のワークスペース一覧と「空き」判定、ブランチ操作。
 * 空き = 未コミット変更なし ＋ 動作中の Claude セッションなし ＋ 待機ブランチにいる。
 */

/** git 実行時のエラー。stderr をそのままメッセージにする */
class GitError extends Error {}

/** git を cwd で実行して標準出力を返す。失敗時は GitError を投げる */
function runGit(args, cwd) {
    return new Promise((resolve, reject) => {
        execFile('git', args, { cwd, maxBuffer: 16 * 1024 * 1024, windowsHide: true }, (error, stdout, stderr) => {
            if (error) {
                reject(new GitError(`git ${args.join(' ')}: ${(stderr || error.message).trim()}`));
                return;
            }
            resolve(stdout);
        });
    });
}

/** パスを比較用に正規化する（Windows は大文字小文字を区別しないため小文字化） */
function normalizePath(target) {
    const resolved = path.resolve(target);
    return process.platform === 'win32' ? resolved.toLowerCase() : resolved;
}

/** 2 つのパスが同じ場所を指すか */
function isSamePath(a, b) {
    return normalizePath(a) === normalizePath(b);
}

/** child が parent 自身かその配下か */
function isInside(child, parent) {
    const normalizedChild = normalizePath(child);
    const normalizedParent = normalizePath(parent);
    return normalizedChild === normalizedParent || normalizedChild.startsWith(normalizedParent + path.sep);
}

/** `git worktree list --porcelain` の出力を { path, branch, detached } の配列にする。先頭がメイン */
function parseWorktreeList(output) {
    const entries = [];
    let current = null;
    for (const line of output.split(/\r?\n/)) {
        if (line.startsWith('worktree ')) {
            current = { path: path.resolve(line.slice('worktree '.length)), branch: '', detached: false, bare: false };
            entries.push(current);
        } else if (!current) {
            continue;
        } else if (line.startsWith('branch ')) {
            current.branch = line.slice('branch '.length).replace(/^refs\/heads\//, '');
        } else if (line === 'detached') {
            current.detached = true;
        } else if (line === 'bare') {
            current.bare = true;
        }
    }
    return entries.filter(e => !e.bare);
}

/** `worktree/*` のような glob を正規表現にする。* は / を含まない任意文字列、** は / を含む任意文字列 */
function globToRegExp(pattern) {
    const escaped = pattern.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\?/g, '[^/]');
    return new RegExp(`^${escaped.replace(/\*\*/g, '\u0000').replace(/\*/g, '[^/]*').replace(/\u0000/g, '.*')}$`);
}

/** プロセスが生きているか。権限不足で確認できないだけなら生きているとみなす */
function isProcessAlive(pid) {
    try {
        process.kill(pid, 0);
        return true;
    } catch (e) {
        return e.code === 'EPERM';
    }
}

/**
 * ~/.claude/sessions/<pid>.json から生きている Claude セッションの cwd 一覧を返す。
 * Claude Code の内部仕様なので、ディレクトリが読めなければ null（不明）を返す。
 */
function readLiveSessionDirectories() {
    const dir = path.join(os.homedir(), '.claude', 'sessions');
    let files;
    try {
        files = fs.readdirSync(dir).filter(name => name.endsWith('.json'));
    } catch {
        return null;
    }
    const directories = [];
    for (const file of files) {
        let entry;
        try {
            entry = JSON.parse(fs.readFileSync(path.join(dir, file), 'utf8'));
        } catch {
            continue;
        }
        if (!entry || !entry.cwd) continue;
        // 終了時にファイルが残ることがあるため生存確認は必須
        if (typeof entry.pid === 'number' && !isProcessAlive(entry.pid)) continue;
        directories.push(entry.cwd);
    }
    return directories;
}

/** セッションの cwd を、最も深く一致するワークスペースに割り当てて件数を数える（入れ子の worktree 対策） */
function countSessionsPerWorkspace(workspacePaths, sessionDirectories) {
    const counts = workspacePaths.map(() => 0);
    for (const directory of sessionDirectories) {
        let bestIndex = -1;
        workspacePaths.forEach((workspacePath, index) => {
            if (!isInside(directory, workspacePath)) return;
            if (bestIndex === -1 || workspacePath.length > workspacePaths[bestIndex].length) bestIndex = index;
        });
        if (bestIndex !== -1) counts[bestIndex]++;
    }
    return counts;
}

/** 未コミット変更の件数を返す。フォルダが消えているなどで取れなければ null */
async function countChanges(workspacePath) {
    try {
        const output = await runGit(['status', '--porcelain'], workspacePath);
        return output.split(/\r?\n/).filter(line => line.length > 0).length;
    } catch {
        return null;
    }
}

/**
 * メインの worktree（git worktree list の先頭）のパスを返す。
 * @param {string} cwd リポジトリの中のフォルダ
 */
async function getMainWorktreePath(cwd) {
    const entries = parseWorktreeList(await runGit(['worktree', 'list', '--porcelain'], cwd));
    return entries.length > 0 ? entries[0].path : null;
}

/**
 * repositoryPath を含むリポジトリのメイン＋worktree 一覧を、空き判定付きで返す。
 * @param {string} repositoryPath リポジトリ内の任意のフォルダ
 * @param {string[]} idleBranchPatterns 空きとみなす待機ブランチの glob
 */
async function listWorkspaces(repositoryPath, idleBranchPatterns) {
    const entries = parseWorktreeList(await runGit(['worktree', 'list', '--porcelain'], repositoryPath));
    const idlePatterns = idleBranchPatterns.map(globToRegExp);
    const sessionDirectories = readLiveSessionDirectories();
    const sessionCounts = sessionDirectories
        ? countSessionsPerWorkspace(entries.map(e => e.path), sessionDirectories)
        : entries.map(() => null);
    const changeCounts = await Promise.all(entries.map(e => countChanges(e.path)));

    return entries.map((entry, index) => {
        const changeCount = changeCounts[index];
        const sessionCount = sessionCounts[index];
        const onIdleBranch = !entry.detached && idlePatterns.some(pattern => pattern.test(entry.branch));
        return {
            name: index === 0 ? 'メイン' : path.basename(entry.path),
            path: entry.path,
            isMain: index === 0,
            branch: entry.detached ? '(detached)' : entry.branch,
            detached: entry.detached,
            changeCount,
            sessionCount,
            onIdleBranch,
            // セッション数が不明（null）のときは判定に使わない
            isIdle: changeCount === 0 && !sessionCount && onIdleBranch,
        };
    });
}

/** タイトルから英数字だけを取り出してブランチ名用のスラッグにする。英数字が無ければ空文字 */
function slugify(title) {
    const words = title.toLowerCase().match(/[a-z0-9]+/g) || [];
    return words.join('-').slice(0, 40).replace(/-+$/, '');
}

/**
 * ブランチ名テンプレートを展開する。スラッグが空のときに残る余分な区切り文字は取り除く。
 * @param {string} template 例: feature/issue-{number}-{slug}
 */
function expandBranchTemplate(template, number, title) {
    return template
        .replace(/\{number\}/g, String(number))
        .replace(/\{slug\}/g, slugify(title))
        .replace(/[-_]{2,}/g, '-')
        .replace(/[-_]+(\/|$)/g, '$1')
        .replace(/(^|\/)[-_]+/g, '$1')
        .replace(/\/{2,}/g, '/');
}

/** ブランチ名として git が受け付けるか */
async function isValidBranchName(branch, cwd) {
    try {
        await runGit(['check-ref-format', '--branch', branch], cwd);
        return true;
    } catch {
        return false;
    }
}

/** ローカルにブランチがあるか */
async function branchExists(branch, cwd) {
    try {
        await runGit(['rev-parse', '--verify', '--quiet', `refs/heads/${branch}`], cwd);
        return true;
    } catch {
        return false;
    }
}

/**
 * 作業ブランチに切り替える。既にあれば switch（再開扱い）、無ければ origin/<base> から作る。
 * 返り値は 'created' / 'switched' / 'unchanged'。git が失敗したら GitError を投げる。
 */
async function prepareBranch(workspace, branch, baseBranch) {
    if (workspace.branch === branch) return 'unchanged';
    if (await branchExists(branch, workspace.path)) {
        await runGit(['switch', branch], workspace.path);
        return 'switched';
    }
    await runGit(['fetch', 'origin', baseBranch], workspace.path);
    await runGit(['switch', '--no-track', '-c', branch, `origin/${baseBranch}`], workspace.path);
    return 'created';
}

module.exports = {
    GitError,
    listWorkspaces,
    getMainWorktreePath,
    expandBranchTemplate,
    isValidBranchName,
    prepareBranch,
    isSamePath,
    isInside,
};
