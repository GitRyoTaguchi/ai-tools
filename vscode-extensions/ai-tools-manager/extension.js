const vscode = require('vscode');
const fs = require('fs');
const path = require('path');
const catalog = require('./lib/catalog');
const status = require('./lib/status');
const installer = require('./lib/installer');
const { ToolTreeProvider } = require('./lib/toolTreeProvider');

const VIEW_ID = 'aiTools.tools';
const REPOSITORY_SETTING = 'aiTools.repositoryPath';
const REPOSITORY_CONFIGURED_CONTEXT = 'aiTools.repositoryConfigured';
/** 初回のリポジトリ選択の案内を出したかどうか（globalState のキー） */
const REPOSITORY_PROMPTED_KEY = 'aiTools.repositoryPrompted';
/** リポジトリの package.json を見張るパターン（リポジトリのルートからの相対） */
const MANIFEST_GLOB = `${catalog.EXTENSIONS_FOLDER}/*/package.json`;
const REFRESH_DEBOUNCE_MS = 300;

/**
 * マネージャー本体。リポジトリの走査、状態の判定、ツール管理ビューの更新、各操作をまとめる。
 */
class ToolManager {
    /**
     * ビューと出力チャンネルを作る。
     * @param {vscode.ExtensionContext} context 拡張のコンテキスト
     */
    constructor(context) {
        this.context = context;
        /** マネージャー自身の拡張 ID（小文字） */
        this.selfId = context.extension.id.toLowerCase();
        this.output = vscode.window.createOutputChannel('AI Tools');
        this.provider = new ToolTreeProvider(this.selfId);
        this.treeView = vscode.window.createTreeView(VIEW_ID, { treeDataProvider: this.provider });
        /** 再読み込み待ちの操作。拡張 ID（小文字） → { action: 'install' | 'uninstall', version } */
        this.pendingActions = new Map();
        this.tools = [];
        this.entries = [];
        this.manifestWatcher = null;
        this.refreshTimer = null;
        /** インストール等の実行中は次の操作を受け付けない（VSIX の作成が並ぶと重いため） */
        this.busy = false;
    }

    /**
     * 後片付けをする。
     */
    dispose() {
        clearTimeout(this.refreshTimer);
        if (this.manifestWatcher) this.manifestWatcher.dispose();
        this.treeView.dispose();
        this.output.dispose();
    }

    /**
     * 設定されたリポジトリのパスを返す。未設定なら null を返す。
     */
    getRepositoryPath() {
        const value = vscode.workspace.getConfiguration().get(REPOSITORY_SETTING, '').trim();
        return value || null;
    }

    /**
     * リポジトリを読み直し、状態を判定してビューとバッジを更新する。
     */
    refresh() {
        const repositoryPath = this.getRepositoryPath();
        const configured = repositoryPath !== null && catalog.isRepositoryRoot(repositoryPath);
        vscode.commands.executeCommand('setContext', REPOSITORY_CONFIGURED_CONTEXT, configured);

        this.tools = configured ? catalog.scanTools(repositoryPath) : [];
        // 未設定のときは一覧を空にして、viewsWelcome の「リポジトリを選択」ボタンを出す
        this.entries = configured ? status.evaluateAll(this.tools, this.pendingActions) : [];
        this.provider.setEntries(this.entries);
        this.updateBadge();
    }

    /**
     * ファイル監視などで連続して呼ばれても 1 回にまとめて refresh する。
     */
    scheduleRefresh() {
        clearTimeout(this.refreshTimer);
        this.refreshTimer = setTimeout(() => this.refresh(), REFRESH_DEBOUNCE_MS);
    }

    /**
     * 更新ありの件数をアクティビティバーのバッジに出す。
     */
    updateBadge() {
        const count = this.getUpdatableEntries().length;
        this.treeView.badge = count > 0 ? { value: count, tooltip: `${count} 件の更新があります` } : undefined;
    }

    /**
     * 行がマネージャー自身かを返す。
     */
    isSelf(entry) {
        return entry.id.toLowerCase() === this.selfId;
    }

    /**
     * 更新ありで、まだ再読み込み待ちになっていない行を返す。
     */
    getUpdatableEntries() {
        return this.entries.filter(entry => entry.state === status.State.updateAvailable && !entry.pending);
    }

    /**
     * リポジトリの package.json を見張り直す。リポジトリが変わったときに呼ぶ。
     */
    watchRepository() {
        if (this.manifestWatcher) {
            this.manifestWatcher.dispose();
            this.manifestWatcher = null;
        }
        const repositoryPath = this.getRepositoryPath();
        if (!repositoryPath) return;
        const pattern = new vscode.RelativePattern(vscode.Uri.file(repositoryPath), MANIFEST_GLOB);
        this.manifestWatcher = vscode.workspace.createFileSystemWatcher(pattern);
        this.manifestWatcher.onDidCreate(() => this.scheduleRefresh());
        this.manifestWatcher.onDidChange(() => this.scheduleRefresh());
        this.manifestWatcher.onDidDelete(() => this.scheduleRefresh());
    }

    /**
     * フォルダ選択ダイアログでリポジトリの場所を選ばせ、設定に保存する。
     * @param {vscode.Uri} [defaultUri] ダイアログで最初に開くフォルダ
     */
    async selectRepository(defaultUri) {
        const picked = await vscode.window.showOpenDialog({
            canSelectFolders: true,
            canSelectFiles: false,
            canSelectMany: false,
            defaultUri,
            openLabel: 'このフォルダを使う',
            title: 'ai-tools リポジトリのフォルダを選択',
        });
        if (!picked || picked.length === 0) return;
        await this.saveRepositoryPath(picked[0].fsPath);
    }

    /**
     * リポジトリのパスを確かめてから設定に保存する。vscode-extensions/ が無ければエラーを出して保存しない。
     */
    async saveRepositoryPath(folderPath) {
        // vscode-extensions/ そのものを選んだ場合も受け付ける
        const repositoryPath = path.basename(folderPath) === catalog.EXTENSIONS_FOLDER ? path.dirname(folderPath) : folderPath;
        if (!catalog.isRepositoryRoot(repositoryPath)) {
            vscode.window.showErrorMessage(`${catalog.EXTENSIONS_FOLDER}/ フォルダがありません: ${repositoryPath}`);
            return;
        }
        await vscode.workspace.getConfiguration().update(REPOSITORY_SETTING, repositoryPath, vscode.ConfigurationTarget.Global);
    }

    /**
     * リポジトリが未設定なら、初回だけ場所の設定を案内する。開いているワークスペースがリポジトリならそれを候補にする。
     */
    async promptRepositoryIfNeeded() {
        if (this.getRepositoryPath()) return;
        if (this.context.globalState.get(REPOSITORY_PROMPTED_KEY)) return;
        await this.context.globalState.update(REPOSITORY_PROMPTED_KEY, true);

        const candidate = (vscode.workspace.workspaceFolders || [])
            .find(folder => catalog.isRepositoryRoot(folder.uri.fsPath));
        const useCandidate = candidate ? `${candidate.name} を使う` : null;
        const choose = 'フォルダを選択';
        const buttons = useCandidate ? [useCandidate, choose] : [choose];
        const picked = await vscode.window.showInformationMessage(
            'AI Tools: 自作拡張を管理するには、ai-tools リポジトリの場所を設定してください。', ...buttons);
        if (picked === useCandidate) {
            await this.saveRepositoryPath(candidate.uri.fsPath);
        } else if (picked === choose) {
            await this.selectRepository(candidate ? candidate.uri : undefined);
        }
    }

    /**
     * 更新ありの拡張があれば、「すべて更新」つきの通知を出す。
     */
    async notifyUpdates() {
        const updatable = this.getUpdatableEntries();
        if (updatable.length === 0) return;
        const updateAll = 'すべて更新';
        const names = updatable.map(entry => entry.displayName).join('、');
        const picked = await vscode.window.showInformationMessage(
            `AI Tools: ${updatable.length} 件の更新があります（${names}）`, updateAll, 'あとで');
        if (picked === updateAll) await this.updateAll();
    }

    /**
     * 旧 publisher（local）の拡張が残っていれば、削除するか尋ねる。
     */
    async notifyLegacyExtensions() {
        const legacy = this.findLegacyExtensions();
        if (legacy.length === 0) return;
        const remove = '削除';
        const names = legacy.map(extension => `${extension.displayName}（${extension.id}）`).join('、');
        const picked = await vscode.window.showWarningMessage(
            `AI Tools: 旧バージョンの拡張が残っています: ${names}。新しい拡張と同時に入っているとビューやコマンドが重複するため、削除してください。`,
            remove, 'あとで');
        if (picked !== remove) return;
        const succeeded = await this.runExclusive('旧バージョンを削除しています', () => this.uninstallLegacy(legacy));
        if (succeeded) await installer.promptReload('旧バージョンを削除しました。再読み込みすると反映されます。');
    }

    /**
     * 旧 publisher の拡張のうち、まだアンインストールしていないものを返す。
     * @param {string} [toolId] 指定すると、その拡張の旧バージョンだけに絞る
     */
    findLegacyExtensions(toolId) {
        // アンインストール後も再読み込みまでは vscode.extensions に残るため、記録済みのものは除く
        return status.findLegacyExtensions(this.tools)
            .filter(extension => !this.pendingActions.has(extension.id.toLowerCase()))
            .filter(extension => !toolId || extension.toolId === toolId);
    }

    /**
     * 旧 publisher の拡張をアンインストールし、再読み込み待ちとして記録する。
     */
    async uninstallLegacy(legacy) {
        for (const extension of legacy) {
            await installer.uninstallExtension(extension.id, this.output);
            this.pendingActions.set(extension.id.toLowerCase(), { action: 'uninstall' });
        }
    }

    /**
     * 処理を 1 つずつ実行する。実行中なら知らせて何もしない。失敗したら原因とログへのボタンを通知し、false を返す。
     * @param {string} title 進捗の通知に出す文言
     * @param {() => Promise<void>} task 実行する処理
     */
    async runExclusive(title, task) {
        if (this.busy) {
            vscode.window.showWarningMessage('AI Tools: 別の操作を実行中です。終わってからやり直してください。');
            return false;
        }
        this.busy = true;
        try {
            await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: `AI Tools: ${title}` }, task);
            return true;
        } catch (error) {
            this.output.appendLine(`エラー: ${error.message}`);
            const showLog = 'ログを表示';
            const picked = await vscode.window.showErrorMessage(`AI Tools: 失敗しました（${title}）: ${error.message}`, showLog);
            if (picked === showLog) this.output.show();
            return false;
        } finally {
            this.busy = false;
            this.refresh();
        }
    }

    /**
     * 拡張の VSIX を作って入れる。同じ name の旧 publisher の拡張が入っていれば先に消す（確認は呼び出し側で行う）。
     * 再読み込みが必要なら再読み込み待ちとして記録して true を返す。
     */
    async installEntry(entry) {
        const legacy = this.findLegacyExtensions(entry.id);
        await this.uninstallLegacy(legacy);
        await installer.installTool(entry, this.output);

        const installed = vscode.extensions.getExtension(entry.id);
        const applied = installed && installed.packageJSON.version === entry.version;
        if (applied && legacy.length === 0) return false;
        this.pendingActions.set(entry.id.toLowerCase(), { action: 'install', version: entry.version });
        return true;
    }

    /**
     * 1 つの拡張をインストールまたは更新する。
     */
    async install(entry) {
        if (!entry || !entry.folderPath) return;
        const legacy = this.findLegacyExtensions(entry.id);
        if (legacy.length > 0) {
            const proceed = '旧バージョンを削除して続ける';
            const names = legacy.map(extension => extension.id).join('、');
            const picked = await vscode.window.showWarningMessage(
                `${entry.displayName} の旧バージョン（${names}）が入っています。先に削除してからインストールします。`,
                { modal: true }, proceed);
            if (picked !== proceed) return;
        }

        let needsReload = false;
        const succeeded = await this.runExclusive(`${entry.displayName} をインストールしています`, async () => {
            needsReload = await this.installEntry(entry);
        });
        if (!succeeded) return;
        if (needsReload) {
            await installer.promptReload(`${entry.displayName} v${entry.version} を入れました。再読み込みすると反映されます。`);
        } else {
            vscode.window.showInformationMessage(`${entry.displayName} v${entry.version} を入れました。`);
        }
    }

    /**
     * 更新ありの拡張を 1 つずつ更新し、最後に 1 回だけ再読み込みを案内する。マネージャー自身は最後に更新する。
     */
    async updateAll() {
        const targets = this.getUpdatableEntries()
            .sort((a, b) => Number(this.isSelf(a)) - Number(this.isSelf(b)));
        if (targets.length === 0) {
            vscode.window.showInformationMessage('AI Tools: 更新はありません。');
            return;
        }
        const succeeded = await this.runExclusive(`${targets.length} 件を更新しています`, async progress => {
            for (const entry of targets) {
                progress.report({ message: entry.displayName });
                await this.installEntry(entry);
            }
        });
        if (succeeded) await installer.promptReload(`${targets.length} 件を更新しました。再読み込みすると反映されます。`);
    }

    /**
     * 確認のうえ拡張をアンインストールする。マネージャー自身は対象外（拡張ビューから行う）。
     */
    async uninstall(entry) {
        if (!entry || this.isSelf(entry)) return;
        const remove = 'アンインストール';
        const picked = await vscode.window.showWarningMessage(
            `${entry.displayName}（${entry.id}）をアンインストールしますか？`, { modal: true }, remove);
        if (picked !== remove) return;

        const succeeded = await this.runExclusive(`${entry.displayName} をアンインストールしています`, async () => {
            await installer.uninstallExtension(entry.id, this.output);
            this.pendingActions.set(entry.id.toLowerCase(), { action: 'uninstall' });
        });
        if (succeeded) await installer.promptReload(`${entry.displayName} をアンインストールしました。再読み込みすると反映されます。`);
    }

    /**
     * 拡張の有効/無効の設定を切り替える。拡張が設定を宣言していない（未読み込みなど）場合はエラーを出す。
     * @param {boolean} enabled 有効にするなら true
     */
    async setEnabled(entry, enabled) {
        if (!entry || !entry.enabledSetting) return;
        try {
            await vscode.workspace.getConfiguration().update(entry.enabledSetting, enabled, vscode.ConfigurationTarget.Global);
        } catch (error) {
            vscode.window.showErrorMessage(`AI Tools: 設定 ${entry.enabledSetting} を変更できませんでした: ${error.message}`);
        }
    }

    /**
     * 拡張のフォルダを OS のファイルマネージャーで開く。
     */
    openFolder(entry) {
        if (!entry || !entry.folderPath) return;
        vscode.commands.executeCommand('revealFileInOS', vscode.Uri.file(path.join(entry.folderPath, 'package.json')));
    }

    /**
     * 拡張の README をプレビューで開く。README が無ければ知らせる。
     */
    openReadme(entry) {
        if (!entry || !entry.folderPath) return;
        const readmePath = path.join(entry.folderPath, 'README.md');
        if (!fs.existsSync(readmePath)) {
            vscode.window.showInformationMessage(`README.md がありません: ${readmePath}`);
            return;
        }
        vscode.commands.executeCommand('markdown.showPreview', vscode.Uri.file(readmePath));
    }

    /**
     * VSCode の拡張ページを開く。拡張そのものの無効化はここから行ってもらう。
     */
    showInExtensions(entry) {
        if (!entry) return;
        vscode.commands.executeCommand('extension.open', entry.id);
    }
}

/**
 * 拡張の起動。ビューとコマンドを登録し、状態の表示と起動時の通知を行う。
 * @param {vscode.ExtensionContext} context 拡張のコンテキスト
 */
function activate(context) {
    const manager = new ToolManager(context);
    context.subscriptions.push(
        manager,
        vscode.commands.registerCommand('aiTools.refresh', () => manager.refresh()),
        vscode.commands.registerCommand('aiTools.selectRepository', () => manager.selectRepository()),
        vscode.commands.registerCommand('aiTools.updateAll', () => manager.updateAll()),
        vscode.commands.registerCommand('aiTools.install', entry => manager.install(entry)),
        vscode.commands.registerCommand('aiTools.update', entry => manager.install(entry)),
        vscode.commands.registerCommand('aiTools.uninstall', entry => manager.uninstall(entry)),
        vscode.commands.registerCommand('aiTools.enable', entry => manager.setEnabled(entry, true)),
        vscode.commands.registerCommand('aiTools.disable', entry => manager.setEnabled(entry, false)),
        vscode.commands.registerCommand('aiTools.openFolder', entry => manager.openFolder(entry)),
        vscode.commands.registerCommand('aiTools.openReadme', entry => manager.openReadme(entry)),
        vscode.commands.registerCommand('aiTools.showInExtensions', entry => manager.showInExtensions(entry)),
        vscode.commands.registerCommand('aiTools.cleanupLegacy', () => manager.notifyLegacyExtensions()),
        vscode.commands.registerCommand('aiTools.showLog', () => manager.output.show()),
        vscode.extensions.onDidChange(() => manager.scheduleRefresh()),
        // ファイル監視はワークスペース外のフォルダで取りこぼすことがあるため、フォーカスが戻ったときにも読み直す
        vscode.window.onDidChangeWindowState(state => {
            if (state.focused) manager.scheduleRefresh();
        }),
        vscode.workspace.onDidChangeConfiguration(event => {
            if (event.affectsConfiguration(REPOSITORY_SETTING)) manager.watchRepository();
            if (event.affectsConfiguration('aiTools')) manager.scheduleRefresh();
        }),
    );

    manager.watchRepository();
    manager.refresh();
    // 通知は閉じられるまで Promise が解決しないため、順に await せず個別に出す
    manager.promptRepositoryIfNeeded().catch(reportUnexpectedError);
    manager.notifyLegacyExtensions().catch(reportUnexpectedError);
    manager.notifyUpdates().catch(reportUnexpectedError);
}

/**
 * 起動時の案内で起きた想定外のエラーを通知する。
 */
function reportUnexpectedError(error) {
    vscode.window.showErrorMessage(`AI Tools: ${error.message}`);
}

/**
 * 拡張の停止。後片付けは context.subscriptions で行う。
 */
function deactivate() {}

module.exports = { activate, deactivate };
