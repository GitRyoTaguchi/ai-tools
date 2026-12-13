'use strict';

// アセットファイル 1 つを読んでインデックス用のエントリを作る。メインスレッドとワーカーの両方から使う。

const fs = require('fs');
const readline = require('readline');
const { YAML_SIGNATURE, createScanner, createEmptySummary, scanAssetText } = require('./yamlScanner');
const { parseMetaGuid, kindOfAsset } = require('./unityProject');

/**
 * これより大きいファイルは全体を文字列にせず、行単位のストリームで読む
 */
const STREAM_THRESHOLD_BYTES = 50 * 1024 * 1024;

/**
 * ファイルと .meta の更新日時・サイズを取る。ファイルが無ければ null
 */
async function statAssetFile(absolutePath) {
  let stat;
  try {
    stat = await fs.promises.stat(absolutePath);
  } catch {
    return null;
  }
  let metaMtimeMs = 0;
  try {
    metaMtimeMs = (await fs.promises.stat(absolutePath + '.meta')).mtimeMs;
  } catch {
    // .meta が無いアセットは guid を持たないだけで、使用箇所の検出はできる
  }
  return { mtimeMs: stat.mtimeMs, size: stat.size, metaMtimeMs };
}

/**
 * .meta から guid を読む。無ければ null
 */
async function readMetaGuid(absolutePath) {
  try {
    return parseMetaGuid(await fs.promises.readFile(absolutePath + '.meta', 'utf8'));
  } catch {
    return null;
  }
}

/**
 * 大きなファイルを行単位のストリームで解析する。先頭行が %YAML でなければ null（バイナリ）
 */
async function scanLargeFile(absolutePath) {
  const stream = fs.createReadStream(absolutePath, { encoding: 'utf8' });
  const lines = readline.createInterface({ input: stream, crlfDelay: Infinity });
  const scanner = createScanner();
  let isFirstLine = true;
  try {
    for await (const line of lines) {
      if (isFirstLine) {
        isFirstLine = false;
        if (!line.startsWith(YAML_SIGNATURE)) {
          return null;
        }
      }
      scanner.feedLine(line);
    }
  } finally {
    lines.close();
    stream.destroy();
  }
  return scanner.finish();
}

/**
 * アセットファイルを読み、インデックスのエントリを返す。ファイルが消えていれば null
 * @param {object} [knownStat] statAssetFile の結果。すでに取ってあれば渡すと stat を省ける
 */
async function readAssetEntry(absolutePath, relativePath, knownStat) {
  const stat = knownStat || await statAssetFile(absolutePath);
  if (!stat) {
    return null;
  }
  // Prefab はネスト先から GameObject 名を引かれるので、スクリプトが無くても階層を残す
  const keepHierarchy = kindOfAsset(relativePath) === 'prefab';
  let summary;
  if (stat.size > STREAM_THRESHOLD_BYTES) {
    summary = await scanLargeFile(absolutePath);
  } else {
    let text;
    try {
      text = await fs.promises.readFile(absolutePath, 'utf8');
    } catch {
      return null;
    }
    summary = text.startsWith(YAML_SIGNATURE) ? scanAssetText(text, keepHierarchy) : null;
  }
  return {
    mtimeMs: stat.mtimeMs,
    size: stat.size,
    metaMtimeMs: stat.metaMtimeMs,
    guid: await readMetaGuid(absolutePath),
    binary: summary === null,
    summary: summary || createEmptySummary(),
  };
}

/**
 * 同時実行数を制限して非同期処理を回す
 */
async function forEachWithConcurrency(items, concurrency, worker) {
  let nextIndex = 0;
  /**
   * 空いたら次の要素を取りにいく実行レーン
   */
  async function runLane() {
    while (nextIndex < items.length) {
      const index = nextIndex++;
      await worker(items[index], index);
    }
  }
  const lanes = [];
  for (let lane = 0; lane < Math.min(concurrency, items.length); lane++) {
    lanes.push(runLane());
  }
  await Promise.all(lanes);
}

module.exports = {
  statAssetFile,
  readAssetEntry,
  forEachWithConcurrency,
};
