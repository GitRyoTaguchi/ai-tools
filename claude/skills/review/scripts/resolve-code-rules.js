#!/usr/bin/env node
/**
 * 共通規約（ai-tools パッケージの common.coderules.json）とプロジェクト規約（.ai-tools/code-rules.json）をマージし、
 * .editorconfig の管理ブロック・AI レビュー観点（Markdown）・診断 ID とルールの対応表を作る。
 *
 * 使い方:
 *   node resolve-code-rules.js --project-root <プロジェクト直下> --out-dir <出力先> [--check]
 *
 * オプション:
 *   --project-root <パス>   Unity プロジェクトの直下。省略時はカレントフォルダ
 *   --common-rules <パス>   共通規約ファイル。省略時は Packages/manifest.json の参照先、Packages/ 直下、Library/PackageCache の順に探す
 *   --out-dir <パス>        review-points.md と rule-map.json の出力先。省略時は <一時フォルダ>/ai-tools-review
 *   --check                 .editorconfig を書き換えず、管理ブロックが古いかどうかだけを調べる
 *
 * 終了コード: 0 成功（--check では最新） / 1 --check で管理ブロックが古い / 2 プロジェクト規約が無い
 *             / 3 規約ファイルの誤り・引数の誤りなどで解決できない
 */
const fs = require('fs');
const os = require('os');
const path = require('path');
const { parseArgs } = require('util');

const PACKAGE_NAME = 'com.gitryotaguchi.ai-tools';
const COMMON_RULES_RELATIVE = path.join('CodeRules', 'common.coderules.json');
const BLOCK_BEGIN = '# BEGIN ai-tools code-rules (generated)';
const BLOCK_END = '# END ai-tools code-rules';
const VALID_CHECKS = ['static', 'hybrid', 'ai', 'practice'];
const VALID_SEVERITIES = ['error', 'warning', 'suggestion', 'silent', 'none'];

const EXIT_SUCCESS = 0;
const EXIT_STALE = 1;
const EXIT_NO_PROJECT_RULES = 2;
const EXIT_FAILED = 3;

/** 規約ファイルの誤り。どのファイルのどこかが分かるメッセージを持つ */
class RuleError extends Error {}

/**
 * UTF-8 の JSON ファイルを読む（BOM 付きでも読めるようにする）。
 */
function readJsonFile(filePath) {
    return JSON.parse(fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, ''));
}

/**
 * 値を配列にし、空の要素（null・空文字など）を除く。単体の値は1要素の配列にする。
 */
function compactArray(value) {
    if (value == null) return [];
    return (Array.isArray(value) ? value : [value]).filter(Boolean);
}

/**
 * オブジェクトのプロパティを [名前, 値] の配列で返す。オブジェクトでなければ空配列を返す。
 */
function entriesOf(value) {
    return value && typeof value === 'object' && !Array.isArray(value) ? Object.entries(value) : [];
}

/**
 * 共通規約ファイルを探す。見つからなければ null を返す。
 * @param {string} root プロジェクト直下
 */
function findCommonRules(root) {
    const manifestPath = path.join(root, 'Packages', 'manifest.json');
    if (fs.existsSync(manifestPath)) {
        const dependencies = readJsonFile(manifestPath).dependencies || {};
        const reference = dependencies[PACKAGE_NAME];
        if (typeof reference === 'string' && reference.startsWith('file:')) {
            const packagePath = path.resolve(path.join(root, 'Packages'), reference.substring('file:'.length));
            const candidate = path.join(packagePath, COMMON_RULES_RELATIVE);
            if (fs.existsSync(candidate)) return candidate;
        }
    }

    const embedded = path.join(root, 'Packages', PACKAGE_NAME, COMMON_RULES_RELATIVE);
    if (fs.existsSync(embedded)) return embedded;

    const cache = path.join(root, 'Library', 'PackageCache');
    if (fs.existsSync(cache)) {
        // Git 参照のパッケージは <名前>@<ハッシュ> に展開される。更新直後は古いものが残るので新しい順に見る
        const found = fs.readdirSync(cache, { withFileTypes: true })
            .filter(entry => entry.isDirectory() && entry.name.toLowerCase().startsWith(`${PACKAGE_NAME}@`))
            .map(entry => path.join(cache, entry.name))
            .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)
            .map(folder => path.join(folder, COMMON_RULES_RELATIVE))
            .find(candidate => fs.existsSync(candidate));
        if (found) return found;
    }
    return null;
}

/**
 * camelCase を snake_case にする（.editorconfig のキー名用）。
 */
function toSnakeCase(name) {
    return name.replace(/(?<=[a-z0-9])([A-Z])/g, '_$1').toLowerCase();
}

/**
 * オプションの値を .editorconfig に書く文字列にする。; # 改行を含む値はコメント扱いで切れるので例外を投げる。
 */
function formatOptionValue(ruleId, key, value) {
    let text;
    if (typeof value === 'boolean') {
        text = String(value);
    } else if (Array.isArray(value)) {
        const isObjectList = value.length > 0 && value[0] !== null && typeof value[0] === 'object';
        text = isObjectList
            ? value.map(item => (item.message ? `${item.symbol}=${item.message}` : `${item.symbol}`)).join('|')
            : value.map(item => String(item)).join(',');
    } else {
        text = String(value);
    }
    if (/[;#\r\n]/.test(text)) {
        throw new RuleError(`${ruleId} の options.${key} に ; # 改行 は書けない（.editorconfig でコメント扱いになる）: ${text}`);
    }
    return text;
}

/**
 * 規約ファイルのルール1件を検証し、マージ用の形にする。
 * @param {object} source 規約ファイルの rules の要素
 * @param {'common'|'project'} origin どちらの規約ファイルか
 */
function createRuleEntry(source, origin) {
    if (!source || !source.id) throw new RuleError(`${origin} に id の無いルールがある`);
    if (!VALID_CHECKS.includes(source.check)) throw new RuleError(`${source.id} の check が不正: ${source.check}`);
    if (source.severity && !VALID_SEVERITIES.includes(source.severity)) {
        throw new RuleError(`${source.id} の severity が不正: ${source.severity}`);
    }
    const diagnostics = compactArray(source.diagnostics).map(String);
    if ((source.check === 'static' || source.check === 'hybrid') && diagnostics.length === 0) {
        throw new RuleError(`${source.id} は ${source.check} なので diagnostics が要る`);
    }
    return {
        id: String(source.id),
        title: source.title == null ? '' : String(source.title),
        check: source.check,
        diagnostics,
        severity: source.severity ? String(source.severity) : 'warning',
        optionPrefix: source.optionPrefix ? String(source.optionPrefix) : '',
        options: new Map(entriesOf(source.options)),
        review: source.review ? String(source.review) : '',
        origin,
        disabled: false,
    };
}

/**
 * プロジェクト規約の override をルールに反映する。共通規約に無い ID はタイプミスで規約が効かなくなるので例外を投げる。
 */
function applyOverrides(byId, overrides) {
    for (const [id, change] of entriesOf(overrides)) {
        const target = byId.get(id);
        if (!target) throw new RuleError(`override の ${id} は共通規約に無い`);
        if (!change) continue;
        if (change.severity) {
            if (!VALID_SEVERITIES.includes(change.severity)) throw new RuleError(`override の ${id} の severity が不正: ${change.severity}`);
            target.severity = String(change.severity);
        }
        if (change.review) target.review = String(change.review);
        for (const [name, value] of entriesOf(change.options)) target.options.set(name, value);
    }
}

/**
 * 1つの診断 ID が有効な複数のルールに属していないか調べる。
 */
function assertUniqueDiagnostics(rules) {
    const owners = new Map();
    for (const rule of rules.filter(item => !item.disabled)) {
        for (const diagnostic of rule.diagnostics) {
            if (owners.has(diagnostic)) throw new RuleError(`診断 ${diagnostic} が ${owners.get(diagnostic)} と ${rule.id} の両方にある`);
            owners.set(diagnostic, rule.id);
        }
    }
}

/**
 * 共通規約とプロジェクト規約をマージしたルールの一覧を返す。規約の誤りは RuleError を投げる。
 */
function mergeCodeRules(common, project) {
    const rules = [];
    const byId = new Map();
    const addRule = (entry, duplicateMessage) => {
        if (byId.has(entry.id)) throw new RuleError(`${duplicateMessage}: ${entry.id}`);
        rules.push(entry);
        byId.set(entry.id, entry);
    };

    for (const source of Array.isArray(common.rules) ? common.rules : [common.rules]) {
        addRule(createRuleEntry(source, 'common'), '共通規約でルール ID が重複している');
    }
    applyOverrides(byId, project.override);
    for (const id of compactArray(project.disable)) {
        if (!byId.has(id)) throw new RuleError(`disable の ${id} は共通規約に無い`);
        byId.get(id).disabled = true;
    }
    for (const source of compactArray(project.rules)) {
        const entry = createRuleEntry(source, 'project');
        if (!entry.id.startsWith('PJ-')) throw new RuleError(`プロジェクトで追加するルールの ID は PJ- で始める: ${entry.id}`);
        addRule(entry, 'ルール ID が重複している');
    }
    assertUniqueDiagnostics(rules);
    return rules;
}

/**
 * .editorconfig の各セクションに書く行（アナライザのオプションと診断の重大度）を返す。
 */
function buildSectionLines(rules) {
    const lines = ['ai_tools.enabled = true'];
    const written = new Map();
    for (const rule of rules.filter(item => !item.disabled && item.optionPrefix)) {
        for (const [name, value] of rule.options) {
            if (value == null) continue;
            const key = `${rule.optionPrefix}.${toSnakeCase(name)}`;
            if (written.has(key)) throw new RuleError(`${key} が ${written.get(key)} と ${rule.id} の両方で指定されている`);
            written.set(key, rule.id);
            lines.push(`${key} = ${formatOptionValue(rule.id, name, value)}`);
        }
    }
    for (const rule of rules) {
        const severity = rule.disabled ? 'none' : rule.severity;
        for (const diagnostic of rule.diagnostics) lines.push(`dotnet_diagnostic.${diagnostic}.severity = ${severity}`);
    }
    return lines;
}

/**
 * .editorconfig の管理ブロック（BEGIN 行から END 行まで）を作る。
 * @param {string} newLine 既存ファイルに合わせた改行コード
 */
function buildEditorConfigBlock(rules, scope, newLine) {
    const includes = compactArray(scope.include);
    if (includes.length === 0) throw new RuleError('プロジェクト規約の scope.include が空');

    const body = buildSectionLines(rules);
    const lines = [BLOCK_BEGIN, '# resolve-code-rules.js が .ai-tools/code-rules.json と共通規約から生成する。手で編集しない'];
    for (const pattern of includes) lines.push('', `[${pattern}]`, ...body);
    for (const pattern of compactArray(scope.generated)) lines.push('', `[${pattern}]`, 'generated_code = true');
    for (const pattern of compactArray(scope.exclude)) lines.push('', `[${pattern}]`, 'ai_tools.enabled = false');
    lines.push('', BLOCK_END);
    return lines.join(newLine);
}

/**
 * 管理ブロックの外で同じ診断の重大度を手書きしていると規約ファイルとずれるので、警告を出す。
 */
function warnHandWrittenSeverities(outside, rules) {
    const managed = new Map();
    for (const rule of rules) for (const diagnostic of rule.diagnostics) managed.set(diagnostic, rule.id);
    for (const match of outside.matchAll(/^\s*dotnet_diagnostic\.([A-Za-z0-9]+)\.severity/gm)) {
        const id = match[1];
        if (managed.has(id)) {
            console.log(`WARNING: .editorconfig の管理ブロック外で ${id}（${managed.get(id)}）の重大度を指定している。規約ファイルで管理する`);
        }
    }
}

/**
 * .editorconfig の内容に管理ブロックを入れた結果を返す。既存の管理ブロックは置き換え、無ければ末尾に足す。
 * @param {string|null} existing 既存の内容（ファイルが無ければ null）
 * @returns {{updated: string, outside: string}} 新しい内容と、管理ブロックの外の部分
 */
function composeEditorConfig(existing, rules, scope) {
    const newLine = existing && existing.includes('\r\n') ? '\r\n' : '\n';
    const block = buildEditorConfigBlock(rules, scope, newLine);
    if (existing === null) {
        return { updated: `root = true${newLine}${newLine}${block}${newLine}`, outside: '' };
    }
    const begin = existing.indexOf(BLOCK_BEGIN);
    const end = existing.indexOf(BLOCK_END);
    if (begin >= 0 && end > begin) {
        const after = end + BLOCK_END.length;
        return {
            updated: existing.substring(0, begin) + block + existing.substring(after),
            outside: existing.substring(0, begin) + existing.substring(after),
        };
    }
    const separator = existing.endsWith(newLine) ? newLine : newLine + newLine;
    return { updated: existing + separator + block + newLine, outside: existing };
}

/**
 * .editorconfig の管理ブロックを更新する（checkOnly なら書き換えずに比べるだけ）。
 * @returns {'up-to-date'|'updated'|'stale'}
 */
function updateEditorConfig(filePath, rules, scope, checkOnly) {
    const existing = fs.existsSync(filePath) ? fs.readFileSync(filePath, 'utf8').replace(/^\uFEFF/, '') : null;
    const { updated, outside } = composeEditorConfig(existing, rules, scope);
    warnHandWrittenSeverities(outside, rules);

    if (updated === existing) return 'up-to-date';
    if (checkOnly) return 'stale';
    fs.writeFileSync(filePath, updated, 'utf8');
    return 'updated';
}

/**
 * AI レビュー観点（review-points.md）の内容を作る。
 */
function buildReviewMarkdown(rules, commonPath, projectPath) {
    const active = rules.filter(rule => !rule.disabled);
    const lines = [
        '# AI レビュー観点（規約ファイルから生成）',
        '',
        `- 共通規約: ${commonPath}`,
        `- プロジェクト規約: ${projectPath}`,
        '',
        '## 見る観点',
        '',
        '指摘には、どのルールに基づくかをルール ID で付ける。',
    ];
    for (const rule of active.filter(item => item.check === 'ai' || item.check === 'hybrid')) {
        lines.push('');
        if (rule.check === 'hybrid') {
            const diagnostics = rule.diagnostics.join(', ');
            lines.push(`### ${rule.id}: ${rule.title}（候補＋AI: ${diagnostics}）`, '');
            lines.push(`静的解析が挙げた候補（${diagnostics}）の採否を判断する。採用したものだけを指摘にする。`);
        } else {
            lines.push(`### ${rule.id}: ${rule.title}`);
        }
        if (rule.review) lines.push('', rule.review);
    }

    lines.push('', '## 静的解析で判定済みのルール（AI は見ない・grep などで探し直さない）', '');
    lines.push('静的解析の結果を事実として扱い、修正案だけを書く。', '');
    lines.push('| ルール | 内容 | 診断 ID |', '| --- | --- | --- |');
    for (const rule of active.filter(item => item.check === 'static')) {
        lines.push(`| ${rule.id} | ${rule.title} | ${rule.diagnostics.join(', ')} |`);
    }

    const disabled = rules.filter(rule => rule.disabled);
    if (disabled.length > 0) {
        lines.push('', '## プロジェクトで無効にしたルール（指摘しない）', '');
        for (const rule of disabled) lines.push(`- ${rule.id}: ${rule.title}`);
    }
    return `${lines.join('\n')}\n`;
}

/**
 * 診断 ID とルールの対応表（rule-map.json）の内容を作る。run-static-analysis.js が読む。
 */
function buildRuleMap(rules) {
    const diagnostics = {};
    for (const rule of rules.filter(item => !item.disabled)) {
        for (const diagnostic of rule.diagnostics) diagnostics[diagnostic] = rule.id;
    }
    const ruleList = rules.map(rule => ({
        id: rule.id,
        title: rule.title,
        check: rule.check,
        severity: rule.disabled ? 'none' : rule.severity,
        diagnostics: rule.diagnostics,
        disabled: rule.disabled,
    }));
    return `${JSON.stringify({ rules: ruleList, diagnostics }, null, 2)}\n`;
}

/**
 * コマンドライン引数を読む。不正なら例外を投げる。
 */
function parseOptions(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            'project-root': { type: 'string', default: process.cwd() },
            'common-rules': { type: 'string' },
            'out-dir': { type: 'string', default: path.join(os.tmpdir(), 'ai-tools-review') },
            check: { type: 'boolean', default: false },
        },
    });
    return {
        projectRoot: values['project-root'],
        commonRules: values['common-rules'],
        outDir: values['out-dir'],
        check: values.check,
    };
}

/**
 * 規約を解決してファイルを出力し、終了コードを返す。
 */
function run(options) {
    const root = path.resolve(options.projectRoot);
    if (!fs.existsSync(root)) throw new Error(`プロジェクトのフォルダが無い: ${root}`);
    const projectPath = path.join(root, '.ai-tools', 'code-rules.json');
    if (!fs.existsSync(projectPath)) {
        console.log(`プロジェクト規約が無い: ${projectPath}`);
        return EXIT_NO_PROJECT_RULES;
    }
    const commonPath = options.commonRules || findCommonRules(root);
    if (!commonPath || !fs.existsSync(commonPath)) {
        throw new RuleError(`共通規約（${PACKAGE_NAME} の CodeRules/common.coderules.json）が見つからない。--common-rules で指定する`);
    }

    const common = readJsonFile(commonPath);
    const project = readJsonFile(projectPath);
    for (const [filePath, json] of [[commonPath, common], [projectPath, project]]) {
        if (!json || json.version !== 1) throw new RuleError(`${filePath} の version は 1 にする`);
    }
    if (!project.scope) throw new RuleError(`${projectPath} に scope が無い`);

    const rules = mergeCodeRules(common, project);
    const state = updateEditorConfig(path.join(root, '.editorconfig'), rules, project.scope, options.check);

    fs.mkdirSync(options.outDir, { recursive: true });
    const reviewPath = path.join(options.outDir, 'review-points.md');
    const mapPath = path.join(options.outDir, 'rule-map.json');
    fs.writeFileSync(reviewPath, buildReviewMarkdown(rules, commonPath, projectPath), 'utf8');
    fs.writeFileSync(mapPath, buildRuleMap(rules), 'utf8');

    console.log(`editorconfig: ${state}`);
    console.log(`review-points: ${reviewPath}`);
    console.log(`rule-map: ${mapPath}`);
    if (state === 'stale') {
        console.log('.editorconfig の管理ブロックが規約ファイルと合っていない。--check を外して実行すると更新する');
        return EXIT_STALE;
    }
    return EXIT_SUCCESS;
}

/**
 * 引数を読んで規約を解決し、終了コードを返す。誤りはメッセージを出して 3 を返す。
 */
function main(argv) {
    try {
        return run(parseOptions(argv));
    } catch (error) {
        const prefix = error instanceof RuleError || error instanceof SyntaxError ? '規約ファイルの誤り' : '規約の解決に失敗した';
        console.log(`${prefix}: ${error.message}`);
        return EXIT_FAILED;
    }
}

if (require.main === module) process.exitCode = main(process.argv.slice(2));

module.exports = {
    RuleError,
    findCommonRules,
    toSnakeCase,
    formatOptionValue,
    mergeCodeRules,
    composeEditorConfig,
    buildReviewMarkdown,
    buildRuleMap,
    main,
};
