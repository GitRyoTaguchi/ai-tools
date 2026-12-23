const vscode = require('vscode');
const { readPresentation } = require('./catalog');

/**
 * リポジトリの拡張とインストール済みの拡張を突き合わせ、ツール管理ビューに出す状態を判定する。
 */

/** 手作業でコピーしていた頃の publisher。同じ name でこの publisher の拡張は旧 ID として片付け対象にする */
const LEGACY_PUBLISHER = 'local';

/** 状態の種類 */
const State = Object.freeze({
    notInstalled: 'notInstalled',
    upToDate: 'upToDate',
    updateAvailable: 'updateAvailable',
    orphaned: 'orphaned',
});

/**
 * "1.2.3" 形式のバージョンを比べ、a が新しければ正、古ければ負、同じなら 0 を返す。プレリリース部分は無視する。
 */
function compareVersions(a, b) {
    const partsA = String(a).split('-')[0].split('.').map(Number);
    const partsB = String(b).split('-')[0].split('.').map(Number);
    for (let i = 0; i < Math.max(partsA.length, partsB.length); i++) {
        const diff = (partsA[i] || 0) - (partsB[i] || 0);
        if (diff !== 0) return diff;
    }
    return 0;
}

/**
 * 拡張の有効/無効の設定値を返す。設定を宣言していない拡張は常に有効として扱う。
 * @param {string|null} enabledSetting 有効/無効の設定キー
 */
function isToolEnabled(enabledSetting) {
    if (!enabledSetting) return true;
    return vscode.workspace.getConfiguration().get(enabledSetting, true) !== false;
}

/**
 * リポジトリの拡張 1 つの状態を判定する。
 * @param {object} tool catalog.scanTools の要素
 * @param {Map<string, {action: string, version?: string}>} pendingActions 再読み込み待ちの操作（拡張 ID の小文字 → 操作）
 */
function evaluateTool(tool, pendingActions) {
    const installed = vscode.extensions.getExtension(tool.id);
    const installedVersion = installed ? installed.packageJSON.version : null;

    let state;
    if (!installedVersion) {
        state = State.notInstalled;
    } else if (compareVersions(tool.version, installedVersion) > 0) {
        state = State.updateAvailable;
    } else {
        state = State.upToDate;
    }

    return {
        ...tool,
        state,
        installedVersion,
        enabled: installedVersion ? isToolEnabled(tool.enabledSetting) : true,
        pending: resolvePending(tool.id, installedVersion, pendingActions),
    };
}

/**
 * 再読み込み待ちの操作がまだ反映されていなければ返す。反映済みなら記録から消して null を返す。
 */
function resolvePending(id, installedVersion, pendingActions) {
    const key = id.toLowerCase();
    const pending = pendingActions.get(key);
    if (!pending) return null;
    const applied = pending.action === 'uninstall'
        ? !installedVersion
        : installedVersion === pending.version;
    if (applied) {
        pendingActions.delete(key);
        return null;
    }
    return pending.action;
}

/**
 * インストール済みだがリポジトリに無い管理対象の拡張（aiTools フィールドを持つもの）を返す。
 * @param {Set<string>} repositoryIds リポジトリにある拡張 ID（小文字）
 */
function findOrphans(repositoryIds, pendingActions) {
    return vscode.extensions.all
        .filter(extension => extension.packageJSON.aiTools && !repositoryIds.has(extension.id.toLowerCase()))
        .map(extension => {
            const manifest = extension.packageJSON;
            const meta = manifest.aiTools;
            return {
                ...readPresentation(extension.extensionPath, manifest),
                id: extension.id,
                name: manifest.name,
                displayName: manifest.displayName || manifest.name,
                description: manifest.description || '',
                version: null,
                folderPath: null,
                category: meta.category || '',
                order: Number.MAX_SAFE_INTEGER,
                enabledSetting: typeof meta.enabledSetting === 'string' ? meta.enabledSetting : null,
                state: State.orphaned,
                installedVersion: manifest.version,
                enabled: isToolEnabled(meta.enabledSetting),
                pending: resolvePending(extension.id, manifest.version, pendingActions),
            };
        });
}

/**
 * リポジトリの拡張と同じ name を持つ旧 publisher（local）の拡張を返す。
 * @param {object[]} tools catalog.scanTools の結果
 * @returns {{id: string, displayName: string, toolId: string}[]}
 */
function findLegacyExtensions(tools) {
    const toolIdByName = new Map(tools.map(tool => [tool.name, tool.id]));
    return vscode.extensions.all
        .filter(extension => extension.packageJSON.publisher === LEGACY_PUBLISHER
            && toolIdByName.has(extension.packageJSON.name))
        .map(extension => ({
            id: extension.id,
            displayName: extension.packageJSON.displayName || extension.packageJSON.name,
            toolId: toolIdByName.get(extension.packageJSON.name),
        }));
}

/**
 * ツール管理ビューに出す全エントリ（リポジトリの拡張 + リポジトリに無い拡張）を返す。
 * @param {object[]} tools catalog.scanTools の結果
 * @param {Map<string, {action: string, version?: string}>} pendingActions 再読み込み待ちの操作
 */
function evaluateAll(tools, pendingActions) {
    const entries = tools.map(tool => evaluateTool(tool, pendingActions));
    const repositoryIds = new Set(tools.map(tool => tool.id.toLowerCase()));
    return entries.concat(findOrphans(repositoryIds, pendingActions));
}

module.exports = { State, evaluateAll, findLegacyExtensions };
