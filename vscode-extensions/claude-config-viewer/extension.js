const vscode = require('vscode');
const fs = require('fs');
const path = require('path');
const os = require('os');
const contextUsage = require('./contextUsage');
const { TOOL_ENABLED_SETTING, isToolEnabled } = require('./enabledSetting');

/**
 * Markdown ファイル先頭の frontmatter (--- ... ---) から
 * name / description を取り出す。なければ空を返す。
 */
function parseFrontmatter(filePath) {
    const result = { name: '', description: '' };
    let text;
    try {
        text = fs.readFileSync(filePath, 'utf8');
    } catch {
        return result;
    }
    const m = text.match(/^---\r?\n([\s\S]*?)\r?\n---/);
    if (!m) return result;
    for (const line of m[1].split(/\r?\n/)) {
        const kv = line.match(/^(name|description):\s*(.*)$/);
        if (kv) result[kv[1]] = kv[2].trim();
    }
    return result;
}

function exists(p) {
    try {
        fs.accessSync(p);
        return true;
    } catch {
        return false;
    }
}

function listDirs(p) {
    try {
        return fs.readdirSync(p, { withFileTypes: true })
            .filter(e => e.isDirectory())
            .map(e => e.name);
    } catch {
        return [];
    }
}

function listMdFiles(p) {
    try {
        return fs.readdirSync(p, { withFileTypes: true })
            .filter(e => e.isFile() && e.name.endsWith('.md'))
            .map(e => e.name);
    } catch {
        return [];
    }
}

/** ツリーの1ノード */
class Node {
    constructor(label, options = {}) {
        this.label = label;
        this.description = options.description || '';
        this.tooltip = options.tooltip || '';
        this.filePath = options.filePath || null; // クリックで開くファイル
        this.children = options.children || [];
        this.iconId = options.iconId || null;
        this.expanded = options.expanded || false;
    }
}

/** スキルフォルダ (skills/<name>/SKILL.md) を Node 配列にする */
function collectSkills(skillsDir) {
    const nodes = [];
    for (const dir of listDirs(skillsDir)) {
        const skillMd = path.join(skillsDir, dir, 'SKILL.md');
        if (!exists(skillMd)) continue;
        const fm = parseFrontmatter(skillMd);
        nodes.push(new Node(fm.name || dir, {
            description: fm.description,
            tooltip: fm.description || skillMd,
            filePath: skillMd,
            iconId: 'tools',
        }));
    }
    return nodes;
}

/** *.md ファイル群 (agents/, commands/) を Node 配列にする */
function collectMdEntries(dir, iconId) {
    const nodes = [];
    for (const file of listMdFiles(dir)) {
        const full = path.join(dir, file);
        const fm = parseFrontmatter(full);
        nodes.push(new Node(fm.name || file.replace(/\.md$/, ''), {
            description: fm.description,
            tooltip: fm.description || full,
            filePath: full,
            iconId,
        }));
    }
    return nodes;
}

/** CLAUDE.md 系ルールファイルを Node 配列にする */
function collectRules(candidates) {
    const nodes = [];
    for (const c of candidates) {
        if (!exists(c.path)) continue;
        nodes.push(new Node(c.label, {
            tooltip: c.path,
            filePath: c.path,
            iconId: 'law',
        }));
    }
    return nodes;
}

/** ~/.claude またはプロジェクトの .claude 1か所ぶんのカテゴリノードを作る */
function buildScopeChildren(claudeDir, ruleCandidates) {
    const categories = [
        new Node('スキル', { children: collectSkills(path.join(claudeDir, 'skills')), iconId: 'tools' }),
        new Node('サブエージェント', { children: collectMdEntries(path.join(claudeDir, 'agents'), 'robot'), iconId: 'robot' }),
        new Node('コマンド', { children: collectMdEntries(path.join(claudeDir, 'commands'), 'terminal'), iconId: 'terminal' }),
        new Node('ルール (CLAUDE.md)', { children: collectRules(ruleCandidates), iconId: 'law' }),
    ];
    for (const cat of categories) {
        cat.description = `${cat.children.length}`;
        cat.expanded = cat.children.length > 0;
        if (cat.children.length === 0) {
            cat.children.push(new Node('(なし)', { iconId: 'circle-slash' }));
        }
    }
    return categories;
}

class ClaudeConfigProvider {
    constructor() {
        this._emitter = new vscode.EventEmitter();
        this.onDidChangeTreeData = this._emitter.event;
    }

    refresh() {
        this._emitter.fire(undefined);
    }

    getTreeItem(node) {
        const collapsible = node.children.length > 0
            ? (node.expanded ? vscode.TreeItemCollapsibleState.Expanded : vscode.TreeItemCollapsibleState.Collapsed)
            : vscode.TreeItemCollapsibleState.None;
        const item = new vscode.TreeItem(node.label, collapsible);
        item.description = node.description;
        item.tooltip = node.tooltip || undefined;
        if (node.iconId) item.iconPath = new vscode.ThemeIcon(node.iconId);
        if (node.filePath) {
            item.resourceUri = vscode.Uri.file(node.filePath);
            item.command = {
                command: 'vscode.open',
                title: '開く',
                arguments: [vscode.Uri.file(node.filePath)],
            };
        }
        return item;
    }

    getChildren(node) {
        if (node) return node.children;
        return this.buildRoots();
    }

    buildRoots() {
        const roots = [];

        const userClaude = path.join(os.homedir(), '.claude');
        const userRoot = new Node('ユーザー (~/.claude)', { iconId: 'home', expanded: true });
        userRoot.children = buildScopeChildren(userClaude, [
            { label: 'グローバル CLAUDE.md', path: path.join(userClaude, 'CLAUDE.md') },
        ]);
        roots.push(userRoot);

        for (const folder of vscode.workspace.workspaceFolders || []) {
            const wsPath = folder.uri.fsPath;
            const wsRoot = new Node(`プロジェクト: ${folder.name}`, { iconId: 'root-folder', expanded: true });
            wsRoot.children = buildScopeChildren(path.join(wsPath, '.claude'), [
                { label: 'CLAUDE.md', path: path.join(wsPath, 'CLAUDE.md') },
                { label: 'CLAUDE.local.md', path: path.join(wsPath, 'CLAUDE.local.md') },
                { label: '.claude/CLAUDE.md', path: path.join(wsPath, '.claude', 'CLAUDE.md') },
            ]);
            roots.push(wsRoot);
        }

        return roots;
    }
}

function activate(context) {
    const provider = new ClaudeConfigProvider();
    /** 無効のときはビューが隠れているので、ツリーを作り直さない */
    const refreshIfEnabled = () => {
        if (isToolEnabled()) provider.refresh();
    };
    context.subscriptions.push(
        vscode.window.registerTreeDataProvider('claudeConfigViewer.tree', provider),
        vscode.commands.registerCommand('claudeConfigViewer.refresh', () => provider.refresh()),
        vscode.workspace.onDidChangeConfiguration(event => {
            if (event.affectsConfiguration(TOOL_ENABLED_SETTING)) refreshIfEnabled();
        }),
    );

    // プロジェクト内の .claude / CLAUDE.md の変更は自動反映する
    const watcher = vscode.workspace.createFileSystemWatcher('**/{.claude/**,CLAUDE.md,CLAUDE.local.md}');
    watcher.onDidCreate(refreshIfEnabled);
    watcher.onDidChange(refreshIfEnabled);
    watcher.onDidDelete(refreshIfEnabled);
    context.subscriptions.push(watcher);

    contextUsage.activate(context);
}

function deactivate() {}

module.exports = { activate, deactivate };
