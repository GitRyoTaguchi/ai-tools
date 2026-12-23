const assert = require('node:assert/strict');
const path = require('path');
const test = require('node:test');
const repositories = require('../vscode-extensions/github-issue-launcher/repositories');

/** テスト用のリポジトリ情報を作る */
function repo(nameWithOwner) {
    const [owner, name] = nameWithOwner.split('/');
    return { owner, name, nameWithOwner, defaultBranch: 'main', url: `https://github.com/${nameWithOwner}` };
}

const ROOT = path.resolve(path.sep, 'work');
const GAME = path.join(ROOT, 'game');
const GAME_WORKTREE = path.join(ROOT, 'game-worktree1');
const CORE = path.join(ROOT, 'core');
const TOOLS = path.join(ROOT, 'tools');
const HOME = path.join(ROOT, 'home');

test('同時に動かす数を守り、結果は入力の順に返す', async () => {
    let running = 0;
    let peak = 0;
    const results = await repositories.mapWithLimit([5, 1, 4, 2, 3, 6], 2, async (value, index) => {
        running++;
        peak = Math.max(peak, running);
        await new Promise(resolve => setTimeout(resolve, value));
        running--;
        return `${index}:${value}`;
    });
    assert.equal(peak, 2);
    assert.deepEqual(results, ['0:5', '1:1', '2:4', '3:2', '4:3', '5:6']);
    assert.deepEqual(await repositories.mapWithLimit([], 4, async () => 1), []);
});

test('同じリポジトリのフォルダをまとめ、メインの worktree を代表フォルダにする', () => {
    const grouped = repositories.groupByRepository([
        { folder: GAME_WORKTREE, repository: repo('Owner/Game'), mainWorktree: GAME },
        { folder: CORE, repository: repo('owner/core'), mainWorktree: CORE },
        { folder: HOME, repository: null, mainWorktree: null },
        { folder: GAME, repository: repo('owner/game'), mainWorktree: GAME },
        { folder: TOOLS, repository: repo('owner/tools'), mainWorktree: null },
    ]);
    assert.deepEqual(grouped.map(group => [group.key, group.folder, group.folders]), [
        ['owner/game', GAME, [GAME_WORKTREE, GAME]],
        ['owner/core', CORE, [CORE]],
        ['owner/tools', TOOLS, [TOOLS]],
    ]);
});

test('メインの worktree が開かれていなければ、最初に出てきたフォルダを代表にする', () => {
    const second = path.join(ROOT, 'game-worktree2');
    const grouped = repositories.groupByRepository([
        { folder: GAME_WORKTREE, repository: repo('owner/game'), mainWorktree: GAME },
        { folder: second, repository: repo('owner/game'), mainWorktree: GAME },
    ]);
    assert.equal(grouped.length, 1);
    assert.equal(grouped[0].folder, GAME_WORKTREE);
});

test('非表示のリポジトリを大文字小文字を区別せずに除く', () => {
    const grouped = repositories.groupByRepository([
        { folder: GAME, repository: repo('owner/game'), mainWorktree: null },
        { folder: CORE, repository: repo('owner/core'), mainWorktree: null },
    ]);
    assert.deepEqual(repositories.filterHidden(grouped, [' Owner/Core ']).map(group => group.key), ['owner/game']);
    assert.equal(repositories.filterHidden(grouped, undefined).length, 2);
    assert.equal(repositories.filterHidden(grouped, [null, 1]).length, 2);
});

test('解決済みのフォルダは gh を呼ばずにキャッシュから集め、読めなかったフォルダを返す', async () => {
    const cache = new Map([
        [GAME, { folder: GAME, repository: repo('owner/game'), mainWorktree: GAME, error: null }],
        [HOME, { folder: HOME, repository: null, mainWorktree: null, error: 'not a git repository' }],
        [CORE, { folder: CORE, repository: repo('owner/core'), mainWorktree: CORE, error: null }],
    ]);
    const collected = await repositories.collectRepositories([GAME, HOME, CORE], cache);
    assert.deepEqual(collected.repositories.map(group => group.key), ['owner/game', 'owner/core']);
    assert.deepEqual(collected.skipped, [{ folder: HOME, error: 'not a git repository' }]);
});
