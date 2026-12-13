'use strict';

// VSCode なしで Unity プロジェクトを走査し、検出結果と処理時間を表示する確認用スクリプト。
//
//   node test/scanProject.js <Unity プロジェクトのルート> [スクリプト(.cs)のパス ...] [--no-worker] [--all]
//
// スクリプトを省略すると、Assets 配下の .cs のうち使用箇所があるものを一覧にする（--all で 0 件も出す）。

const fs = require('fs');
const path = require('path');
const { AssetIndex } = require('../src/assetIndex');
const { readGuidOfFile, ASSET_KINDS } = require('../src/unityProject');

/**
 * ディレクトリ配下の .cs を再帰的に集める
 */
function collectScripts(directory, result) {
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    const fullPath = path.join(directory, entry.name);
    if (entry.isDirectory()) {
      collectScripts(fullPath, result);
    } else if (entry.name.endsWith('.cs')) {
      result.push(fullPath);
    }
  }
  return result;
}

/**
 * 使用数を CodeLens と同じ書式にする
 */
function formatCounts(counts) {
  return ASSET_KINDS.filter((kind) => counts[kind.id] > 0).map((kind) => `${kind.label} ${counts[kind.id]}`).join(' / ');
}

/**
 * 1 スクリプトの使用箇所を表示する
 */
function printUsages(index, scriptPath, showZero) {
  const guid = readGuidOfFile(scriptPath);
  if (!guid) {
    console.log(`${scriptPath}: .meta がありません`);
    return { direct: 0, nested: 0 };
  }
  const usages = index.findUsages(guid);
  if (usages.length === 0 && !showZero) {
    return { direct: 0, nested: 0 };
  }
  const direct = usages.filter((usage) => !usage.via).length;
  console.log(`\n${path.basename(scriptPath)}  [${formatCounts(index.countAssetsByKind(guid)) || '使用なし'}]  直接 ${direct} / ネスト経由 ${usages.length - direct}`);
  for (const usage of usages) {
    const via = usage.via ? `  (ネスト: ${path.basename(usage.via)} 経由)` : '';
    console.log(`  ${usage.assetPath}:${usage.line}  ${usage.objectPath || '-'}  fileID=${usage.gameObjectId}${via}`);
  }
  return { direct, nested: usages.length - direct };
}

/**
 * 引数を読み、走査と検索を行って結果を表示する
 */
async function main() {
  const args = process.argv.slice(2);
  const flags = new Set(args.filter((arg) => arg.startsWith('--')));
  const [projectRoot, ...scriptPaths] = args.filter((arg) => !arg.startsWith('--'));
  if (!projectRoot) {
    console.error('使い方: node test/scanProject.js <Unity プロジェクトのルート> [スクリプト(.cs)のパス ...] [--no-worker] [--all]');
    process.exit(1);
  }
  const root = path.resolve(projectRoot);
  const index = new AssetIndex(root, { useWorker: !flags.has('--no-worker') });

  const scanStart = process.hrtime.bigint();
  const result = await index.refresh();
  const scanMs = Number(process.hrtime.bigint() - scanStart) / 1e6;

  const secondStart = process.hrtime.bigint();
  await index.refresh();
  const secondMs = Number(process.hrtime.bigint() - secondStart) / 1e6;

  const targets = scriptPaths.length > 0 ? scriptPaths.map((scriptPath) => path.resolve(scriptPath)) : collectScripts(path.join(root, 'Assets'), []);
  const searchStart = process.hrtime.bigint();
  let usedScripts = 0;
  let directTotal = 0;
  let nestedTotal = 0;
  for (const scriptPath of targets) {
    const { direct, nested } = printUsages(index, scriptPath, flags.has('--all') || scriptPaths.length > 0);
    if (direct + nested > 0) {
      usedScripts++;
    }
    directTotal += direct;
    nestedTotal += nested;
  }
  const searchMs = Number(process.hrtime.bigint() - searchStart) / 1e6;

  const binaryFiles = index.binaryFiles();
  console.log('\n--- 集計 ---');
  console.log(`走査ファイル数: ${result.total}（読み込み ${result.scanned}、バイナリ ${binaryFiles.length}）`);
  console.log(`初回作成: ${scanMs.toFixed(1)} ms / 変更なしの再確認: ${secondMs.toFixed(1)} ms`);
  console.log(`スクリプト ${targets.length} 件中、使用箇所あり ${usedScripts} 件（直接 ${directTotal} / ネスト経由 ${nestedTotal}）`);
  console.log(`検索: ${searchMs.toFixed(1)} ms（${targets.length} 件）`);
  console.log(`メモリ: ${(process.memoryUsage().heapUsed / 1024 / 1024).toFixed(1)} MB`);
  for (const binaryFile of binaryFiles) {
    console.log(`  バイナリ: ${binaryFile}`);
  }
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
