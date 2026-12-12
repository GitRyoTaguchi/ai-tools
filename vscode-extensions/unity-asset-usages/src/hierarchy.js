'use strict';

// インデックスの解析結果から、使用箇所の GameObject 階層パスを組み立て、ネスト Prefab 経由の使用箇所を展開する。
// VSCode API には依存しない。
//
// 階層パスは「セグメント」の配列で扱う。セグメント = { name, id }。id はそのアセット内での GameObject の fileID で、
// ネスト Prefab の中身は Unity と同じ規則（元の fileID と PrefabInstance の fileID の XOR）で外側の fileID に直す。

const { ASSET_KINDS, kindOfAsset } = require('./unityProject');

const FILE_ID_MASK = 0x7FFFFFFFFFFFFFFFn;
const UNKNOWN_NAME = '(不明)';
// 壊れた YAML で親子関係が循環していても止まるようにするための上限
const MAX_DEPTH = 256;

/**
 * ネスト Prefab の中のオブジェクトについて、外側のアセットでの fileID を求める（Unity の規則と同じ）
 */
function combineFileId(innerFileId, prefabInstanceFileId) {
  return ((BigInt(innerFileId) ^ BigInt(prefabInstanceFileId)) & FILE_ID_MASK).toString();
}

/**
 * 1 回の検索ごとに作る使用箇所の解決器。インデックスが変わったら作り直す
 */
class UsageResolver {
  /**
   * @param {object} index entryOf(assetPath) / pathOfGuid(guid) / directUsages(scriptGuid) / instantiators(prefabGuid) を持つもの
   */
  constructor(index) {
    this.index = index;
    this.transformMemo = new Map();
  }

  /**
   * スクリプトの使用箇所をすべて返す。直接の使用と、ネスト Prefab 経由の使用（via に元 Prefab のパス）を含む
   */
  findUsages(scriptGuid) {
    const direct = this.index.directUsages(scriptGuid);
    const containing = this.collectContainingAssets(direct);
    const candidates = new Set(direct.map((usage) => usage.assetPath));
    for (const assetPath of containing) {
      candidates.add(assetPath);
    }

    const memo = new Map();
    const usages = [];
    for (const assetPath of candidates) {
      for (const usage of this.usagesInAsset(assetPath, scriptGuid, containing, memo, new Set())) {
        usages.push({
          assetPath,
          kind: kindOfAsset(assetPath),
          componentId: usage.componentId,
          gameObjectId: usage.gameObjectId,
          line: usage.line,
          objectPath: usage.segments.map((segment) => segment.name).join('/'),
          via: usage.via,
        });
      }
    }
    usages.sort(compareUsages);
    return usages;
  }

  /**
   * 直接使っている Prefab から、それをネストしているアセットを外側へ向かって集める
   */
  collectContainingAssets(directUsages) {
    const containing = new Set();
    const queue = [];
    for (const usage of directUsages) {
      if (kindOfAsset(usage.assetPath) === 'prefab' && !containing.has(usage.assetPath)) {
        containing.add(usage.assetPath);
        queue.push(usage.assetPath);
      }
    }
    while (queue.length > 0) {
      const entry = this.index.entryOf(queue.shift());
      if (!entry || !entry.guid) {
        continue;
      }
      for (const outerPath of this.index.instantiators(entry.guid)) {
        if (containing.has(outerPath)) {
          continue;
        }
        containing.add(outerPath);
        // シーンなどはさらに外側へネストされないので、Prefab だけたどる
        if (kindOfAsset(outerPath) === 'prefab') {
          queue.push(outerPath);
        }
      }
    }
    return containing;
  }

  /**
   * 1 つのアセットの中の使用箇所（セグメント付き）を返す。ネスト先は再帰的に展開する
   * @param {Set<string>} containing スクリプトを（ネスト経由も含めて）含むアセット。これ以外のネストは見ない
   * @param {Set<string>} visiting 循環参照で無限に再帰しないよう、展開中のアセットを持つ
   */
  usagesInAsset(assetPath, scriptGuid, containing, memo, visiting) {
    if (memo.has(assetPath)) {
      return memo.get(assetPath);
    }
    const entry = this.index.entryOf(assetPath);
    if (!entry || visiting.has(assetPath)) {
      return [];
    }
    visiting.add(assetPath);
    const summary = entry.summary;
    const result = [];

    for (const [componentId, gameObjectId, guid, line] of summary.scripts) {
      if (guid !== scriptGuid) {
        continue;
      }
      result.push({
        componentId,
        gameObjectId,
        line,
        segments: gameObjectId === '0' ? [] : this.gameObjectSegments(assetPath, gameObjectId, 0),
        via: null,
      });
    }

    for (const [instanceId, instance] of Object.entries(summary.instances)) {
      const sourcePath = instance.source ? this.index.pathOfGuid(instance.source) : null;
      if (!sourcePath || !containing.has(sourcePath)) {
        continue;
      }
      const removed = new Set(instance.removed);
      for (const inner of this.usagesInAsset(sourcePath, scriptGuid, containing, memo, visiting)) {
        if (removed.has(inner.componentId)) {
          continue;
        }
        result.push({
          componentId: combineFileId(inner.componentId, instanceId),
          gameObjectId: inner.gameObjectId === '0' ? '0' : combineFileId(inner.gameObjectId, instanceId),
          line: instance.line,
          segments: this.rerootIntoInstance(assetPath, instanceId, inner.segments, 0),
          via: sourcePath,
        });
      }
    }

    visiting.delete(assetPath);
    memo.set(assetPath, result);
    return result;
  }

  /**
   * GameObject のルートからの階層セグメントを返す
   */
  gameObjectSegments(assetPath, gameObjectId, depth) {
    const summary = this.summaryOf(assetPath);
    if (!summary || depth > MAX_DEPTH) {
      return [{ name: UNKNOWN_NAME, id: gameObjectId }];
    }
    const gameObject = summary.gameObjects[gameObjectId];
    if (gameObject) {
      const [name, transformId] = gameObject;
      if (transformId !== '0' && (summary.transforms[transformId] || summary.stripped[transformId])) {
        return this.transformSegments(assetPath, transformId, depth + 1);
      }
      return [{ name, id: gameObjectId }];
    }
    const stripped = summary.stripped[gameObjectId];
    if (stripped) {
      return this.sourceSegments(assetPath, stripped, false, depth + 1);
    }
    return [{ name: UNKNOWN_NAME, id: gameObjectId }];
  }

  /**
   * Transform の持ち主の GameObject までの階層セグメントを返す（m_Father をたどる）
   */
  transformSegments(assetPath, transformId, depth) {
    const memoKey = assetPath + '\n' + transformId;
    if (this.transformMemo.has(memoKey)) {
      return this.transformMemo.get(memoKey);
    }
    const summary = this.summaryOf(assetPath);
    let segments;
    if (!summary || depth > MAX_DEPTH) {
      segments = [{ name: UNKNOWN_NAME, id: transformId }];
    } else if (summary.transforms[transformId]) {
      const [gameObjectId, fatherId] = summary.transforms[transformId];
      const parentSegments = fatherId !== '0' ? this.transformSegments(assetPath, fatherId, depth + 1) : [];
      segments = parentSegments.concat({ name: this.gameObjectName(assetPath, gameObjectId, depth + 1), id: gameObjectId });
    } else if (summary.stripped[transformId]) {
      segments = this.sourceSegments(assetPath, summary.stripped[transformId], true, depth + 1);
    } else {
      segments = [{ name: UNKNOWN_NAME, id: transformId }];
    }
    this.transformMemo.set(memoKey, segments);
    return segments;
  }

  /**
   * GameObject の名前を返す。stripped ならネスト元の名前（上書きがあればそちら）
   */
  gameObjectName(assetPath, gameObjectId, depth) {
    const summary = this.summaryOf(assetPath);
    const gameObject = summary.gameObjects[gameObjectId];
    if (gameObject) {
      return gameObject[0];
    }
    const segments = this.gameObjectSegments(assetPath, gameObjectId, depth + 1);
    return segments[segments.length - 1].name;
  }

  /**
   * stripped オブジェクト（ネスト Prefab の中身への参照）の階層セグメントを、元 Prefab をたどって返す
   * @param {Array} stripped [prefabInstanceFileId, sourceFileId, sourceGuid]
   * @param {boolean} isTransform 元オブジェクトが Transform なら true、GameObject なら false
   */
  sourceSegments(assetPath, stripped, isTransform, depth) {
    const [instanceId, sourceFileId, sourceGuid] = stripped;
    const sourcePath = sourceGuid ? this.index.pathOfGuid(sourceGuid) : null;
    let inner = null;
    if (sourcePath && this.summaryOf(sourcePath)) {
      inner = isTransform
        ? this.transformSegments(sourcePath, sourceFileId, depth + 1)
        : this.gameObjectSegments(sourcePath, sourceFileId, depth + 1);
    }
    // FBX などテキストで読めない元アセットは中身が分からないので、1 段のセグメントで代用する
    if (!inner) {
      inner = [{ name: UNKNOWN_NAME, id: sourceFileId }];
    }
    return this.rerootIntoInstance(assetPath, instanceId, inner, depth + 1);
  }

  /**
   * ネスト元 Prefab 内のセグメントを、外側のアセットでの階層に付け替える。名前の上書きもここで反映する
   */
  rerootIntoInstance(assetPath, instanceId, innerSegments, depth) {
    const summary = this.summaryOf(assetPath);
    const instance = summary && summary.instances[instanceId];
    if (!instance) {
      return innerSegments;
    }
    const renamed = innerSegments.map((segment) => ({
      name: Object.prototype.hasOwnProperty.call(instance.names, segment.id) ? instance.names[segment.id] : segment.name,
      id: combineFileId(segment.id, instanceId),
    }));
    const parentSegments = instance.parent !== '0' ? this.transformSegments(assetPath, instance.parent, depth + 1) : [];
    return parentSegments.concat(renamed);
  }

  /**
   * アセットの解析結果。インデックスに無ければ null
   */
  summaryOf(assetPath) {
    const entry = this.index.entryOf(assetPath);
    return entry ? entry.summary : null;
  }
}

/**
 * 種類の表示順
 */
function kindOrderOf(kind) {
  return ASSET_KINDS.findIndex((candidate) => candidate.id === kind);
}

/**
 * 表示順: 種類 → アセットパス → 直接の使用を先 → 階層パス
 */
function compareUsages(left, right) {
  return kindOrderOf(left.kind) - kindOrderOf(right.kind)
    || left.assetPath.localeCompare(right.assetPath)
    || (left.via ? 1 : 0) - (right.via ? 1 : 0)
    || left.objectPath.localeCompare(right.objectPath);
}

module.exports = {
  UsageResolver,
  combineFileId,
};
