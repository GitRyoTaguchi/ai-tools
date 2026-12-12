'use strict';

// ワークスペース内の Unity プロジェクトごとに AssetIndex を持ち、作成・ファイル監視・差分更新・進捗表示を受け持つ。

const crypto = require('crypto');
const path = require('path');
const vscode = require('vscode');
const { AssetIndex } = require('./assetIndex');
const { findUnityProjects, readGuidOfFile, toProjectRelative } = require('./unityProject');

const WATCH_DEBOUNCE_MS = 500;
// 1 回にまとまった変更がこれより多ければ（ブランチ切り替えなど）、個別に読まず全体の差分確認に切り替える
const BULK_CHANGE_THRESHOLD = 200;
// フォーカスが戻るたびに全ファイルを stat しないよう、確認の間隔をあける
const FOCUS_REFRESH_INTERVAL_MS = 10000;
const CONFIG_SECTION = 'unityAssetUsages';

/**
 * Unity プロジェクトごとのインデックスを束ね、ファイル監視・差分更新・進捗表示を行う
 */
class IndexManager {
  /**
   * @param {vscode.ExtensionContext} context
   * @param {vscode.OutputChannel} output
   */
  constructor(context, output) {
    this.context = context;
    this.output = output;
    /** @type {Map<string, AssetIndex>} プロジェクトルート → インデックス */
    this.indexes = new Map();
    this.projectDisposables = [];
    this.pendingChanges = new Map();
    this.changeTimer = null;
    this.lastRefreshAt = 0;
    this.guidCache = new Map();
    this.hasWarnedBinary = false;
    this.changeEmitter = new vscode.EventEmitter();
    this.onDidChange = this.changeEmitter.event;
    this.statusBar = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 0);
    this.statusBar.command = 'unityAssetUsages.rebuildIndex';
    context.subscriptions.push(this.changeEmitter, this.statusBar);
  }

  /**
   * ワークスペースの Unity プロジェクトを探し、インデックスを作る。プロジェクトが変わったときも呼び直す
   */
  async start() {
    this.disposeProjects();
    const folders = (vscode.workspace.workspaceFolders || []).map((folder) => folder.uri.fsPath);
    const roots = findUnityProjects(folders);
    await vscode.commands.executeCommand('setContext', 'unityAssetUsages.hasUnityProject', roots.length > 0);
    if (roots.length === 0) {
      this.changeEmitter.fire();
      return;
    }

    const config = vscode.workspace.getConfiguration(CONFIG_SECTION);
    for (const root of roots) {
      const index = new AssetIndex(root, {
        scanFolders: config.get('scanFolders'),
        fileExtensions: config.get('fileExtensions'),
        excludeFolders: config.get('excludeFolders'),
        cacheFile: this.cacheFileOf(root),
      });
      this.projectDisposables.push({ dispose: index.onDidChange(() => this.changeEmitter.fire()) });
      this.projectDisposables.push(this.createWatcher(root));
      this.indexes.set(root, index);
    }
    this.projectDisposables.push(this.createScriptMetaWatcher());

    for (const index of this.indexes.values()) {
      await index.loadCache();
    }
    this.changeEmitter.fire();
    await this.refreshAll(false);
  }

  /**
   * 無効にされたとき用。インデックスとファイル監視を捨て、CodeLens とビューを空にする
   */
  async stop() {
    for (const index of this.indexes.values()) {
      await index.flushCache();
    }
    this.disposeProjects();
    this.statusBar.hide();
    await vscode.commands.executeCommand('setContext', 'unityAssetUsages.hasUnityProject', false);
    this.changeEmitter.fire();
  }

  /**
   * すべてのプロジェクトで、変わったファイルだけ読み直す
   * @param {boolean} rebuild true ならキャッシュを捨てて全部読み直す
   */
  async refreshAll(rebuild) {
    this.lastRefreshAt = Date.now();
    for (const [root, index] of this.indexes) {
      const started = Date.now();
      const projectName = path.basename(root);
      /**
       * 読み込みの進捗をステータスバーに出す
       */
      const onProgress = (done, total) => {
        this.statusBar.text = `$(sync~spin) Unity アセット参照: ${projectName} ${done}/${total}`;
      };
      this.statusBar.text = `$(sync~spin) Unity アセット参照: ${projectName} を確認中`;
      this.statusBar.tooltip = 'Unity アセットのインデックスを作成しています';
      this.statusBar.show();
      try {
        const result = rebuild ? await index.rebuild(onProgress) : await index.refresh(onProgress);
        if (result.scanned > 0) {
          this.output.appendLine(`[${projectName}] ${result.scanned} 件を読み込みました（全 ${result.total} 件、${Date.now() - started} ms）`);
        }
      } catch (error) {
        this.output.appendLine(`[${projectName}] インデックスの作成に失敗しました: ${error && error.stack || error}`);
      }
    }
    this.statusBar.hide();
    this.warnBinaryFiles();
  }

  /**
   * ウィンドウにフォーカスが戻ったとき用。ファイル監視の取りこぼしを拾うため、間隔をあけて差分確認する
   */
  async refreshIfStale() {
    if (this.indexes.size > 0 && Date.now() - this.lastRefreshAt > FOCUS_REFRESH_INTERVAL_MS) {
      await this.refreshAll(false);
    }
  }

  /**
   * いずれかのインデックスを作成中か
   */
  get isBuilding() {
    return [...this.indexes.values()].some((index) => index.isBuilding);
  }

  /**
   * すべてのインデックスが一度は作成済みか
   */
  get isReady() {
    return this.indexes.size > 0 && [...this.indexes.values()].every((index) => index.isReady);
  }

  /**
   * Unity プロジェクトが 1 つ以上あるか
   */
  get hasProjects() {
    return this.indexes.size > 0;
  }

  /**
   * スクリプトファイルの guid（隣の .meta から。結果は覚えておく）。.meta が無ければ null
   */
  scriptGuidOf(scriptPath) {
    const key = path.resolve(scriptPath);
    if (!this.guidCache.has(key)) {
      this.guidCache.set(key, readGuidOfFile(key));
    }
    return this.guidCache.get(key);
  }

  /**
   * 直接使っているアセットの数を種類ごとに合計する（すべてのプロジェクト分）
   */
  countAssetsByKind(scriptGuid) {
    const total = { prefab: 0, scene: 0, asset: 0, controller: 0 };
    for (const index of this.indexes.values()) {
      const counts = index.countAssetsByKind(scriptGuid);
      for (const kind of Object.keys(total)) {
        total[kind] += counts[kind];
      }
    }
    return total;
  }

  /**
   * スクリプトの使用箇所をすべてのプロジェクトから集める。各要素に projectRoot を付ける
   */
  findUsages(scriptGuid) {
    const usages = [];
    for (const [root, index] of this.indexes) {
      for (const usage of index.findUsages(scriptGuid)) {
        usages.push({ ...usage, projectRoot: root });
      }
    }
    return usages;
  }

  /**
   * ファイルを含む Unity プロジェクトのルート。どれにも含まれなければ null
   */
  projectRootOf(filePath) {
    const resolved = path.resolve(filePath);
    for (const root of this.indexes.keys()) {
      const relative = path.relative(root, resolved);
      if (relative && !relative.startsWith('..') && !path.isAbsolute(relative)) {
        return root;
      }
    }
    return null;
  }

  /**
   * 拡張の終了時に呼ぶ。書き込み待ちのキャッシュを書く
   */
  async dispose() {
    for (const index of this.indexes.values()) {
      await index.flushCache();
    }
    this.disposeProjects();
  }

  /**
   * プロジェクトごとの監視などを解放する
   */
  disposeProjects() {
    for (const disposable of this.projectDisposables) {
      disposable.dispose();
    }
    this.projectDisposables = [];
    this.indexes.clear();
    this.guidCache.clear();
    if (this.changeTimer) {
      clearTimeout(this.changeTimer);
      this.changeTimer = null;
    }
    this.pendingChanges.clear();
  }

  /**
   * キャッシュファイルのパス。プロジェクトごとに分ける
   */
  cacheFileOf(root) {
    const storage = this.context.storageUri || this.context.globalStorageUri;
    const hash = crypto.createHash('sha1').update(root.toLowerCase()).digest('hex').slice(0, 12);
    return path.join(storage.fsPath, `index-${hash}.json`);
  }

  /**
   * プロジェクトの対象アセットと .meta の変更を監視する
   */
  createWatcher(root) {
    const watcher = vscode.workspace.createFileSystemWatcher(new vscode.RelativePattern(root, '**/*.{prefab,unity,asset,controller,anim,playable,meta}'));
    /**
     * 変更されたファイルを溜め、まとめて反映する
     */
    const enqueue = (uri) => {
      const index = this.indexes.get(root);
      const assetPath = uri.fsPath.toLowerCase().endsWith('.meta') ? uri.fsPath.slice(0, -'.meta'.length) : uri.fsPath;
      if (!index || !index.isTargetFile(assetPath) || !index.isInScanFolders(assetPath)) {
        return;
      }
      let paths = this.pendingChanges.get(root);
      if (!paths) {
        paths = new Set();
        this.pendingChanges.set(root, paths);
      }
      paths.add(uri.fsPath);
      this.scheduleFlush();
    };
    watcher.onDidCreate(enqueue);
    watcher.onDidChange(enqueue);
    watcher.onDidDelete(enqueue);
    return watcher;
  }

  /**
   * スクリプトの .meta が変わったら覚えている guid を捨てる
   */
  createScriptMetaWatcher() {
    const watcher = vscode.workspace.createFileSystemWatcher('**/*.cs.meta');
    /**
     * 変わった .meta に対応するスクリプトの guid を忘れる
     */
    const forget = (uri) => {
      this.guidCache.delete(path.resolve(uri.fsPath.slice(0, -'.meta'.length)));
      this.changeEmitter.fire();
    };
    watcher.onDidCreate(forget);
    watcher.onDidChange(forget);
    watcher.onDidDelete(forget);
    return watcher;
  }

  /**
   * 溜めた変更を少し待ってから反映する
   */
  scheduleFlush() {
    if (this.changeTimer) {
      clearTimeout(this.changeTimer);
    }
    this.changeTimer = setTimeout(() => {
      this.changeTimer = null;
      this.flushChanges().catch((error) => this.output.appendLine(`差分更新に失敗しました: ${error && error.stack || error}`));
    }, WATCH_DEBOUNCE_MS);
  }

  /**
   * 溜めた変更をインデックスへ反映する。多すぎるときは全体の差分確認にする
   */
  async flushChanges() {
    const changes = [...this.pendingChanges];
    this.pendingChanges.clear();
    for (const [root, paths] of changes) {
      const index = this.indexes.get(root);
      if (!index) {
        continue;
      }
      // 作成中に読み直すと結果が混ざるので、終わってからもう一度試す
      if (index.isBuilding) {
        const queued = this.pendingChanges.get(root) || new Set();
        this.pendingChanges.set(root, new Set([...paths, ...queued]));
        this.scheduleFlush();
        continue;
      }
      if (paths.size > BULK_CHANGE_THRESHOLD) {
        await this.refreshAll(false);
        return;
      }
      await index.updateFiles([...paths]);
      this.output.appendLine(`[${path.basename(root)}] 変更を反映しました: ${[...paths].map((filePath) => toProjectRelative(root, filePath)).join(', ')}`);
    }
    this.warnBinaryFiles();
  }

  /**
   * バイナリシリアライズで読めないファイルがあれば、セッション中に 1 回だけ知らせる
   */
  warnBinaryFiles() {
    if (this.hasWarnedBinary) {
      return;
    }
    const binaryFiles = [];
    for (const [root, index] of this.indexes) {
      for (const relativePath of index.binaryFiles()) {
        binaryFiles.push(`${path.basename(root)}: ${relativePath}`);
      }
    }
    if (binaryFiles.length === 0) {
      return;
    }
    this.hasWarnedBinary = true;
    this.output.appendLine(`テキスト形式でないため読めなかったファイル（${binaryFiles.length} 件）:`);
    for (const binaryFile of binaryFiles) {
      this.output.appendLine(`  ${binaryFile}`);
    }
    vscode.window.showWarningMessage(
      `Unity アセット参照: テキスト形式（Force Text）でないため読めないファイルが ${binaryFiles.length} 件あります。これらの中の使用箇所は表示されません。`,
      '一覧を表示',
    ).then((choice) => {
      if (choice) {
        this.output.show();
      }
    });
  }
}

module.exports = { IndexManager };
