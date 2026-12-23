const fs = require('fs');
const path = require('path');

/**
 * リポジトリの vscode-extensions/ を走査し、管理対象の拡張（package.json に aiTools フィールドを持つもの）を集める。
 * 別のカタログファイルを持たないのは、package.json との二重管理を避けるため。
 */

const EXTENSIONS_FOLDER = 'vscode-extensions';
const DEFAULT_CATEGORY = 'その他';
const DEFAULT_ORDER = 1000;
/** アイコンの既定の場所（拡張のフォルダからの相対） */
const DEFAULT_ICON = 'media/icon.svg';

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
        ...readPresentation(folderPath, manifest),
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

/**
 * カードに出すアイコンのファイルと、カードから開くビューの情報を package.json から読む。
 * インストール済みの拡張（リポジトリに無いもの）にも使うため、aiTools フィールドが無くても動く。
 * @param {string} folderPath 拡張のフォルダ
 * @param {object} manifest package.json の中身
 * @returns {{iconPath: string|null, viewId: string|null, viewWhen: string|null}}
 */
function readPresentation(folderPath, manifest) {
    const meta = manifest.aiTools && typeof manifest.aiTools === 'object' ? manifest.aiTools : {};
    const iconPath = path.join(folderPath, typeof meta.icon === 'string' ? meta.icon : DEFAULT_ICON);
    const view = findView(manifest, typeof meta.focusView === 'string' ? meta.focusView : null);
    return {
        iconPath: fs.existsSync(iconPath) ? iconPath : null,
        viewId: view ? view.id : null,
        viewWhen: view && typeof view.when === 'string' ? view.when : null,
    };
}

/**
 * カードから開くビューを返す。指定が無ければ contributes.views の最初のビュー。
 * @param {object} manifest package.json の中身
 * @param {string|null} viewId aiTools.focusView で指定されたビュー ID
 */
function findView(manifest, viewId) {
    const groups = manifest.contributes && manifest.contributes.views;
    if (!groups || typeof groups !== 'object') return null;
    const views = Object.values(groups).filter(Array.isArray).flat().filter(view => view && typeof view.id === 'string');
    if (viewId) return views.find(view => view.id === viewId) || null;
    return views[0] || null;
}

module.exports = { EXTENSIONS_FOLDER, getExtensionsRoot, isRepositoryRoot, scanTools, readPresentation };
