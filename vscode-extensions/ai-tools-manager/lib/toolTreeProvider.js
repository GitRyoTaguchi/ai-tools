const vscode = require('vscode');
const { State } = require('./status');

/**
 * ツール管理ビュー。status.evaluateAll の結果を 1 行ずつ表示する。
 * 行のボタンの出し分けは contextValue に並べたフラグを package.json の menus の when 句で見て行う。
 */

/** 状態ごとのアイコンと説明 */
const STATE_PRESENTATION = {
    [State.notInstalled]: { icon: 'circle-large-outline', color: undefined, label: '未インストール' },
    [State.upToDate]: { icon: 'pass', color: 'testing.iconPassed', label: '最新' },
    [State.updateAvailable]: { icon: 'arrow-circle-up', color: 'notificationsInfoIcon.foreground', label: '更新あり' },
    [State.orphaned]: { icon: 'warning', color: 'notificationsWarningIcon.foreground', label: 'リポジトリに無い' },
};

/**
 * ツール管理ビューの TreeDataProvider。
 */
class ToolTreeProvider {
    /**
     * 空の一覧で作る。
     * @param {string} selfId マネージャー自身の拡張 ID（小文字。一覧からアンインストールさせないため）
     */
    constructor(selfId) {
        this.selfId = selfId;
        this.entries = [];
        this.emitter = new vscode.EventEmitter();
        this.onDidChangeTreeData = this.emitter.event;
    }

    /**
     * 表示する一覧を差し替えて再描画する。
     * @param {object[]} entries status.evaluateAll の結果
     */
    setEntries(entries) {
        this.entries = entries;
        this.emitter.fire(undefined);
    }

    /**
     * 一覧の行を返す。子は持たない。
     */
    getChildren(entry) {
        return entry ? [] : this.entries;
    }

    /**
     * 1 行ぶんの表示を作る。
     */
    getTreeItem(entry) {
        const item = new vscode.TreeItem(entry.displayName, vscode.TreeItemCollapsibleState.None);
        item.id = entry.id.toLowerCase();
        item.description = this.buildDescription(entry);
        item.tooltip = this.buildTooltip(entry);
        item.iconPath = this.buildIcon(entry);
        item.contextValue = this.buildContextValue(entry);
        return item;
    }

    /**
     * 行の右に出すバージョンと状態の文字列を作る。
     */
    buildDescription(entry) {
        if (entry.pending === 'uninstall') return `v${entry.installedVersion}  再読み込みでアンインストール`;
        if (entry.pending === 'install') return `v${entry.version}  再読み込みで反映`;

        let text;
        switch (entry.state) {
            case State.notInstalled:
                text = `未インストール (v${entry.version})`;
                break;
            case State.updateAvailable:
                text = `v${entry.installedVersion} → v${entry.version}  更新あり`;
                break;
            case State.orphaned:
                text = `v${entry.installedVersion}  リポジトリに無い`;
                break;
            default:
                text = `v${entry.installedVersion}`;
        }
        return entry.enabled ? text : `${text}  無効`;
    }

    /**
     * ホバー時の詳細を作る。
     */
    buildTooltip(entry) {
        const lines = [
            `**${entry.displayName}**`,
            '',
            entry.description,
            '',
            `- ID: \`${entry.id}\``,
            `- 状態: ${STATE_PRESENTATION[entry.state].label}${entry.enabled ? '' : '（無効）'}`,
            `- インストール済み: ${entry.installedVersion ? `v${entry.installedVersion}` : 'なし'}`,
            `- リポジトリ: ${entry.version ? `v${entry.version}` : 'なし'}`,
        ];
        if (entry.category) lines.push(`- カテゴリ: ${entry.category}`);
        return new vscode.MarkdownString(lines.join('\n'));
    }

    /**
     * 状態のアイコンを返す。再読み込み待ちと無効は、元の状態より優先して見せる。
     */
    buildIcon(entry) {
        if (entry.pending) return new vscode.ThemeIcon('debug-restart', new vscode.ThemeColor('notificationsInfoIcon.foreground'));
        if (entry.state !== State.updateAvailable && !entry.enabled) {
            return new vscode.ThemeIcon('circle-slash', new vscode.ThemeColor('disabledForeground'));
        }
        const presentation = STATE_PRESENTATION[entry.state];
        return new vscode.ThemeIcon(presentation.icon, presentation.color ? new vscode.ThemeColor(presentation.color) : undefined);
    }

    /**
     * menus の when 句で使うフラグを空白区切りで並べる。
     */
    buildContextValue(entry) {
        const installed = entry.installedVersion !== null && entry.pending !== 'uninstall';
        const flags = ['aiTool'];
        if (!entry.pending) {
            if (entry.state === State.notInstalled) flags.push('canInstall');
            if (entry.state === State.updateAvailable) flags.push('canUpdate');
            if (installed && entry.id.toLowerCase() !== this.selfId) flags.push('canUninstall');
        }
        if (installed && entry.enabledSetting) flags.push(entry.enabled ? 'canDisable' : 'canEnable');
        if (installed) flags.push('installed');
        if (entry.folderPath) flags.push('hasFolder');
        return flags.join(' ');
    }
}

module.exports = { ToolTreeProvider };
