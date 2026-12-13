const fs = require('fs');
const path = require('path');

/**
 * リポジトリの vscode-extensions/ を走査し、管理対象の拡張（package.json に aiTools フィールドを持つもの）を集める。
 * 別のカタログファイルを持たないのは、package.json との二重管理を避けるため。
 */

const EXTENSIONS_FOLDER = 'vscode-extensions';
const DEFAULT_CATEGORY = 'その他';
const DEFAULT_ORDER = 1000;

/**
 * リポジトリの中の拡張フォルダのパスを返す。
 * @param {string} repositoryPath リポジトリのルート
 */
function getExtensionsRoot(repositoryPath) {
    return path.join(repositoryPath, EXTENSIONS_FOLDER);
}

/**
 * 指定フォルダがリポジトリのルート（vscode-extensions/ を持つ）かを返す。
 */
function isRepositoryRoot(folderPath) {
    try {
        return fs.statSync(getExtensionsRoot(folderPath)).isDirectory();
    } catch {
        return false;
    }
}

/**
 * package.json を読み、管理対象の拡張の情報にする。aiTools フィールドが無い・読めない場合は null を返す。
 * @param {string} folderPath 拡張のフォルダ
 */
function readTool(folderPath) {
    let manifest;
    try {
        manifest = JSON.parse(fs.readFileSync(path.join(folderPath, 'package.json'), 'utf8'));
    } catch {
        return null;
    }
    const meta = manifest.aiTools;
    if (!meta || typeof meta !== 'object') return null;
    if (!manifest.publisher || !manifest.name || !manifest.version) return null;

    return {
        id: `${manifest.publisher}.${manifest.name}`,
        name: manifest.name,
        displayName: manifest.displayName || manifest.name,
        description: manifest.description || '',
        version: manifest.version,
        folderPath,
        category: typeof meta.category === 'string' ? meta.category : DEFAULT_CATEGORY,
        order: typeof meta.order === 'number' ? meta.order : DEFAULT_ORDER,
        enabledSetting: typeof meta.enabledSetting === 'string' ? meta.enabledSetting : null,
    };
}

/**
 * リポジトリの管理対象の拡張を、order → カテゴリ → 表示名の順に並べて返す。リポジトリが読めなければ空配列を返す。
 * @param {string} repositoryPath リポジトリのルート
 */
function scanTools(repositoryPath) {
    const root = getExtensionsRoot(repositoryPath);
    let entries;
    try {
        entries = fs.readdirSync(root, { withFileTypes: true });
    } catch {
        return [];
    }
    const tools = entries
        .filter(entry => entry.isDirectory())
        .map(entry => readTool(path.join(root, entry.name)))
        .filter(tool => tool !== null);
    tools.sort((a, b) =>
        a.order - b.order
        || a.category.localeCompare(b.category)
        || a.displayName.localeCompare(b.displayName));
    return tools;
}

module.exports = { EXTENSIONS_FOLDER, getExtensionsRoot, isRepositoryRoot, scanTools };
