'use strict';

// Unity Asset Usages: C# スクリプトを使っている Unity アセットを CodeLens・ビュー・クイックピックで表示し、Unity で開く。
// ここでは各部品の生成と登録だけを行う。

const vscode = require('vscode');
const { IndexManager } = require('./src/indexManager');
const { UnityBridge, openYaml, copyAssetPath } = require('./src/unityBridge');
const { UsageCodeLensProvider } = require('./src/codeLensProvider');
const { UsageTreeProvider, targetOf } = require('./src/usageTreeProvider');
const { showUsagePicker } = require('./src/usagePicker');
const { toProjectRelative } = require('./src/unityProject');
const { TOOL_ENABLED_SETTING, isToolEnabled } = require('./src/enabledSetting');

let indexManager = null;

/**
 * コマンドの引数（URI）が無ければアクティブなエディタの URI を返す
 */
function resolveUri(uri) {
  if (uri instanceof vscode.Uri) {
    return uri;
  }
  const editor = vscode.window.activeTextEditor;
  return editor ? editor.document.uri : null;
}

/**
 * 有効ならインデックスの作成を始め（作り直し）、無効なら止める
 */
function startIfEnabled(output) {
  const task = isToolEnabled() ? indexManager.start() : indexManager.stop();
  task.catch((error) => output.appendLine(`インデックスの開始・停止に失敗しました: ${error && error.stack || error}`));
}

/**
 * 拡張の起動。インデックスの作成を始め、CodeLens・ビュー・コマンドを登録する
 * @param {vscode.ExtensionContext} context
 */
function activate(context) {
  const output = vscode.window.createOutputChannel('Unity Asset Usages');
  indexManager = new IndexManager(context, output);
  const unityBridge = new UnityBridge(output);
  const treeProvider = new UsageTreeProvider(indexManager);
  treeProvider.followEditor(vscode.window.activeTextEditor);

  context.subscriptions.push(
    output,
    vscode.languages.registerCodeLensProvider({ language: 'csharp', scheme: 'file' }, new UsageCodeLensProvider(indexManager)),
    vscode.window.registerTreeDataProvider('unityAssetUsages.usages', treeProvider),
    vscode.window.onDidChangeActiveTextEditor((editor) => treeProvider.followEditor(editor)),
    vscode.window.onDidChangeWindowState((state) => {
      if (state.focused) {
        indexManager.refreshIfStale();
      }
    }),
    vscode.workspace.onDidChangeWorkspaceFolders(() => startIfEnabled(output)),
    vscode.workspace.onDidChangeConfiguration((event) => {
      if (event.affectsConfiguration(TOOL_ENABLED_SETTING)
        || ['scanFolders', 'fileExtensions', 'excludeFolders'].some((key) => event.affectsConfiguration(`unityAssetUsages.${key}`))) {
        startIfEnabled(output);
      }
    }),

    vscode.commands.registerCommand('unityAssetUsages.showUsages', async (uri) => {
      if (!isToolEnabled()) {
        vscode.window.showInformationMessage('Unity Asset Usages は無効になっています（AI Tools のツール管理ビューで有効にできます）。');
        return;
      }
      const scriptUri = resolveUri(uri);
      if (!scriptUri || !scriptUri.fsPath.endsWith('.cs')) {
        vscode.window.showInformationMessage('C# スクリプトを開いてから実行してください。');
        return;
      }
      await showUsagePicker(indexManager, unityBridge, scriptUri);
    }),
    vscode.commands.registerCommand('unityAssetUsages.rebuildIndex', async () => {
      if (!isToolEnabled()) {
        return;
      }
      if (!indexManager.hasProjects) {
        await indexManager.start();
        return;
      }
      await indexManager.refreshAll(true);
      vscode.window.setStatusBarMessage('Unity アセット参照: インデックスを再構築しました', 3000);
    }),
    vscode.commands.registerCommand('unityAssetUsages.openAssetInUnity', async (uri) => {
      const assetUri = resolveUri(uri);
      const projectRoot = assetUri ? indexManager.projectRootOf(assetUri.fsPath) : null;
      if (!projectRoot) {
        vscode.window.showWarningMessage('Unity プロジェクト内のアセットではありません。');
        return;
      }
      await unityBridge.openInUnity({ projectRoot, assetPath: toProjectRelative(projectRoot, assetUri.fsPath) });
    }),
    vscode.commands.registerCommand('unityAssetUsages.openTarget', (node) => unityBridge.openInUnity(targetOf(node))),
    vscode.commands.registerCommand('unityAssetUsages.openYaml', (node) => openYaml(targetOf(node))),
    vscode.commands.registerCommand('unityAssetUsages.copyPath', (node) => copyAssetPath(targetOf(node))),
  );

  startIfEnabled(output);
}

/**
 * 拡張の終了。書き込み待ちのキャッシュを書く
 */
async function deactivate() {
  if (indexManager) {
    await indexManager.dispose();
  }
}

module.exports = { activate, deactivate };
