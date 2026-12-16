#!/usr/bin/env node
/**
 * Claude Code のステータスライン。標準入力の JSON から、モデル名・フォルダ名・コンテキスト使用量を1行で出す。
 * 例: [Sonnet] my-project | ▓▓▓░░░░░░░ 34% ctx (68k/200k)
 *
 * settings.json の statusLine から `node "<ホーム>/.claude/statusline.js"` で呼ぶ。
 */
const fs = require('fs');

const DEFAULT_CONTEXT_WINDOW = 200000;
/** トランスクリプトの末尾から使用量を探す行数 */
const TRANSCRIPT_TAIL_LINES = 80;
const TAIL_CHUNK_BYTES = 64 * 1024;
const BAR_LENGTH = 10;
const FULL_BLOCK = '▓';
const EMPTY_BLOCK = '░';

/**
 * 偶数丸め（.NET の Math.Round の既定）で整数にする。旧 PowerShell 版と表示を揃えるため。
 */
function roundHalfEven(value) {
    const floor = Math.floor(value);
    const fraction = value - floor;
    if (fraction > 0.5) return floor + 1;
    if (fraction < 0.5) return floor;
    return floor % 2 === 0 ? floor : floor + 1;
}

/**
 * ファイルの末尾から最大 count 行を返す。大きなトランスクリプトでも末尾だけを読む。
 */
function readTailLines(filePath, count) {
    const descriptor = fs.openSync(filePath, 'r');
    try {
        const size = fs.fstatSync(descriptor).size;
        let position = size;
        let text = '';
        // 行数 + 1 個の改行が見つかれば、先頭の欠けた行を捨てても count 行が揃う
        while (position > 0 && (text.match(/\n/g) || []).length <= count) {
            const length = Math.min(TAIL_CHUNK_BYTES, position);
            position -= length;
            const buffer = Buffer.alloc(length);
            fs.readSync(descriptor, buffer, 0, length, position);
            text = buffer.toString('latin1') + text;
        }
        const lines = Buffer.from(text, 'latin1').toString('utf8').split(/\r?\n/);
        if (lines[lines.length - 1] === '') lines.pop();
        if (position > 0) lines.shift();
        return lines.slice(-count);
    } finally {
        fs.closeSync(descriptor);
    }
}

/**
 * トランスクリプトの最後のアシスタント発言の usage から、使用中のトークン数を返す。見つからなければ null を返す。
 */
function readUsedTokens(transcriptPath) {
    let lines;
    try {
        lines = readTailLines(transcriptPath, TRANSCRIPT_TAIL_LINES);
    } catch {
        return null;
    }
    for (let index = lines.length - 1; index >= 0; index--) {
        if (!lines[index].includes('"usage"')) continue;
        let entry;
        try {
            entry = JSON.parse(lines[index]);
        } catch {
            continue;
        }
        const usage = entry && entry.message && entry.message.usage;
        if (!usage || usage.input_tokens == null) continue;
        return Number(usage.input_tokens)
            + (Number(usage.cache_creation_input_tokens) || 0)
            + (Number(usage.cache_read_input_tokens) || 0);
    }
    return null;
}

/**
 * パスの最後の要素（フォルダ名）を返す。区切りは / と \ の両方を扱う。
 */
function leafName(folderPath) {
    if (!folderPath) return '';
    const parts = String(folderPath).split(/[\\/]+/).filter(Boolean);
    return parts.length > 0 ? parts[parts.length - 1] : '';
}

/**
 * ステータスライン用の入力 JSON から表示する1行を作る。
 * @param {object} data Claude Code が標準入力に渡す JSON
 */
function formatStatusLine(data) {
    const model = (data.model && data.model.display_name) || '';
    const folder = leafName(data.workspace && data.workspace.current_dir);
    const contextWindow = data.context_window || {};

    let percent = contextWindow.used_percentage == null ? null : Number(contextWindow.used_percentage);
    let maxTokens = Number(contextWindow.context_window_size);
    if (!(maxTokens > 0)) maxTokens = DEFAULT_CONTEXT_WINDOW;

    let usedTokens = null;
    if (percent === null && data.transcript_path && fs.existsSync(data.transcript_path)) {
        usedTokens = readUsedTokens(data.transcript_path);
        if (usedTokens !== null) percent = roundHalfEven(usedTokens * 100 / maxTokens);
    }

    if (percent === null) return `[${model}] ${folder} | ctx: -`;

    const floored = Math.floor(percent);
    const filled = Math.max(0, Math.min(BAR_LENGTH, Math.floor(floored / 10)));
    const bar = FULL_BLOCK.repeat(filled) + EMPTY_BLOCK.repeat(BAR_LENGTH - filled);
    const tokens = usedTokens === null
        ? ''
        : ` (${roundHalfEven(usedTokens / 1000)}k/${roundHalfEven(maxTokens / 1000)}k)`;
    return `[${model}] ${folder} | ${bar} ${floored}% ctx${tokens}`;
}

/**
 * 標準入力を読み、ステータスラインを出す。入力が JSON でなくても空の情報で1行出す。
 */
function main() {
    let data = {};
    try {
        data = JSON.parse(fs.readFileSync(0, 'utf8').replace(/^\uFEFF/, '')) || {};
    } catch {
        data = {};
    }
    process.stdout.write(`${formatStatusLine(data)}\n`);
}

if (require.main === module) main();

module.exports = { roundHalfEven, readTailLines, formatStatusLine };
