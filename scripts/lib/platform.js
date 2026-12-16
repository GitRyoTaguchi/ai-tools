const childProcess = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

/**
 * OS ごとの違い（エディタの CLI と拡張ディレクトリの場所、実行ファイルの拡張子、シンボリックリンク）を吸収する。
 * scripts/ と analyzers/ の Node.js スクリプトから使う。
 */

const IS_WINDOWS = process.platform === 'win32';
const IS_MAC = process.platform === 'darwin';

/** 対応しているエディタ。CLI のコマンド名と、ホーム直下の設定フォルダ名を持つ */
const EDITORS = {
    vscode: { command: 'code', folder: '.vscode' },
    cursor: { command: 'cursor', folder: '.cursor' },
    windsurf: { command: 'windsurf', folder: '.windsurf' },
};

/**
 * エディタ名が対応しているものか調べ、違えば例外を投げる。
 * @param {string} editor vscode / cursor / windsurf
 */
function assertEditor(editor) {
    if (!Object.prototype.hasOwnProperty.call(EDITORS, editor)) {
        throw new Error(`エディタは ${Object.keys(EDITORS).join(' / ')} のいずれかを指定してください: ${editor}`);
    }
}

/**
 * 拡張ディレクトリ（<ホーム>/.vscode/extensions など）のパスを返す。場所は Windows・Mac・Linux で共通。
 * @param {string} editor vscode / cursor / windsurf
 * @param {string} [homeDirectory] ホームフォルダ。省略時は OS のホーム
 */
function getExtensionsRoot(editor, homeDirectory = os.homedir()) {
    assertEditor(editor);
    return path.join(homeDirectory, EDITORS[editor].folder, 'extensions');
}

/**
 * PATH から実行ファイルを探し、絶対パスを返す。見つからなければ null を返す。
 * Windows では PATHEXT の拡張子（.exe / .cmd など）を補う。
 * @param {string} command コマンド名（拡張子なしでよい）
 * @param {object} [environment] 環境変数。省略時は process.env
 */
function findExecutable(command, environment = process.env) {
    const pathValue = environment.PATH || environment.Path || '';
    const extensions = IS_WINDOWS
        ? ['', ...(environment.PATHEXT || '.COM;.EXE;.BAT;.CMD').split(';').filter(Boolean)]
        : [''];
    const directories = path.isAbsolute(command) ? [''] : pathValue.split(path.delimiter).filter(Boolean);
    for (const directory of directories) {
        for (const extension of extensions) {
            const candidate = path.join(directory, command + extension);
            if (isExecutableFile(candidate)) return candidate;
        }
    }
    return null;
}

/**
 * ファイルが存在し、実行できるかを返す（Windows では存在だけを見る）。
 */
function isExecutableFile(filePath) {
    try {
        if (!fs.statSync(filePath).isFile()) return false;
        if (!IS_WINDOWS) fs.accessSync(filePath, fs.constants.X_OK);
        return true;
    } catch {
        return false;
    }
}

/**
 * エディタの CLI を探す候補を、優先する順に返す。
 * PATH の code が Cursor など別のエディタを指していることがあるため、VSCode は既定のインストール先を先に見る。
 * @param {string} editor vscode / cursor / windsurf
 */
function getEditorCliCandidates(editor, environment = process.env) {
    assertEditor(editor);
    const candidates = [];
    if (editor === 'vscode') {
        if (IS_WINDOWS) {
            if (environment.LOCALAPPDATA) {
                candidates.push(path.join(environment.LOCALAPPDATA, 'Programs', 'Microsoft VS Code', 'bin', 'code.cmd'));
            }
            if (environment.ProgramFiles) {
                candidates.push(path.join(environment.ProgramFiles, 'Microsoft VS Code', 'bin', 'code.cmd'));
            }
        } else if (IS_MAC) {
            // シェルコマンドを入れていなくても使えるように、アプリ内の CLI を見る（公式ドキュメントの場所）
            const bundleCli = path.join('Visual Studio Code.app', 'Contents', 'Resources', 'app', 'bin', 'code');
            candidates.push(path.join('/Applications', bundleCli), path.join(os.homedir(), 'Applications', bundleCli));
        }
    }
    candidates.push(EDITORS[editor].command);
    return candidates;
}

/**
 * エディタの CLI のパスを返す。見つからなければ例外を投げる。
 * @param {string} editor vscode / cursor / windsurf
 */
function findEditorCli(editor, environment = process.env) {
    for (const candidate of getEditorCliCandidates(editor, environment)) {
        const found = path.isAbsolute(candidate)
            ? (isExecutableFile(candidate) ? candidate : null)
            : findExecutable(candidate, environment);
        if (found) return found;
    }
    throw new Error(`${editor} の CLI が見つかりません。エディタのコマンドパレットで 'Shell Command: Install ... command in PATH' を実行してください。`);
}

/**
 * Windows の .cmd / .bat かを返す。これらは shell を通さないと起動できない。
 */
function needsShell(command) {
    return IS_WINDOWS && /\.(cmd|bat)$/i.test(command);
}

/**
 * shell 経由で起動するときの引数を二重引用符で囲む。
 */
function quoteForShell(value) {
    return `"${String(value).replace(/"/g, '\\"')}"`;
}

/**
 * コマンドを実行し、出力をそのまま端末に流す。終了コードを返す（起動できなければ例外を投げる）。
 * @param {string} command 実行ファイル（.cmd も可）
 * @param {string[]} args 引数
 * @param {object} [options] cwd など spawnSync に渡すオプション
 */
function runCommand(command, args, options = {}) {
    const useShell = needsShell(command);
    const result = useShell
        // 引数の配列と shell を併用すると Node.js 24 以降で警告が出るので、1つのコマンド文字列にして渡す
        ? childProcess.spawnSync([command, ...args].map(quoteForShell).join(' '), { stdio: 'inherit', shell: true, ...options })
        : childProcess.spawnSync(command, args, { stdio: 'inherit', ...options });
    if (result.error) throw new Error(`${command} を起動できませんでした: ${result.error.message}`);
    return result.status === null ? 1 : result.status;
}

/**
 * フォルダへのリンクを作る。Windows でシンボリックリンクの権限が無い（開発者モードが無効で管理者でもない）ときは、
 * 権限の要らないジャンクションで作る。
 * @param {string} target リンク先（実体のフォルダ）
 * @param {string} linkPath 作るリンクのパス
 * @returns {'symlink'|'junction'} 作ったリンクの種類
 */
function createDirectoryLink(target, linkPath) {
    try {
        fs.symlinkSync(target, linkPath, 'dir');
        return 'symlink';
    } catch (error) {
        if (!IS_WINDOWS || error.code !== 'EPERM') throw error;
        fs.symlinkSync(target, linkPath, 'junction');
        return 'junction';
    }
}

/**
 * ファイル・フォルダを削除する。シンボリックリンクやジャンクションはリンクだけを外し、リンク先の中身は消さない。
 * 存在しなければ何もしない。
 */
function removePath(targetPath) {
    let stat;
    try {
        stat = fs.lstatSync(targetPath);
    } catch (error) {
        if (error.code === 'ENOENT') return;
        throw error;
    }
    if (!stat.isSymbolicLink()) {
        fs.rmSync(targetPath, { recursive: true, force: true });
        return;
    }
    try {
        fs.unlinkSync(targetPath);
    } catch (error) {
        // Windows のフォルダへのシンボリックリンクは unlink できない場合がある
        if (!IS_WINDOWS) throw error;
        fs.rmdirSync(targetPath);
    }
}

/**
 * package.json を UTF-8 で読む（BOM 付きでも読めるようにする）。
 */
function readJsonFile(filePath) {
    return JSON.parse(fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, ''));
}

module.exports = {
    IS_WINDOWS,
    IS_MAC,
    assertEditor,
    getExtensionsRoot,
    findExecutable,
    getEditorCliCandidates,
    findEditorCli,
    runCommand,
    createDirectoryLink,
    removePath,
    readJsonFile,
};
