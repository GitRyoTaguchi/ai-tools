const github = require('./github');
const workspaces = require('./workspaces');

/**
 * ワークスペースフォルダから GitHub のリポジトリを集める。
 * 同じリポジトリのフォルダ（メインと worktree など）は 1 つにまとめ、gh・git を実行する代表フォルダを決める。
 * VSCode の API には依存しない（テストで直接呼ぶため）。
 */

/** gh・git を同時に実行するリポジトリ数の上限 */
const MAX_PARALLEL = 4;

/**
 * 配列の要素ごとに非同期処理を実行する。同時に動かすのは limit 個まで。結果は入力と同じ順に返す。
 * @template T, R
 * @param {T[]} items
 * @param {number} limit
 * @param {(item: T, index: number) => Promise<R>} task
 * @returns {Promise<R[]>}
 */
async function mapWithLimit(items, limit, task) {
    const results = new Array(items.length);
    let next = 0;
    const worker = async () => {
        while (next < items.length) {
            const index = next++;
            results[index] = await task(items[index], index);
        }
    };
    await Promise.all(Array.from({ length: Math.min(limit, items.length) }, worker));
    return results;
}

/**
 * フォルダごとの解決結果を、リポジトリごとにまとめる。並び順はフォルダの順（最初に出てきた位置）。
 * 代表フォルダは、メインの worktree のフォルダが開かれていればそれ、無ければ最初に出てきたフォルダ。
 * @param {{folder: string, repository: object|null, mainWorktree: string|null}[]} resolved repository が null のフォルダは除く
 * @returns {{key: string, repository: object, folder: string, folders: string[]}[]}
 */
function groupByRepository(resolved) {
    const groups = new Map();
    for (const entry of resolved) {
        if (!entry.repository) continue;
        const key = entry.repository.nameWithOwner.toLowerCase();
        if (!groups.has(key)) groups.set(key, { key, repository: entry.repository, folders: [], mainWorktrees: [] });
        const group = groups.get(key);
        group.folders.push(entry.folder);
        if (entry.mainWorktree) group.mainWorktrees.push(entry.mainWorktree);
    }
    return Array.from(groups.values(), group => {
        const main = group.folders.find(folder => group.mainWorktrees.some(mainPath => workspaces.isSamePath(mainPath, folder)));
        return { key: group.key, repository: group.repository, folder: main || group.folders[0], folders: group.folders };
    });
}

/**
 * 非表示に設定したリポジトリを除く。比較は大文字小文字を区別しない。
 * @param {{key: string}[]} repositories groupByRepository の結果
 * @param {string[]} hidden owner/name の配列
 */
function filterHidden(repositories, hidden) {
    const hiddenKeys = new Set((hidden || []).filter(name => typeof name === 'string').map(name => name.trim().toLowerCase()));
    return repositories.filter(repository => !hiddenKeys.has(repository.key));
}

/**
 * 1 つのフォルダの GitHub リポジトリとメインの worktree を調べる。GitHub のリポジトリでなければ repository は null。
 * @param {string} folder
 * @returns {Promise<{folder: string, repository: object|null, mainWorktree: string|null, error: string|null}>}
 */
async function resolveFolder(folder) {
    try {
        const repository = await github.resolveRepository(folder);
        let mainWorktree = null;
        try {
            mainWorktree = await workspaces.getMainWorktreePath(folder);
        } catch {
            mainWorktree = null;
        }
        return { folder, repository, mainWorktree, error: null };
    } catch (error) {
        return { folder, repository: null, mainWorktree: null, error: error.message };
    }
}

/**
 * フォルダの一覧から GitHub のリポジトリを集める。解決結果はフォルダごとに cache へ入れ、次回は gh を呼ばない。
 * @param {string[]} folders ワークスペースフォルダのパス（順番どおり）
 * @param {Map<string, object>} cache フォルダのパス → resolveFolder の結果
 * @returns {Promise<{repositories: object[], skipped: {folder: string, error: string}[]}>}
 */
async function collectRepositories(folders, cache) {
    const resolved = await mapWithLimit(folders, MAX_PARALLEL, async folder => {
        if (!cache.has(folder)) cache.set(folder, await resolveFolder(folder));
        return cache.get(folder);
    });
    return {
        repositories: groupByRepository(resolved),
        skipped: resolved.filter(entry => !entry.repository).map(entry => ({ folder: entry.folder, error: entry.error })),
    };
}

module.exports = { MAX_PARALLEL, mapWithLimit, groupByRepository, filterHidden, collectRepositories };
