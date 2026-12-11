const vscode = require('vscode');

/**
 * AI Tools マネージャーから切り替える有効/無効の設定。
 * キーは package.json の aiTools.enabledSetting と、views の when 句に書いたものと揃える。
 */

const TOOL_ENABLED_SETTING = 'aiTools.tools.githubIssueLauncher.enabled';

/**
 * 拡張が有効か（一覧の定期更新や別ウィンドウからの起動要求の受け取りを動かしてよいか）を返す。
 */
function isToolEnabled() {
    return vscode.workspace.getConfiguration().get(TOOL_ENABLED_SETTING, true) !== false;
}

module.exports = { TOOL_ENABLED_SETTING, isToolEnabled };
