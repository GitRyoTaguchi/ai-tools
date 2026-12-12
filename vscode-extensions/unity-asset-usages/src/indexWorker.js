'use strict';

// worker_threads 側でアセットを読む。拡張ホスト（メインスレッド）を止めないために、まとめて読むときだけ使う。
// workerData: { projectRoot, files: [{ relativePath, stat }] }
// 送るメッセージ: { type: 'entries', entries: [[relativePath, entry|null]] } を数件ずつ、最後に { type: 'done' }

const path = require('path');
const { parentPort, workerData } = require('worker_threads');
const { readAssetEntry, forEachWithConcurrency } = require('./assetFile');

const READ_CONCURRENCY = 8;
const BATCH_SIZE = 20;

/**
 * 割り当てられたファイルをすべて読み、数件ずつメインスレッドへ送る
 */
async function run() {
  const { projectRoot, files } = workerData;
  let batch = [];
  await forEachWithConcurrency(files, READ_CONCURRENCY, async (file) => {
    const absolutePath = path.join(projectRoot, file.relativePath);
    let entry = null;
    try {
      entry = await readAssetEntry(absolutePath, file.relativePath, file.stat);
    } catch {
      // 読めないファイルは消えたものとして扱い、全体の走査は止めない
    }
    batch.push([file.relativePath, entry]);
    if (batch.length >= BATCH_SIZE) {
      parentPort.postMessage({ type: 'entries', entries: batch });
      batch = [];
    }
  });
  if (batch.length > 0) {
    parentPort.postMessage({ type: 'entries', entries: batch });
  }
  parentPort.postMessage({ type: 'done' });
}

run().catch((error) => {
  parentPort.postMessage({ type: 'error', message: String(error && error.stack || error) });
});
