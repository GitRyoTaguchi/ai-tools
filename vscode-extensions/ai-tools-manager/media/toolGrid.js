// ツール管理ビューの描画。拡張から受け取ったデータでカードを作り、操作を拡張へ送り返す。
// 表示する文字列は必ず textContent で入れる（HTML として解釈させない）。
(function () {
    const vscode = acquireVsCodeApi();
    const root = document.getElementById('root');
    /** ドラッグ中のカードを表す dataTransfer の型 */
    const DRAG_TYPE = 'application/x-ai-tools-card';
    /** カードをドロップできる移動先。target は拡張側の moveViewTo の移動先と同じ値 */
    const DROP_TARGETS = [
        { target: 'aiTools', label: 'AI Tools', detail: 'AI Tools の中へ戻す' },
        { target: 'explorer', label: 'エクスプローラー', detail: 'エクスプローラーの中へ移す' },
        { target: 'pick', label: '新しいアイコン・その他', detail: 'VSCode の移動先の選択画面を開く' },
    ];
    /** ドラッグ中のカードの拡張 ID（ドラッグしていなければ null） */
    let draggingId = null;
    /** ドラッグ中に届いた表示の更新。描き直すとドラッグ中の要素が消えるため、ドラッグが終わってから描く */
    let deferredState = null;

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

    /** 目のアイコン（表示中は開いた目、非表示は斜線の入った目）を SVG で作る */
    function eyeIcon(visible) {
        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('aria-hidden', 'true');
        const shapes = [
            ['path', { d: 'M2 12s3.6-6.5 10-6.5S22 12 22 12s-3.6 6.5-10 6.5S2 12 2 12z' }],
            ['circle', { cx: '12', cy: '12', r: '3' }],
        ];
        if (!visible) shapes.push(['path', { d: 'M4 4l16 16' }]);
        for (const [tag, attributes] of shapes) {
            const shape = document.createElementNS(ns, tag);
            for (const [name, value] of Object.entries(attributes)) shape.setAttribute(name, value);
            svg.appendChild(shape);
        }
        return svg;
    }

    /** ビューの表示・非表示を切り替える目のボタン */
    function visibilityButton(card) {
        const label = card.enabled
            ? `${card.displayName} のビューを隠す（無効にして処理も止める）`
            : `${card.displayName} のビューを表示する（有効にする）`;
        const node = button('', card.enabled ? 'visibility on' : 'visibility off', label,
            () => post('action', { action: card.enabled ? 'disable' : 'enable', id: card.id }));
        node.setAttribute('aria-label', label);
        node.setAttribute('aria-pressed', String(card.enabled));
        node.appendChild(eyeIcon(card.enabled));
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
        lines.push(`${card.stateLabel}${card.enabled ? '' : '（非表示）'}  ${card.versionText}`);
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
        if (card.canMoveView) makeDraggable(node, card);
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
        if (card.canToggle) actions.appendChild(visibilityButton(card));
        if (card.isSelf) actions.appendChild(element('span', 'self', 'このビュー'));
        if (card.menuActions.length > 0) {
            actions.appendChild(button('⋯', 'more', 'ほかの操作（ビューの場所を変える・アンインストールなど）', () => post('action', { action: 'menu', id: card.id })));
        }
        node.appendChild(actions);
        return node;
    }

    /** カードをドラッグできるようにする。ドラッグ中は移動先の枠を出す */
    function makeDraggable(node, card) {
        node.draggable = true;
        node.classList.add('draggable');
        node.addEventListener('dragstart', event => {
            draggingId = card.id;
            event.dataTransfer.effectAllowed = 'move';
            event.dataTransfer.setData(DRAG_TYPE, card.id);
            node.classList.add('dragging');
            document.body.classList.add('dragging');
        });
        node.addEventListener('dragend', () => {
            draggingId = null;
            node.classList.remove('dragging');
            document.body.classList.remove('dragging');
            if (deferredState) {
                const state = deferredState;
                deferredState = null;
                render(state);
            }
        });
    }

    /** ドラッグ中に出す移動先の枠 */
    function buildDropZones() {
        const box = element('div', 'drop-zones');
        box.appendChild(element('div', 'drop-title', 'ここにドロップしてビューを移す'));
        const row = element('div', 'drop-row');
        for (const zone of DROP_TARGETS) {
            const target = element('div', 'drop-target');
            target.title = zone.detail;
            target.appendChild(element('div', 'drop-label', zone.label));
            target.appendChild(element('div', 'drop-detail', zone.detail));
            target.addEventListener('dragover', event => {
                if (!event.dataTransfer.types.includes(DRAG_TYPE)) return;
                event.preventDefault();
                event.dataTransfer.dropEffect = 'move';
                target.classList.add('over');
            });
            target.addEventListener('dragleave', () => target.classList.remove('over'));
            target.addEventListener('drop', event => {
                event.preventDefault();
                target.classList.remove('over');
                const id = event.dataTransfer.getData(DRAG_TYPE) || draggingId;
                if (id) post('action', { action: 'moveViewTo', id, target: zone.target });
            });
            row.appendChild(target);
        }
        box.appendChild(row);
        return box;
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
            'カードをドラッグすると、ビューを AI Tools・エクスプローラー・新しいアイコンなどへ移せます。ビューのタイトルを直接ドラッグして、分割・移動やアクティビティバーへの出し入れもできます。'));
        box.appendChild(button('×', 'close', '案内を閉じる', () => post('dismissHint')));
        return box;
    }

    /** 全体を描き直す。フォーカスしていたカードは描き直した後も保つ */
    function render(state) {
        if (draggingId) {
            deferredState = state;
            return;
        }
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
        if (grid.querySelector('.draggable')) root.insertBefore(buildDropZones(), grid);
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
