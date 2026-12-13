'use strict';

// 1 つの Unity プロジェクトの使用箇所インデックス。作成・キャッシュ・差分更新・検索を受け持つ。VSCode API には依存しない。

const fs = require('fs');
const path = require('path');
const { Worker } = require('worker_threads');
const { statAssetFile, readAssetEntry, forEachWithConcurrency } = require('./assetFile');
const { UsageResolver } = require('./hierarchy');
const { kindOfAsset, toProjectRelative } = require('./unityProject');

const CACHE_VERSION = 1;
const READ_CONCURRENCY = 8;
// 読み直すファイルがこれより多いときだけワーカーを使う（少ないときはワーカー起動のほうが高くつく）
const WORKER_THRESHOLD = 20;
const CACHE_SAVE_DELAY_MS = 2000;

/**
 * 既定の走査設定
 */
const DEFAULT_OPTIONS = {
  scanFolders: ['Assets', 'Packages'],
  fileExtensions: ['.prefab', '.unity', '.asset', '.controller', '.anim', '.playable'],
  excludeFolders: ['Library', 'Temp', 'Logs', 'obj'],
};

/**
 * 1 つの Unity プロジェクトの使用箇所インデックス。ファイルごとの解析結果と、そこから作る検索用の表を持つ
 */
class AssetIndex {
  /**
   * @param {string} projectRoot Unity プロジェクトのルートの絶対パス
   * @param {object} options scanFolders / fileExtensions / excludeFolders / cacheFile（省略でキャッシュなし）/ useWorker
   */
  constructor(projectRoot, options = {}) {
    this.projectRoot = projectRoot;
    this.options = { ...DEFAULT_OPTIONS, useWorker: true, ...options };
    this.extensionSet = new Set(this.options.fileExtensions.map((extension) => extension.toLowerCase()));
    this.excludeSet = new Set(this.options.excludeFolders);
    /** @type {Map<string, object>} プロジェクトルートからの相対パス → エントリ */
    this.entries = new Map();
    this.scriptUsageMap = new Map();
    this.guidToPath = new Map();
    this.instantiatorMap = new Map();
    this.isReady = false;
    this.isBuilding = false;
    this.listeners = new Set();
    this.cacheSaveTimer = null;
    this.resolver = null;
  }

  /**
   * インデックスが変わったときに呼ばれる関数を登録する。戻り値を呼ぶと登録を外す
   */
  onDidChange(listener) {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  /**
   * 対象の拡張子のファイルか
   */
  isTargetFile(filePath) {
    return this.extensionSet.has(path.extname(filePath).toLowerCase());
  }

  /**
   * キャッシュを読み込む。読めなければ何もしない（あとの refresh で全部読む）
   */
  async loadCache() {
    if (!this.options.cacheFile) {
      return;
    }
    let cache;
    try {
      cache = JSON.parse(await fs.promises.readFile(this.options.cacheFile, 'utf8'));
    } catch {
      return;
    }
    if (cache.version !== CACHE_VERSION || cache.projectRoot !== this.projectRoot) {
      return;
    }
    this.entries = new Map(Object.entries(cache.entries));
    this.rebuildLookups();
  }

  /**
   * 対象ファイルを列挙し、新規・変更されたものだけ読み直し、消えたものを外す
   * @param {function} [onProgress] (読んだ数, 読む総数) を受け取る
   * @returns {Promise<{ scanned: number, total: number }>}
   */
  async refresh(onProgress) {
    if (this.isBuilding) {
      return { scanned: 0, total: this.entries.size };
    }
    this.isBuilding = true;
    this.notify();
    try {
      const files = await this.enumerateFiles();
      const changed = [];
      const present = new Set();
      await forEachWithConcurrency(files, READ_CONCURRENCY * 4, async (relativePath) => {
        present.add(relativePath);
        const stat = await statAssetFile(path.join(this.projectRoot, relativePath));
        const entry = this.entries.get(relativePath);
        if (stat && (!entry || entry.mtimeMs !== stat.mtimeMs || entry.size !== stat.size || entry.metaMtimeMs !== stat.metaMtimeMs)) {
          changed.push({ relativePath, stat });
        }
      });
      for (const relativePath of [...this.entries.keys()]) {
        if (!present.has(relativePath)) {
          this.entries.delete(relativePath);
        }
      }
      await this.readEntries(changed, onProgress);
      this.rebuildLookups();
      this.isReady = true;
      this.scheduleCacheSave();
      return { scanned: changed.length, total: this.entries.size };
    } finally {
      this.isBuilding = false;
      this.notify();
    }
  }

  /**
   * インデックスを捨てて全部読み直す
   */
  async rebuild(onProgress) {
    this.entries.clear();
    return this.refresh(onProgress);
  }

  /**
   * 指定したファイル（絶対パス。.meta でもよい）だけ読み直す。ファイル監視からの差分更新用
   */
  async updateFiles(absolutePaths) {
    const targets = new Set();
    for (const absolutePath of absolutePaths) {
      const assetPath = absolutePath.toLowerCase().endsWith('.meta') ? absolutePath.slice(0, -'.meta'.length) : absolutePath;
      if (this.isTargetFile(assetPath) && this.isInScanFolders(assetPath)) {
        targets.add(toProjectRelative(this.projectRoot, assetPath));
      }
    }
    if (targets.size === 0) {
      return;
    }
    const changed = [];
    for (const relativePath of targets) {
      const stat = await statAssetFile(path.join(this.projectRoot, relativePath));
      if (stat) {
        changed.push({ relativePath, stat });
      } else {
        this.entries.delete(relativePath);
      }
    }
    await this.readEntries(changed);
    this.rebuildLookups();
    this.scheduleCacheSave();
    this.notify();
  }

  /**
   * スクリプトの使用箇所をすべて返す（ネスト Prefab 経由を含む）
   */
  findUsages(scriptGuid) {
    if (!this.resolver) {
      this.resolver = new UsageResolver(this);
    }
    return this.resolver.findUsages(scriptGuid);
  }

  /**
   * 直接使っているアセットの数を種類ごとに返す（ネスト経由は含めない）。ファイル I/O はしない
   * @returns {{ prefab: number, scene: number, asset: number, controller: number }}
   */
  countAssetsByKind(scriptGuid) {
    const counts = { prefab: 0, scene: 0, asset: 0, controller: 0 };
    const seen = new Set();
    for (const usage of this.directUsages(scriptGuid)) {
      if (!seen.has(usage.assetPath)) {
        seen.add(usage.assetPath);
        counts[kindOfAsset(usage.assetPath)]++;
      }
    }
    return counts;
  }

  /**
   * バイナリシリアライズで読めなかったファイルの一覧
   */
  binaryFiles() {
    return [...this.entries].filter(([, entry]) => entry.binary).map(([relativePath]) => relativePath);
  }

  /**
   * アセットのエントリ。無ければ undefined（UsageResolver 用）
   */
  entryOf(assetPath) {
    return this.entries.get(assetPath);
  }

  /**
   * guid からアセットの相対パスを引く。無ければ null（UsageResolver 用）
   */
  pathOfGuid(guid) {
    return this.guidToPath.get(guid) || null;
  }

  /**
   * スクリプトを直接使っている箇所（UsageResolver 用）
   * @returns {Array<{ assetPath, componentId, gameObjectId, line }>}
   */
  directUsages(scriptGuid) {
    return this.scriptUsageMap.get(scriptGuid) || [];
  }

  /**
   * Prefab をネストしているアセットの相対パス（UsageResolver 用）
   */
  instantiators(prefabGuid) {
    return this.instantiatorMap.get(prefabGuid) || [];
  }

  /**
   * キャッシュの書き込み待ちがあれば今すぐ書く
   */
  async flushCache() {
    if (this.cacheSaveTimer) {
      clearTimeout(this.cacheSaveTimer);
      this.cacheSaveTimer = null;
      await this.saveCache();
    }
  }

  /**
   * 走査対象フォルダの中のファイルか
   */
  isInScanFolders(absolutePath) {
    const relativePath = toProjectRelative(this.projectRoot, absolutePath);
    const topFolder = relativePath.split('/')[0];
    return !relativePath.startsWith('..') && this.options.scanFolders.includes(topFolder);
  }

  /**
   * 走査対象フォルダ配下の対象ファイルを列挙する。Unity が無視するフォルダ（. 始まり・~ 終わり）と除外フォルダは潜らない
   * @returns {Promise<string[]>} プロジェクトルートからの相対パス
   */
  async enumerateFiles() {
    const files = [];
    const pending = this.options.scanFolders.map((folder) => path.join(this.projectRoot, folder));
    while (pending.length > 0) {
      const directory = pending.pop();
      let directoryEntries;
      try {
        directoryEntries = await fs.promises.readdir(directory, { withFileTypes: true });
      } catch {
        continue;
      }
      for (const directoryEntry of directoryEntries) {
        const name = directoryEntry.name;
        const fullPath = path.join(directory, name);
        if (directoryEntry.isDirectory()) {
          if (!name.startsWith('.') && !name.endsWith('~') && !this.excludeSet.has(name)) {
            pending.push(fullPath);
          }
        } else if (directoryEntry.isFile() && this.isTargetFile(name)) {
          files.push(toProjectRelative(this.projectRoot, fullPath));
        }
      }
    }
    return files;
  }

  /**
   * ファイルを読んでエントリを差し替える。件数が多ければワーカーで読む
   */
  async readEntries(files, onProgress) {
    if (files.length === 0) {
      return;
    }
    let done = 0;
    /**
     * 読み終えた 1 件を反映する
     */
    const apply = (relativePath, entry) => {
      if (entry) {
        this.entries.set(relativePath, entry);
      } else {
        this.entries.delete(relativePath);
      }
      done++;
      if (onProgress) {
        onProgress(done, files.length);
      }
    };

    if (this.options.useWorker && files.length >= WORKER_THRESHOLD) {
      await this.readEntriesInWorker(files, apply);
      return;
    }
    await forEachWithConcurrency(files, READ_CONCURRENCY, async (file) => {
      let entry = null;
      try {
        entry = await readAssetEntry(path.join(this.projectRoot, file.relativePath), file.relativePath, file.stat);
      } catch {
        // 読めないファイルは消えたものとして扱い、全体の走査は止めない
      }
      apply(file.relativePath, entry);
    });
  }

  /**
   * ワーカースレッドでファイルを読み、届いた順に反映する
   */
  readEntriesInWorker(files, apply) {
    return new Promise((resolve, reject) => {
      const worker = new Worker(path.join(__dirname, 'indexWorker.js'), {
        workerData: { projectRoot: this.projectRoot, files },
      });
      worker.on('message', (message) => {
        if (message.type === 'entries') {
          for (const [relativePath, entry] of message.entries) {
            apply(relativePath, entry);
          }
        } else if (message.type === 'done') {
          worker.terminate();
          resolve();
        } else if (message.type === 'error') {
          worker.terminate();
          reject(new Error(message.message));
        }
      });
      worker.on('error', reject);
    });
  }

  /**
   * エントリから検索用の表（スクリプト guid → 使用箇所、guid → パス、Prefab guid → ネストしているアセット）を作り直す
   */
  rebuildLookups() {
    this.scriptUsageMap = new Map();
    this.guidToPath = new Map();
    this.instantiatorMap = new Map();
    for (const [assetPath, entry] of this.entries) {
      if (entry.guid) {
        this.guidToPath.set(entry.guid, assetPath);
      }
      for (const [componentId, gameObjectId, scriptGuid, line] of entry.summary.scripts) {
        let usages = this.scriptUsageMap.get(scriptGuid);
        if (!usages) {
          usages = [];
          this.scriptUsageMap.set(scriptGuid, usages);
        }
        usages.push({ assetPath, componentId, gameObjectId, line });
      }
      const sources = new Set(Object.values(entry.summary.instances).map((instance) => instance.source).filter(Boolean));
      for (const sourceGuid of sources) {
        let instantiators = this.instantiatorMap.get(sourceGuid);
        if (!instantiators) {
          instantiators = [];
          this.instantiatorMap.set(sourceGuid, instantiators);
        }
        instantiators.push(assetPath);
      }
    }
    this.resolver = null;
  }

  /**
   * 変更が続いても書き込みが 1 回で済むよう、少し待ってからキャッシュを書く
   */
  scheduleCacheSave() {
    if (!this.options.cacheFile) {
      return;
    }
    if (this.cacheSaveTimer) {
      clearTimeout(this.cacheSaveTimer);
    }
    this.cacheSaveTimer = setTimeout(() => {
      this.cacheSaveTimer = null;
      this.saveCache().catch(() => {
        // キャッシュは無くても動くので、書けなくても続ける
      });
    }, CACHE_SAVE_DELAY_MS);
  }

  /**
   * キャッシュをファイルへ書く
   */
  async saveCache() {
    const cache = {
      version: CACHE_VERSION,
      projectRoot: this.projectRoot,
      entries: Object.fromEntries(this.entries),
    };
    await fs.promises.mkdir(path.dirname(this.options.cacheFile), { recursive: true });
    await fs.promises.writeFile(this.options.cacheFile, JSON.stringify(cache));
  }

  /**
   * 登録された関数にインデックスの変化を知らせる
   */
  notify() {
    for (const listener of this.listeners) {
      listener();
    }
  }
}

module.exports = {
  AssetIndex,
  DEFAULT_OPTIONS,
};
