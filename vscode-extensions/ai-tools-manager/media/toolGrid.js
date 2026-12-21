// ツール管理ビューの描画。拡張から受け取ったデータでカードを作り、操作を拡張へ送り返す。
// 表示する文字列は必ず textContent で入れる（HTML として解釈させない）。
(function () {
    const vscode = acquireVsCodeApi();
    const root = document.getElementById('root');

    /** 要素を作る。text を渡すと textContent に入れる */
    function element(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    }

    /** 拡張へ操作を送る */
    function post(type, extra) {
        vscode.postMessage(Object.assign({ type }, extra));
    }

    /** ボタンを作る。押したときにカードのクリック（ビューへ移動）まで伝わらないようにする */
    function button(label, className, title, onClick) {
        const node = element('button', className, label);
        node.type = 'button';
        if (title) node.title = title;
        node.addEventListener('click', event => {
            event.stopPropagation();
            onClick();
        });
        return node;
    }

    /** アイコン。SVG は mask にして文字色で塗る。無ければ頭文字を出す */
    function buildIcon(card, icon) {
        const box = element('div', 'icon');
        if (!icon) {
            box.classList.add('initial');
            box.textContent = card.initial;
            return box;
        }
        if (icon.kind === 'mask') {
            const glyph = element('span', 'glyph');
            // CSSOM で設定する（style 属性は CSP で禁止しているため）
            glyph.style.webkitMaskImage = `url("${icon.uri}")`;
            glyph.style.maskImage = `url("${icon.uri}")`;
            box.appendChild(glyph);
        } else {
            const image = element('img');
            image.src = icon.uri;
            image.alt = '';
            box.appendChild(image);
        }
        return box;
    }

    /** ホバー時の説明を作る */
    function buildTooltip(card) {
        const lines = [card.displayName];
        if (card.description) lines.push(card.description);
        lines.push(`${card.stateLabel}${card.enabled ? '' : '（無効）'}  ${card.versionText}`);
        if (card.focus.available) {
            lines.push('クリックでビューを開く');
            if (card.focus.note) lines.push(card.focus.note);
        } else if (card.focus.reason) {
            lines.push(`ビューを開けません: ${card.focus.reason}`);
        }
        return lines.join('\n');
    }

    /** カード 1 枚を作る */
    function buildCard(card, icon) {
        const node = element('div', 'card');
        node.title = buildTooltip(card);
        if (!card.enabled) node.classList.add('disabled');
        if (card.focus.available) {
            node.classList.add('clickable');
            node.tabIndex = 0;
            node.setAttribute('role', 'button');
            node.setAttribute('aria-label', `${card.displayName} のビューを開く`);
            node.addEventListener('click', () => post('action', { action: 'focus', id: card.id }));
            node.addEventListener('keydown', event => {
                if (event.target !== node || (event.key !== 'Enter' && event.key !== ' ')) return;
                event.preventDefault();
                post('action', { action: 'focus', id: card.id });
            });
        }
        if (card.menuActions.length > 0) {
            node.addEventListener('contextmenu', event => {
                event.preventDefault();
                post('action', { action: 'menu', id: card.id });
            });
        }

        const head = element('div', 'head');
        head.appendChild(buildIcon(card, icon));
        const text = element('div', 'text');
        if (card.category) text.appendChild(element('div', 'category', card.category));
        text.appendChild(element('div', 'name', card.displayName));
        const meta = element('div', 'meta');
        meta.appendChild(element('span', `state state-${card.stateKind}`, card.stateLabel));
        meta.appendChild(element('span', 'version', card.versionText));
        text.appendChild(meta);
        head.appendChild(text);
        node.appendChild(head);

        const actions = element('div', 'actions');
        if (card.primaryAction === 'install') {
            actions.appendChild(button('インストール', 'primary', null, () => post('action', { action: 'install', id: card.id })));
        } else if (card.primaryAction === 'update') {
            actions.appendChild(button('更新', 'primary', null, () => post('action', { action: 'update', id: card.id })));
        }
        if (card.canToggle) {
            const toggle = button(card.enabled ? '有効' : '無効', 'toggle',
                card.enabled ? 'クリックで無効にする（ビューを隠す）' : 'クリックで有効にする',
                () => post('action', { action: card.enabled ? 'disable' : 'enable', id: card.id }));
            toggle.setAttribute('aria-pressed', String(card.enabled));
            if (card.enabled) toggle.classList.add('on');
            actions.appendChild(toggle);
        }
        if (card.isSelf) actions.appendChild(element('span', 'self', 'このビュー'));
        if (card.menuActions.length > 0) {
            actions.appendChild(button('⋯', 'more', 'ほかの操作（ビューの場所を変える・アンインストールなど）', () => post('action', { action: 'menu', id: card.id })));
        }
        node.appendChild(actions);
        return node;
    }

    /** リポジトリが未設定のときの案内 */
    function buildWelcome() {
        const box = element('div', 'welcome');
        box.appendChild(element('p', null, '自作拡張を管理するには、ai-tools リポジトリ（vscode-extensions/ を含むフォルダ）の場所を設定してください。'));
        box.appendChild(button('リポジトリを選択', 'primary', null, () => post('action', { action: 'selectRepository' })));
        return box;
    }

    /** 配置の変え方の案内（閉じられる） */
    function buildHint() {
        const box = element('div', 'hint');
        box.appendChild(element('span', null,
            'ビューのタイトルをドラッグすると、分割・移動やアクティビティバーへの出し入れができます。カードの「⋯」→「ビューの場所を変える」からも移せます。'));
        box.appendChild(button('×', 'close', '案内を閉じる', () => post('dismissHint')));
        return box;
    }

    /** 全体を描き直す。フォーカスしていたカードは描き直した後も保つ */
    function render(state) {
        const focusedId = document.activeElement && document.activeElement.dataset ? document.activeElement.dataset.id : null;
        root.textContent = '';
        if (!state.configured) {
            root.appendChild(buildWelcome());
            return;
        }
        if (state.groups.length === 0) {
            root.appendChild(element('p', 'empty', '管理対象の拡張がありません（package.json に aiTools フィールドを持つ拡張が一覧に出ます）。'));
        }
        // カテゴリごとに分けると 1 枚だけの行が並んで縦に長くなるため、1 つのグリッドに並べてカテゴリはカードに書く
        const grid = element('div', 'grid');
        for (const group of state.groups) {
            for (const card of group.cards) {
                const node = buildCard(card, state.icons[card.id]);
                node.dataset.id = card.id;
                grid.appendChild(node);
            }
        }
        root.appendChild(grid);
        if (state.showHint) root.appendChild(buildHint());
        if (focusedId) {
            const again = root.querySelector(`[data-id="${CSS.escape(focusedId)}"]`);
            if (again) again.focus();
        }
    }

    window.addEventListener('message', event => {
        const message = event.data;
        if (message && message.type === 'update') render(message.state);
    });
    post('ready');
}());
