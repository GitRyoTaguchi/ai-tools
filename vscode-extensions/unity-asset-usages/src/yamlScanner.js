'use strict';

// Unity の Force Text シリアライズ（YAML）を行単位で読み、スクリプトの使用箇所と
// GameObject 階層の復元に必要な行だけを拾う軽量スキャナ。VSCode API には依存しない。
//
// 1 ファイルの解析結果（summary）は JSON にそのまま保存できる形にする。fileID は 19 桁に
// なることがあり Number では精度が落ちるので、すべて文字列で持つ。
//
// summary = {
//   gameObjects: { [fileId]: [name, transformFileId, line] }        // stripped でない GameObject
//   transforms:  { [fileId]: [gameObjectFileId, fatherFileId] }     // stripped でない Transform / RectTransform
//   stripped:    { [fileId]: [prefabInstanceFileId, sourceFileId, sourceGuid] } // ネスト Prefab の元オブジェクトへの参照
//   scripts:     [[componentFileId, gameObjectFileId, scriptGuid, line]]       // stripped でない MonoBehaviour
//   instances:   { [fileId]: { source, parent, line, names: { [sourceFileId]: name }, removed: [sourceFileId] } }
// }

const CLASS_GAME_OBJECT = '1';
const CLASS_TRANSFORM = '4';
const CLASS_RECT_TRANSFORM = '224';
const CLASS_MONO_BEHAVIOUR = '114';
const CLASS_PREFAB_INSTANCE = '1001';

const HEADER_PATTERN = /^--- !u!(\d+) &(-?\d+)( stripped)?/;
const FILE_ID_PATTERN = /fileID: (-?\d+)/;
const GUID_PATTERN = /guid: ([0-9a-fA-F]{32})/;

/**
 * YAML ファイルの先頭がこれでなければバイナリシリアライズとみなす
 */
const YAML_SIGNATURE = '%YAML';

/**
 * 空の解析結果を作る
 */
function createEmptySummary() {
  return { gameObjects: {}, transforms: {}, stripped: {}, scripts: [], instances: {} };
}

/**
 * 「{fileID: 123, guid: abc, type: 3}」から fileID を取り出す。無ければ '0'
 */
function readFileId(line) {
  const match = FILE_ID_PATTERN.exec(line);
  return match ? match[1] : '0';
}

/**
 * 「{fileID: 123, guid: abc, type: 3}」から guid を取り出す。無ければ null
 */
function readGuid(line) {
  const match = GUID_PATTERN.exec(line);
  return match ? match[1].toLowerCase() : null;
}

/**
 * 「key: value」の value を取り出し、YAML の引用符を外す
 */
function readScalar(line) {
  const separator = line.indexOf(': ');
  const raw = separator < 0 ? '' : line.slice(separator + 2).trim();
  if (raw.startsWith("'") && raw.endsWith("'") && raw.length >= 2) {
    return raw.slice(1, -1).replace(/''/g, "'");
  }
  if (raw.startsWith('"') && raw.endsWith('"') && raw.length >= 2) {
    try {
      return JSON.parse(raw);
    } catch {
      return raw.slice(1, -1);
    }
  }
  return raw;
}

/**
 * 行を 1 行ずつ渡して解析する状態付きスキャナを作る。大きなファイルをストリームで読むときにも使える
 */
function createScanner() {
  const summary = createEmptySummary();
  let lineNumber = 0;
  // 現在のブロックの情報。ブロックが終わるたびに flushBlock で summary へ書き出す
  let block = null;
  // PrefabInstance の m_Modifications を読んでいる最中の、直近の target と propertyPath
  let modificationTarget = null;
  let modificationProperty = null;
  // PrefabInstance 内で今読んでいるリスト（'modifications' / 'removed' / null）
  let listSection = null;

  /**
   * 読み終えたブロックを summary に書き出す
   */
  function flushBlock() {
    if (!block) {
      return;
    }
    if (block.stripped) {
      if (block.prefabInstance !== '0') {
        summary.stripped[block.fileId] = [block.prefabInstance, block.sourceFileId, block.sourceGuid];
      }
    } else if (block.classId === CLASS_GAME_OBJECT) {
      summary.gameObjects[block.fileId] = [block.name, block.firstComponent, block.line];
    } else if (block.classId === CLASS_TRANSFORM || block.classId === CLASS_RECT_TRANSFORM) {
      summary.transforms[block.fileId] = [block.gameObject, block.father];
    } else if (block.classId === CLASS_MONO_BEHAVIOUR) {
      if (block.scriptGuid) {
        summary.scripts.push([block.fileId, block.gameObject, block.scriptGuid, block.line]);
      }
    } else if (block.classId === CLASS_PREFAB_INSTANCE) {
      summary.instances[block.fileId] = {
        source: block.sourceGuid,
        parent: block.parent,
        line: block.line,
        names: block.names,
        removed: block.removed,
      };
    }
    block = null;
  }

  /**
   * ブロック見出し行（--- !u!...）から新しいブロックを始める
   */
  function startBlock(match) {
    flushBlock();
    block = {
      classId: match[1],
      fileId: match[2],
      stripped: Boolean(match[3]),
      line: lineNumber,
      name: '',
      firstComponent: '0',
      gameObject: '0',
      father: '0',
      scriptGuid: null,
      prefabInstance: '0',
      sourceFileId: '0',
      sourceGuid: null,
      parent: '0',
      names: {},
      removed: [],
    };
    modificationTarget = null;
    modificationProperty = null;
    listSection = null;
  }

  /**
   * stripped ブロックの行を読む。元オブジェクトとネスト元の PrefabInstance だけ拾う
   */
  function readStrippedLine(line) {
    if (line.startsWith('  m_CorrespondingSourceObject:')) {
      block.sourceFileId = readFileId(line);
      block.sourceGuid = readGuid(line);
    } else if (line.startsWith('  m_PrefabInstance:')) {
      block.prefabInstance = readFileId(line);
    }
  }

  /**
   * GameObject ブロックの行を読む。名前と先頭のコンポーネント（Transform）だけ拾う
   */
  function readGameObjectLine(line) {
    if (line.startsWith('  m_Name:')) {
      block.name = readScalar(line);
    } else if (block.firstComponent === '0' && line.startsWith('  - component:')) {
      block.firstComponent = readFileId(line);
    }
  }

  /**
   * Transform / RectTransform ブロックの行を読む。親をたどるための行だけ拾う
   */
  function readTransformLine(line) {
    if (line.startsWith('  m_GameObject:')) {
      block.gameObject = readFileId(line);
    } else if (line.startsWith('  m_Father:')) {
      block.father = readFileId(line);
    }
  }

  /**
   * MonoBehaviour ブロックの行を読む。付いている GameObject とスクリプトの guid だけ拾う
   */
  function readMonoBehaviourLine(line) {
    if (line.startsWith('  m_GameObject:')) {
      block.gameObject = readFileId(line);
    } else if (line.startsWith('  m_Script:')) {
      block.scriptGuid = readGuid(line);
    }
  }

  /**
   * PrefabInstance ブロックの行を読む。元 Prefab・親・名前の上書き・削除したコンポーネントを拾う
   */
  function readPrefabInstanceLine(line) {
    if (line.startsWith('  m_SourcePrefab:')) {
      block.sourceGuid = readGuid(line);
      return;
    }
    if (line.startsWith('    m_TransformParent:')) {
      block.parent = readFileId(line);
      return;
    }
    if (line.startsWith('    m_Modifications:')) {
      listSection = 'modifications';
      return;
    }
    if (line.startsWith('    m_RemovedComponents:')) {
      listSection = 'removed';
      return;
    }
    // 4 文字インデントの別キーが来たらリストが終わっている
    if (line.startsWith('    m_')) {
      listSection = null;
      return;
    }
    if (listSection === 'removed' && line.startsWith('    - {')) {
      block.removed.push(readFileId(line));
      return;
    }
    if (listSection !== 'modifications') {
      return;
    }
    if (line.startsWith('    - target:')) {
      modificationTarget = readFileId(line);
      modificationProperty = null;
    } else if (line.startsWith('      propertyPath:')) {
      modificationProperty = readScalar(line);
    } else if (line.startsWith('      value:') && modificationProperty === 'm_Name' && modificationTarget) {
      block.names[modificationTarget] = readScalar(line);
    }
  }

  return {
    /**
     * 1 行を渡す。行末の改行は含めない
     */
    feedLine(rawLine) {
      lineNumber++;
      const line = rawLine.endsWith('\r') ? rawLine.slice(0, -1) : rawLine;
      if (line.startsWith('--- !u!')) {
        const match = HEADER_PATTERN.exec(line);
        if (match) {
          startBlock(match);
        } else {
          flushBlock();
        }
        return;
      }
      if (!block) {
        return;
      }
      if (block.stripped) {
        readStrippedLine(line);
      } else if (block.classId === CLASS_GAME_OBJECT) {
        readGameObjectLine(line);
      } else if (block.classId === CLASS_TRANSFORM || block.classId === CLASS_RECT_TRANSFORM) {
        readTransformLine(line);
      } else if (block.classId === CLASS_MONO_BEHAVIOUR) {
        readMonoBehaviourLine(line);
      } else if (block.classId === CLASS_PREFAB_INSTANCE) {
        readPrefabInstanceLine(line);
      }
    },

    /**
     * 最後のブロックを書き出して解析結果を返す
     */
    finish() {
      flushBlock();
      return summary;
    },
  };
}

/**
 * ファイル全体のテキストを解析する。keepHierarchy が false で、スクリプトもネスト Prefab も含まない
 * ファイルは行単位の解析を省いて空の結果を返す
 * @param {boolean} keepHierarchy Prefab のように、他のアセットから階層（GameObject 名）を引かれるファイルなら true
 */
function scanAssetText(text, keepHierarchy) {
  if (!keepHierarchy && !text.includes('m_Script:') && !text.includes('PrefabInstance:')) {
    return createEmptySummary();
  }
  const scanner = createScanner();
  let start = 0;
  while (start < text.length) {
    let end = text.indexOf('\n', start);
    if (end < 0) {
      end = text.length;
    }
    scanner.feedLine(text.slice(start, end));
    start = end + 1;
  }
  return scanner.finish();
}

/**
 * 解析結果に、使用箇所の検出に関わる情報が 1 つでもあるか
 */
function hasUsageData(summary) {
  return summary.scripts.length > 0 || Object.keys(summary.instances).length > 0;
}

module.exports = {
  YAML_SIGNATURE,
  createScanner,
  createEmptySummary,
  scanAssetText,
  hasUsageData,
};
