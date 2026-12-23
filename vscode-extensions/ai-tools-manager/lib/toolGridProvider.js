const vscode = require('vscode');
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

/**
 * ツール管理ビュー（Webview）。拡張ごとのカードを並べ、ボタンやクリックの操作を拡張側へ渡す。
 * 描画は media/toolGrid.js が行い、ここからは表示用のデータだけを送る。
 */

/** アイコンとして読むファイルの上限（これより大きいものは頭文字で代用する） */
const MAX_ICON_BYTES = 64 * 1024;
/** アイコンの拡張子ごとの MIME タイプ */
const ICON_MIME_TYPES = Object.freeze({ '.svg': 'image/svg+xml', '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg' });

/**
 * ツール管理ビューの WebviewViewProvider。
 */
class ToolGridProvider {
    /**
     * @param {vscode.Uri} extensionUri マネージャーのフォルダ（media/ を読むため）
     * @param {(message: {type: string, action?: string, id?: string}) => void} onMessage Webview からの操作を受け取る関数
     */
    constructor(extensionUri, onMessage) {
        this.extensionUri = extensionUri;
        this.onMessage = onMessage;
        /** @type {vscode.WebviewView | null} */
        this.view = null;
        this.state = null;
        this.badge = undefined;
        /** アイコンのファイルパス → { mtimeMs, icon } */
        this.iconCache = new Map();
    }

    /**
     * ビューが初めて表示されたときに VSCode から呼ばれる。
     * @param {vscode.WebviewView} webviewView
     */
    resolveWebviewView(webviewView) {
        this.view = webviewView;
        const mediaUri = vscode.Uri.joinPath(this.extensionUri, 'media');
        webviewView.webview.options = { enableScripts: true, localResourceRoots: [mediaUri] };
        webviewView.webview.html = this.buildHtml(webviewView.webview, mediaUri);
        webviewView.badge = this.badge;
        webviewView.webview.onDidReceiveMessage(message => {
            if (message && message.type === 'ready') {
                this.postState();
                return;
            }
            this.onMessage(message);
        });
        webviewView.onDidDispose(() => {
            this.view = null;
        });
    }

    /**
     * 表示するデータを差し替える。ビューがまだ作られていなければ、作られたときに送る。
     * @param {{configured: boolean, groups: object[], showHint: boolean}} state
     * @param {object[]} entries status.evaluateAll の結果（アイコンのファイルを読むため）
     */
    setState(state, entries) {
        const icons = {};
        for (const entry of entries) {
            const icon = this.loadIcon(entry.iconPath);
            if (icon) icons[entry.id] = icon;
        }
        this.state = { ...state, icons };
        this.postState();
    }

    /**
     * ビューのバッジ（更新ありの件数）を設定する。ビューが作られる前は覚えておき、作られたときに付ける。
     */
    setBadge(badge) {
        this.badge = badge;
        if (this.view) this.view.badge = badge;
    }

    /**
     * ビューにフォーカスする。
     */
    focus() {
        if (this.view) this.view.show(false);
    }

    /**
     * いまのデータを Webview へ送る。
     */
    postState() {
        if (!this.view || !this.state) return;
        this.view.webview.postMessage({ type: 'update', state: this.state });
    }

    /**
     * アイコンのファイルを data URI にして返す。SVG は Webview 側で文字色に合わせて塗るため mask として扱う。
     * 読めない・大きすぎる・対応していない形式なら null を返す（頭文字で代用する）。
     * @param {string|null} iconPath
     * @returns {{kind: 'mask' | 'image', uri: string} | null}
     */
    loadIcon(iconPath) {
        if (!iconPath) return null;
        const mime = ICON_MIME_TYPES[path.extname(iconPath).toLowerCase()];
        if (!mime) return null;
        let stat;
        try {
            stat = fs.statSync(iconPath);
        } catch {
            return null;
        }
        const cached = this.iconCache.get(iconPath);
        if (cached && cached.mtimeMs === stat.mtimeMs) return cached.icon;

        let icon = null;
        if (stat.size <= MAX_ICON_BYTES) {
            try {
                const data = fs.readFileSync(iconPath).toString('base64');
                icon = { kind: mime === 'image/svg+xml' ? 'mask' : 'image', uri: `data:${mime};base64,${data}` };
            } catch {
                icon = null;
            }
        }
        this.iconCache.set(iconPath, { mtimeMs: stat.mtimeMs, icon });
        return icon;
    }

    /**
     * Webview の HTML を作る。スクリプトは nonce 付きの media/toolGrid.js だけを許可する。
     * 表示する文字列はすべてスクリプト側で textContent に入れるため、HTML には埋め込まない。
     */
    buildHtml(webview, mediaUri) {
        const nonce = crypto.randomBytes(16).toString('base64');
        const scriptUri = webview.asWebviewUri(vscode.Uri.joinPath(mediaUri, 'toolGrid.js'));
        const styleUri = webview.asWebviewUri(vscode.Uri.joinPath(mediaUri, 'toolGrid.css'));
        const csp = [
            "default-src 'none'",
            `img-src ${webview.cspSource} data:`,
            `style-src ${webview.cspSource}`,
            `script-src 'nonce-${nonce}'`,
        ].join('; ');
        return `<!DOCTYPE html>
<html lang="ja">
<head>
<meta charset="UTF-8">
<meta http-equiv="Content-Security-Policy" content="${csp}">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<link rel="stylesheet" href="${styleUri}">
<title>ツール管理</title>
</head>
<body>
<div id="root"></div>
<script nonce="${nonce}" src="${scriptUri}"></script>
</body>
</html>`;
    }
}

module.exports = { ToolGridProvider };
