'use strict';

// スクリプトのクラス宣言の上に、Unity アセットでの使用数を CodeLens で出す。インデックスを引くだけでアセットは読まない。

const path = require('path');
const vscode = require('vscode');
const { ASSET_KINDS } = require('./unityProject');

/**
 * ファイル名と同じ名前のクラス宣言の行番号（0 始まり）。見つからなければ -1
 */
function findClassDeclarationLine(document, className) {
  const escaped = className.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const pattern = new RegExp(`^\\s*(?:\\[.*\\]\\s*)*(?:(?:public|internal|protected|private|sealed|abstract|partial|static|unsafe|new|file)\\s+)*class\\s+${escaped}\\b`);
  for (let line = 0; line < document.lineCount; line++) {
    if (pattern.test(document.lineAt(line).text)) {
      return line;
    }
  }
  return -1;
}

/**
 * 種類ごとの数を「Prefab 3 / シーン 1」の形にする。0 件の種類は省く
 */
function formatCounts(counts) {
  return ASSET_KINDS.filter((kind) => counts[kind.id] > 0).map((kind) => `${kind.label} ${counts[kind.id]}`).join(' / ');
}

/**
 * クラス宣言の上に使用数を出す CodeLens。インデックスが変わると再描画される
 */
class UsageCodeLensProvider {
  /**
   * @param {import('./indexManager').IndexManager} indexManager
   */
  constructor(indexManager) {
    this.indexManager = indexManager;
    this.onDidChangeCodeLenses = indexManager.onDidChange;
  }

  /**
   * ファイル名と同じクラスの宣言に CodeLens を 1 つ付ける
   */
  provideCodeLenses(document) {
    const config = vscode.workspace.getConfiguration('unityAssetUsages.codeLens');
    if (!config.get('enabled') || !this.indexManager.hasProjects) {
      return [];
    }
    const scriptGuid = this.indexManager.scriptGuidOf(document.uri.fsPath);
    if (!scriptGuid) {
      return [];
    }
    const line = findClassDeclarationLine(document, path.basename(document.uri.fsPath, '.cs'));
    if (line < 0) {
      return [];
    }
    const range = new vscode.Range(line, 0, line, 0);

    if (!this.indexManager.isReady) {
      return [new vscode.CodeLens(range, { title: 'Unity: インデックス作成中…', command: '' })];
    }
    const summary = formatCounts(this.indexManager.countAssetsByKind(scriptGuid));
    if (!summary && !config.get('showZero')) {
      return [];
    }
    return [new vscode.CodeLens(range, {
      title: `Unity: ${summary || '使用なし'}`,
      tooltip: 'このスクリプトを使っている Unity アセットを表示する',
      command: 'unityAssetUsages.showUsages',
      arguments: [document.uri],
    })];
  }
}

module.exports = { UsageCodeLensProvider };
