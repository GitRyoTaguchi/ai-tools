'use strict';

// スクリプトの使用箇所をクイックピックで一覧にする。Enter で Unity で開き、行のボタンで YAML を開く・パスをコピーする。

const path = require('path');
const vscode = require('vscode');
const { ASSET_KINDS } = require('./unityProject');
const { openYaml, copyAssetPath } = require('./unityBridge');

const OPEN_YAML_BUTTON = { iconPath: new vscode.ThemeIcon('go-to-file'), tooltip: 'YAML をテキストで開く（該当行へ）' };
const COPY_PATH_BUTTON = { iconPath: new vscode.ThemeIcon('copy'), tooltip: 'パスをコピー' };

/**
 * 使用箇所 1 件をクイックピックの行にする
 */
function toItem(usage, scriptName) {
  const kind = ASSET_KINDS.find((candidate) => candidate.id === usage.kind);
  return {
    label: `$(${kind.icon}) ${usage.assetPath}`,
    description: usage.objectPath ? `${usage.objectPath} (${scriptName})` : scriptName,
    detail: usage.via ? `ネスト: ${path.basename(usage.via)} 経由` : undefined,
    buttons: [OPEN_YAML_BUTTON, COPY_PATH_BUTTON],
    usage,
  };
}

/**
 * スクリプトの使用箇所をクイックピックで表示する
 * @param {import('./indexManager').IndexManager} indexManager
 * @param {import('./unityBridge').UnityBridge} unityBridge
 * @param {vscode.Uri} scriptUri
 */
async function showUsagePicker(indexManager, unityBridge, scriptUri) {
  const scriptGuid = indexManager.scriptGuidOf(scriptUri.fsPath);
  const scriptName = path.basename(scriptUri.fsPath, '.cs');
  if (!scriptGuid) {
    vscode.window.showInformationMessage(`${scriptName}.cs の .meta が見つかりません。Unity で一度読み込まれたスクリプトか確認してください。`);
    return;
  }
  const usages = indexManager.findUsages(scriptGuid);
  if (usages.length === 0) {
    const suffix = indexManager.isReady ? '' : '（インデックス作成中のため、結果が足りない可能性があります）';
    vscode.window.showInformationMessage(`${scriptName} を使っている Unity アセットはありません${suffix}`);
    return;
  }

  const items = [];
  for (const kind of ASSET_KINDS) {
    const ofKind = usages.filter((usage) => usage.kind === kind.id);
    if (ofKind.length === 0) {
      continue;
    }
    items.push({ label: kind.label, kind: vscode.QuickPickItemKind.Separator });
    items.push(...ofKind.map((usage) => toItem(usage, scriptName)));
  }

  const picker = vscode.window.createQuickPick();
  picker.title = `${scriptName} の Unity アセットでの使用箇所（${usages.length} 件）`;
  picker.placeholder = 'Enter で Unity で開く。アセットパス・GameObject のパスで絞り込める';
  picker.matchOnDescription = true;
  picker.matchOnDetail = true;
  picker.items = items;
  picker.onDidTriggerItemButton(async ({ button, item }) => {
    if (button === OPEN_YAML_BUTTON) {
      picker.hide();
      await openYaml(item.usage);
    } else if (button === COPY_PATH_BUTTON) {
      await copyAssetPath(item.usage);
    }
  });
  picker.onDidAccept(async () => {
    const [selected] = picker.selectedItems;
    picker.hide();
    if (selected && selected.usage) {
      await unityBridge.openInUnity(selected.usage);
    }
  });
  picker.onDidHide(() => picker.dispose());
  picker.show();
}

module.exports = { showUsagePicker };
