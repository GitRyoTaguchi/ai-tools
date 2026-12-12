// 詳細 Webview のボタン。data-* 属性をそのまま拡張側へ送る
(function () {
    const vscode = acquireVsCodeApi();
    document.addEventListener('click', event => {
        const target = event.target.closest('button[data-action]');
        if (!target) return;
        vscode.postMessage(Object.assign({}, target.dataset));
    });
})();
