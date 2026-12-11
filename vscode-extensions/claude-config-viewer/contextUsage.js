const vscode = require('vscode');
const fs = require('fs');
const path = require('path');
const os = require('os');
const { TOOL_ENABLED_SETTING, isToolEnabled } = require('./enabledSetting');

/**
 * Claude Code のコンテキスト使用量をステータスバーに常時表示する。
 *
 * データ源は Claude Code がローカルに書き出すファイル:
 *   ~/.claude/sessions/<pid>.json          … pid → sessionId / cwd の対応表
 *   ~/.claude/projects/<slug>/<id>.jsonl   … 会話トランスクリプト
 * いずれも内部仕様なので、パース失敗時は例外を出さずバーを隠すだけに留める。
 *
 * 制約: 同一ウィンドウで複数のチャットタブを開いた場合、どのタブがフォーカス中かは
 * 拡張側から判別できない。既定はトランスクリプトの更新が最も新しいセッションに追従し、
 * 固定したい場合はステータスバーのクリックからピン留めする。
 */

const CONFIG_SECTION = 'claudeConfigViewer.contextUsage';
const TAIL_BYTES_STEPS = [256 * 1024, 4 * 1024 * 1024, Number.MAX_SAFE_INTEGER];
const BAR_SEGMENTS = 10;
const BAR_FULL = '▓';
const BAR_EMPTY = '░';
const DEBOUNCE_MS = 300;
const UNFOCUSED_POLL_FACTOR = 4;

/** sessionId → トランスクリプトの実パス。projects 配下の総当たりを繰り返さないためのキャッシュ */
const transcriptPathCache = new Map();

function getConfig() {
    const c = vscode.workspace.getConfiguration(CONFIG_SECTION);
    return {
        // マネージャーで拡張ごと無効にされたときもステータスバーを止める
        enabled: c.get('enabled', true) && isToolEnabled(),
        contextWindowSize: c.get('contextWindowSize', 200000),
        pollIntervalMs: c.get('pollIntervalMs', 3000),
        warnThreshold: c.get('warnThreshold', 70),
        errorThreshold: c.get('errorThreshold', 90),
        includeOutputTokens: c.get('includeOutputTokens', false),
        includeTerminalSessions: c.get('includeTerminalSessions', false),
    };
}

function isProcessAlive(pid) {
    try {
        process.kill(pid, 0);
        return true;
    } catch (e) {
        // 権限不足で送れないだけならプロセス自体は生きている
        return e.code === 'EPERM';
    }
}

function isInWorkspace(cwd) {
    const folders = vscode.workspace.workspaceFolders || [];
    const target = path.resolve(cwd).toLowerCase();
    return folders.some(folder => {
        const root = path.resolve(folder.uri.fsPath).toLowerCase();
        return target === root || target.startsWith(root + path.sep);
    });
}

/** ~/.claude/sessions/*.json のうち、このワークスペースで生きている Claude Code セッションを返す */
function findLiveSessions(includeTerminalSessions) {
    const dir = path.join(os.homedir(), '.claude', 'sessions');
    let files;
    try {
        files = fs.readdirSync(dir).filter(name => name.endsWith('.json'));
    } catch {
        return [];
    }

    const sessions = [];
    for (const file of files) {
        let entry;
        try {
            entry = JSON.parse(fs.readFileSync(path.join(dir, file), 'utf8'));
        } catch {
            continue;
        }
        if (!entry || !entry.sessionId || !entry.cwd) continue;
        if (entry.kind && entry.kind !== 'interactive') continue;
        if (!includeTerminalSessions && entry.entrypoint !== 'claude-vscode') continue;
        if (!isInWorkspace(entry.cwd)) continue;
        // 終了時にファイルが残ることがあるため生存確認は必須
        if (typeof entry.pid === 'number' && !isProcessAlive(entry.pid)) continue;

        const transcriptPath = findTranscriptPath(entry.sessionId);
        if (!transcriptPath) continue;

        let mtimeMs = 0;
        try {
            mtimeMs = fs.statSync(transcriptPath).mtimeMs;
        } catch {
            continue;
        }

        sessions.push({
            sessionId: entry.sessionId,
            name: entry.name || entry.sessionId.slice(0, 8),
            cwd: entry.cwd,
            transcriptPath,
            mtimeMs,
        });
    }

    sessions.sort((a, b) => b.mtimeMs - a.mtimeMs);
    return sessions;
}

/** slug の変換規則に依存しないよう projects 配下を総当たりで探す */
function findTranscriptPath(sessionId) {
    const cached = transcriptPathCache.get(sessionId);
    if (cached && fs.existsSync(cached)) return cached;

    const projectsDir = path.join(os.homedir(), '.claude', 'projects');
    let dirs;
    try {
        dirs = fs.readdirSync(projectsDir, { withFileTypes: true }).filter(e => e.isDirectory());
    } catch {
        return null;
    }
    for (const dir of dirs) {
        const candidate = path.join(projectsDir, dir.name, `${sessionId}.jsonl`);
        if (fs.existsSync(candidate)) {
            transcriptPathCache.set(sessionId, candidate);
            return candidate;
        }
    }
    return null;
}

/** 巨大な JSONL 全体を読まずに済むよう末尾だけ読む */
function readTailLines(filePath, tailBytes) {
    const fd = fs.openSync(filePath, 'r');
    try {
        const size = fs.fstatSync(fd).size;
        const start = Math.max(0, size - tailBytes);
        const length = size - start;
        if (length <= 0) return [];
        const buffer = Buffer.alloc(length);
        fs.readSync(fd, buffer, 0, length, start);
        const lines = buffer.toString('utf8').split('\n');
        // 途中バイトから読み始めた場合、先頭行は壊れている
        if (start > 0) lines.shift();
        return lines;
    } finally {
        fs.closeSync(fd);
    }
}

/**
 * 直近の assistant メッセージのトークン内訳を取り出す。
 * 巨大なツール結果が後ろに積まれていると末尾だけでは届かないため、
 * 見つかるまで読み取り幅を広げる。
 */
function readUsage(filePath, includeOutputTokens) {
    let fileSize;
    try {
        fileSize = fs.statSync(filePath).size;
    } catch {
        return null;
    }

    for (const tailBytes of TAIL_BYTES_STEPS) {
        const found = scanUsage(filePath, Math.min(tailBytes, fileSize), includeOutputTokens);
        if (found) return found;
        if (tailBytes >= fileSize) break;
    }
    return null;
}

function scanUsage(filePath, tailBytes, includeOutputTokens) {
    let lines;
    try {
        lines = readTailLines(filePath, tailBytes);
    } catch {
        return null;
    }

    for (let i = lines.length - 1; i >= 0; i--) {
        const line = lines[i];
        if (!line || line.indexOf('"usage"') === -1) continue;

        let entry;
        try {
            entry = JSON.parse(line);
        } catch {
            continue;
        }
        // サブエージェント (isSidechain) の usage を拾うと本体の値が跳ねる
        if (entry.type !== 'assistant' || entry.isSidechain === true) continue;

        const usage = entry.message && entry.message.usage;
        if (!usage || typeof usage.input_tokens !== 'number') continue;

        const input = usage.input_tokens;
        const cacheCreation = usage.cache_creation_input_tokens || 0;
        const cacheRead = usage.cache_read_input_tokens || 0;
        const output = usage.output_tokens || 0;
        return {
            input,
            cacheCreation,
            cacheRead,
            output,
            used: input + cacheCreation + cacheRead + (includeOutputTokens ? output : 0),
            model: (entry.message && entry.message.model) || '',
            timestamp: entry.timestamp || '',
        };
    }
    return null;
}

function formatTokens(value) {
    if (value >= 1000000) return `${(value / 1000000).toFixed(1).replace(/\.0$/, '')}M`;
    if (value >= 1000) return `${Math.round(value / 1000)}k`;
    return String(value);
}

function buildBar(percent) {
    const filled = Math.max(0, Math.min(BAR_SEGMENTS, Math.floor(percent / (100 / BAR_SEGMENTS))));
    return BAR_FULL.repeat(filled) + BAR_EMPTY.repeat(BAR_SEGMENTS - filled);
}

function formatTime(isoString) {
    const date = isoString ? new Date(isoString) : new Date();
    if (isNaN(date.getTime())) return '';
    return date.toLocaleTimeString('ja-JP', { hour12: false });
}

class ContextUsageStatus {
    constructor() {
        this.statusBarItem = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Right, 100);
        this.statusBarItem.command = 'claudeConfigViewer.contextUsage.pick';
        this.pollTimer = null;
        this.debounceTimer = null;
        this.transcriptWatcher = null;
        this.sessionsWatcher = null;
        this.watchedTranscriptPath = null;
        this.pinnedSessionId = null;
        this.sessions = [];
        this.usageCache = new Map();
    }

    start() {
        this.watchSessionsDir();
        this.restartPolling();
        this.refresh();
    }

    dispose() {
        this.stopPolling();
        this.clearDebounce();
        this.disposeTranscriptWatcher();
        if (this.sessionsWatcher) this.sessionsWatcher.close();
        this.statusBarItem.dispose();
    }

    clearDebounce() {
        if (this.debounceTimer) {
            clearTimeout(this.debounceTimer);
            this.debounceTimer = null;
        }
    }

    stopPolling() {
        if (this.pollTimer) {
            clearInterval(this.pollTimer);
            this.pollTimer = null;
        }
    }

    disposeTranscriptWatcher() {
        if (this.transcriptWatcher) {
            this.transcriptWatcher.close();
            this.transcriptWatcher = null;
        }
        this.watchedTranscriptPath = null;
    }

    restartPolling() {
        this.stopPolling();
        const config = getConfig();
        if (!config.enabled) return;
        // 非フォーカス時は無駄な I/O を減らすため間隔を伸ばす
        const factor = vscode.window.state.focused ? 1 : UNFOCUSED_POLL_FACTOR;
        const interval = Math.max(500, config.pollIntervalMs) * factor;
        this.pollTimer = setInterval(() => this.refresh(), interval);
    }

    watchSessionsDir() {
        const dir = path.join(os.homedir(), '.claude', 'sessions');
        try {
            this.sessionsWatcher = fs.watch(dir, () => this.scheduleRefresh());
        } catch {
            // ディレクトリが無い環境ではポーリングだけで動かす
        }
    }

    /** fs.watch は Windows で追記を取りこぼすことがあるため、あくまでポーリングの補助 */
    watchTranscript(transcriptPath) {
        if (this.watchedTranscriptPath === transcriptPath) return;
        this.disposeTranscriptWatcher();
        try {
            this.transcriptWatcher = fs.watch(transcriptPath, () => this.scheduleRefresh());
            this.watchedTranscriptPath = transcriptPath;
        } catch {
            // watch できなくてもポーリングで更新される
        }
    }

    scheduleRefresh() {
        this.clearDebounce();
        this.debounceTimer = setTimeout(() => {
            this.debounceTimer = null;
            this.refresh();
        }, DEBOUNCE_MS);
    }

    refresh() {
        const config = getConfig();
        if (!config.enabled) {
            this.statusBarItem.hide();
            return;
        }

        this.sessions = findLiveSessions(config.includeTerminalSessions);
        const active = this.resolveActiveSession();
        if (!active) {
            this.disposeTranscriptWatcher();
            this.statusBarItem.hide();
            return;
        }

        this.watchTranscript(active.transcriptPath);

        const usage = this.getUsage(active, config);
        if (!usage) {
            this.statusBarItem.hide();
            return;
        }

        this.render(active, usage, config);
    }

    resolveActiveSession() {
        if (this.pinnedSessionId) {
            const pinned = this.sessions.find(s => s.sessionId === this.pinnedSessionId);
            if (pinned) return pinned;
            // ピン留め先が終了したら自動追従に戻す
            this.pinnedSessionId = null;
        }
        return this.sessions[0] || null;
    }

    /** mtime が変わっていなければ再パースしない */
    getUsage(session, config) {
        const key = `${session.transcriptPath} ${session.mtimeMs} ${config.includeOutputTokens}`;
        if (this.usageCache.has(key)) return this.usageCache.get(key).usage;

        const usage = readUsage(session.transcriptPath, config.includeOutputTokens);
        // キーに mtime を含むため会話が進むたび増える。上限を超えたら丸ごと捨てる
        if (this.usageCache.size > 20) this.usageCache.clear();
        this.usageCache.set(key, { usage });
        return usage;
    }

    render(session, usage, config) {
        const max = config.contextWindowSize > 0 ? config.contextWindowSize : 200000;
        const percent = Math.round((usage.used * 100) / max);

        this.statusBarItem.text =
            `$(dashboard) ${buildBar(percent)} ${percent}% ${formatTokens(usage.used)}/${formatTokens(max)}`;

        if (percent >= config.errorThreshold) {
            this.statusBarItem.backgroundColor = new vscode.ThemeColor('statusBarItem.errorBackground');
        } else if (percent >= config.warnThreshold) {
            this.statusBarItem.backgroundColor = new vscode.ThemeColor('statusBarItem.warningBackground');
        } else {
            this.statusBarItem.backgroundColor = undefined;
        }

        this.statusBarItem.tooltip = this.buildTooltip(session, usage, config, percent, max);
        this.statusBarItem.show();
    }

    buildTooltip(session, usage, config, percent, max) {
        const lines = [
            `**Claude Code コンテキスト使用量**`,
            '',
            `${usage.used.toLocaleString()} / ${max.toLocaleString()} トークン (${percent}%)`,
            '',
            `| 内訳 | トークン |`,
            `| --- | ---: |`,
            `| input | ${usage.input.toLocaleString()} |`,
            `| cache read | ${usage.cacheRead.toLocaleString()} |`,
            `| cache creation | ${usage.cacheCreation.toLocaleString()} |`,
            `| output${config.includeOutputTokens ? '' : ' (未加算)'} | ${usage.output.toLocaleString()} |`,
            '',
            `セッション: ${session.name}${this.pinnedSessionId ? ' (ピン留め中)' : ''}`,
            `モデル: ${usage.model || '-'}`,
            `最終更新: ${formatTime(usage.timestamp)}`,
        ];

        if (this.sessions.length > 1) {
            lines.push('', `他のセッション: ${this.sessions.length - 1} 件（クリックで切り替え）`);
        }
        lines.push('', `_クリックでセッション選択・更新・トランスクリプトを開く_`);

        const tooltip = new vscode.MarkdownString(lines.join('\n'));
        tooltip.supportThemeIcons = true;
        return tooltip;
    }

    async showPicker() {
        this.refresh();

        const config = getConfig();
        const items = [
            {
                label: '$(sync) 自動（最新のセッションに追従）',
                description: this.pinnedSessionId ? '' : '選択中',
                action: 'auto',
            },
        ];

        for (const session of this.sessions) {
            const usage = this.getUsage(session, config);
            const percent = usage
                ? `${Math.round((usage.used * 100) / (config.contextWindowSize || 200000))}%`
                : '-';
            items.push({
                label: `$(pin) ${session.name}`,
                description: this.pinnedSessionId === session.sessionId ? `${percent} · 選択中` : percent,
                detail: session.sessionId,
                action: 'pin',
                sessionId: session.sessionId,
            });
        }

        items.push({ label: '$(refresh) 今すぐ更新', action: 'refresh' });

        const active = this.resolveActiveSession();
        if (active) {
            items.push({
                label: '$(go-to-file) トランスクリプトを開く',
                description: active.name,
                action: 'open',
                transcriptPath: active.transcriptPath,
            });
        }

        const picked = await vscode.window.showQuickPick(items, {
            placeHolder: '表示するセッションを選択',
        });
        if (!picked) return;

        if (picked.action === 'auto') {
            this.pinnedSessionId = null;
        } else if (picked.action === 'pin') {
            this.pinnedSessionId = picked.sessionId;
        } else if (picked.action === 'open') {
            const document = await vscode.workspace.openTextDocument(vscode.Uri.file(picked.transcriptPath));
            await vscode.window.showTextDocument(document, { preview: true });
            return;
        }
        this.refresh();
    }
}

function activate(context) {
    const status = new ContextUsageStatus();
    status.start();

    context.subscriptions.push(
        status,
        vscode.commands.registerCommand('claudeConfigViewer.contextUsage.pick', () => status.showPicker()),
        vscode.commands.registerCommand('claudeConfigViewer.contextUsage.refresh', () => status.refresh()),
        vscode.window.onDidChangeWindowState(() => status.restartPolling()),
        vscode.workspace.onDidChangeWorkspaceFolders(() => status.refresh()),
        vscode.workspace.onDidChangeConfiguration(event => {
            if (!event.affectsConfiguration(CONFIG_SECTION) && !event.affectsConfiguration(TOOL_ENABLED_SETTING)) return;
            status.restartPolling();
            status.refresh();
        }),
    );
}

module.exports = { activate };
