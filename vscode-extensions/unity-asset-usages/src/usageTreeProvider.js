'use strict';

// アクティブなエディタの .cs に追従して、使用箇所を「スクリプト > 種類 > アセット > GameObject」のツリーで表示する。

const path = require('path');
const vscode = require('vscode');
const { ASSET_KINDS } = require('./unityProject');

/**
 * ノードから、開く・コピーする対象を取り出す。アセットのノードなら GameObject を指定しない
 */
function targetOf(node) {
  if (node.type === 'object') {
    return node.usage;
  }
  if (node.type === 'asset') {
    const [first] = node.usages;
    return { projectRoot: first.projectRoot, assetPath: first.assetPath, line: first.line };
  }
  return null;
}

/**
 * 同じアセットの使用箇所をまとめる。並び順は元の順を保つ
 */
function groupByAsset(usages) {
  const groups = new Map();
  for (const usage of usages) {
    const key = usage.projectRoot + '\n' + usage.assetPath;
    if (!groups.has(key)) {
      groups.set(key, []);
    }
    groups.get(key).push(usage);
  }
  return [...groups.values()];
}

/**
 * ビュー「Unity アセット参照」のツリー。ノードは message / script / kind / asset / object の 5 種類
 */
class UsageTreeProvider {
  /**
   * @param {import('./indexManager').IndexManager} indexManager
   */
  constructor(indexManager) {
    this.indexManager = indexManager;
    this.scriptPath = null;
    this.changeEmitter = new vscode.EventEmitter();
    this.onDidChangeTreeData = this.changeEmitter.event;
    indexManager.onDidChange(() => this.changeEmitter.fire());
  }

  /**
   * 表示するスクリプトを切り替える。.cs 以外のエディタに移ったときは直前のスクリプトを表示したままにする
   */
  followEditor(editor) {
    if (!editor || editor.document.uri.scheme !== 'file' || !editor.document.uri.fsPath.endsWith('.cs')) {
      return;
    }
    if (editor.document.uri.fsPath !== this.scriptPath) {
      this.scriptPath = editor.document.uri.fsPath;
      this.changeEmitter.fire();
    }
  }

  /**
   * ノードの子を返す
   */
  getChildren(node) {
    if (!node) {
      return this.rootNodes();
    }
    if (node.type === 'script') {
      return ASSET_KINDS
        .map((kind) => ({ type: 'kind', kind, usages: node.usages.filter((usage) => usage.kind === kind.id) }))
        .filter((kindNode) => kindNode.usages.length > 0);
    }
    if (node.type === 'kind') {
      return groupByAsset(node.usages).map((usages) => ({ type: 'asset', usages }));
    }
    if (node.type === 'asset') {
      return node.usages.filter((usage) => usage.objectPath).map((usage) => ({ type: 'object', usage }));
    }
    return [];
  }

  /**
   * ノードの表示内容を返す
   */
  getTreeItem(node) {
    if (node.type === 'message') {
      return new vscode.TreeItem(node.label, vscode.TreeItemCollapsibleState.None);
    }
    if (node.type === 'script') {
      const item = new vscode.TreeItem(path.basename(node.scriptPath), vscode.TreeItemCollapsibleState.Expanded);
      item.iconPath = new vscode.ThemeIcon('symbol-class');
      item.description = `${node.usages.length} 件`;
      item.resourceUri = vscode.Uri.file(node.scriptPath);
      return item;
    }
    if (node.type === 'kind') {
      const item = new vscode.TreeItem(node.kind.label, vscode.TreeItemCollapsibleState.Expanded);
      item.iconPath = new vscode.ThemeIcon(node.kind.icon);
      item.description = `${groupByAsset(node.usages).length}`;
      return item;
    }
    if (node.type === 'asset') {
      return this.assetItem(node);
    }
    return this.objectItem(node);
  }

  /**
   * アセットのノード。GameObject を持たない使用箇所（ScriptableObject など）なら子を持たない
   */
  assetItem(node) {
    const [first] = node.usages;
    const hasObjects = node.usages.some((usage) => usage.objectPath);
    const item = new vscode.TreeItem(
      first.assetPath.replace(/^Assets\//, ''),
      hasObjects ? vscode.TreeItemCollapsibleState.Expanded : vscode.TreeItemCollapsibleState.None,
    );
    item.iconPath = vscode.ThemeIcon.File;
    item.resourceUri = vscode.Uri.file(path.join(first.projectRoot, first.assetPath));
    item.tooltip = `${first.assetPath}\nクリックで Unity で開く`;
    item.contextValue = 'unityAssetUsages.target';
    item.command = { command: 'unityAssetUsages.openTarget', title: 'Unity で開く', arguments: [node] };
    return item;
  }

  /**
   * GameObject のノード。ネスト経由ならその元 Prefab を添える
   */
  objectItem(node) {
    const usage = node.usage;
    const item = new vscode.TreeItem(usage.objectPath, vscode.TreeItemCollapsibleState.None);
    item.iconPath = new vscode.ThemeIcon(usage.via ? 'references' : 'symbol-field');
    item.description = usage.via ? `ネスト: ${path.basename(usage.via)}` : undefined;
    item.tooltip = `${usage.assetPath}\n${usage.objectPath}${usage.via ? `\nネスト: ${usage.via} 経由` : ''}\nクリックで Unity で開いて選択する`;
    item.contextValue = 'unityAssetUsages.target';
    item.command = { command: 'unityAssetUsages.openTarget', title: 'Unity で開く', arguments: [node] };
    return item;
  }

  /**
   * ルートのノード。状況に応じて案内のメッセージを出す
   */
  rootNodes() {
    if (!this.indexManager.hasProjects) {
      return [{ type: 'message', label: 'Unity プロジェクトが見つかりません' }];
    }
    if (!this.scriptPath) {
      return [{ type: 'message', label: 'C# スクリプトを開くと使用箇所を表示します' }];
    }
    const scriptGuid = this.indexManager.scriptGuidOf(this.scriptPath);
    if (!scriptGuid) {
      return [{ type: 'message', label: `${path.basename(this.scriptPath)} の .meta がありません` }];
    }
    const usages = this.indexManager.findUsages(scriptGuid);
    if (usages.length === 0) {
      const label = this.indexManager.isReady ? `${path.basename(this.scriptPath)}: 使用箇所なし` : 'インデックス作成中…';
      return [{ type: 'message', label }];
    }
    return [{ type: 'script', scriptPath: this.scriptPath, usages }];
  }
}

module.exports = { UsageTreeProvider, targetOf };
