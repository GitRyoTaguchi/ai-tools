'use strict';

// AI Tools マネージャーから切り替える有効/無効の設定。
// キーは package.json の aiTools.enabledSetting と、views の when 句に書いたものと揃える。

const vscode = require('vscode');

const TOOL_ENABLED_SETTING = 'aiTools.tools.unityAssetUsages.enabled';

/**
 * 拡張が有効か（インデックス作成・ファイル監視・CodeLens を動かしてよいか）を返す
 */
function isToolEnabled() {
  return vscode.workspace.getConfiguration().get(TOOL_ENABLED_SETTING, true) !== false;
}

module.exports = { TOOL_ENABLED_SETTING, isToolEnabled };
