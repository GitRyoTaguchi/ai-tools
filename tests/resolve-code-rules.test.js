const assert = require('node:assert/strict');
const fs = require('fs');
const path = require('path');
const test = require('node:test');
const rules = require('../claude/skills/review/scripts/resolve-code-rules');
const { REPOSITORY_ROOT, createTempFolder, writeFile, runScript } = require('./helpers');

const SCRIPT = 'claude/skills/review/scripts/resolve-code-rules.js';
const CODE_RULES_FOLDER = path.join(REPOSITORY_ROOT, 'unity-AITools', 'CodeRules');
const COMMON_RULES = path.join(CODE_RULES_FOLDER, 'common.coderules.json');
const EXAMPLE = JSON.parse(fs.readFileSync(path.join(CODE_RULES_FOLDER, 'code-rules.example.json'), 'utf8'));

const COMMON = {
    version: 1,
    rules: [
        { id: 'DOC-01', title: 'summary', check: 'static', diagnostics: ['AIT1001'] },
        { id: 'NAME-01', title: '略語', check: 'hybrid', diagnostics: ['AIT6001'], optionPrefix: 'ai_tools.naming', options: { bannedWords: ['mgr', 'btn'], maxLength: 30 }, review: '略語を見る' },
        { id: 'DESIGN-01', title: 'シンプル', check: 'ai', review: '過剰な抽象化' },
        { id: 'OLD-01', title: '古い', check: 'static', diagnostics: ['AIT9999'], severity: 'error' },
    ],
};
const PROJECT = {
    version: 1,
    scope: { include: ['Assets/**.cs'], generated: ['Assets/**/Generated/**.cs'], exclude: ['Assets/ThirdParty/**'] },
    override: { 'NAME-01': { severity: 'suggestion', options: { maxLength: 40, allowShortNames: true } } },
    disable: ['OLD-01'],
    rules: [{ id: 'PJ-API-01', title: 'ログ', check: 'static', diagnostics: ['AIT5001'], optionPrefix: 'ai_tools.banned_api', options: { symbols: [{ symbol: 'A.B', message: '使わない' }, { symbol: 'C.D' }] } }],
};

/**
 * プロジェクト規約を置いたプロジェクトのフォルダを作る。
 */
function createProject(context, project = PROJECT, editorconfig) {
    const root = createTempFolder(context);
    if (project) writeFile(path.join(root, '.ai-tools', 'code-rules.json'), JSON.stringify(project));
    if (editorconfig !== undefined) writeFile(path.join(root, '.editorconfig'), editorconfig);
    return root;
}

/**
 * resolve-code-rules.js を実行する。
 */
function resolve(root, extraArgs = []) {
    const outDir = path.join(root, 'out');
    const result = runScript(SCRIPT, ['--project-root', root, '--out-dir', outDir, ...extraArgs]);
    const read = name => (fs.existsSync(path.join(outDir, name)) ? fs.readFileSync(path.join(outDir, name), 'utf8') : null);
    return { ...result, outDir, reviewPoints: read('review-points.md'), ruleMap: read('rule-map.json') };
}

test('camelCase を snake_case にする', () => {
    assert.equal(rules.toSnakeCase('maxNesting'), 'max_nesting');
    assert.equal(rules.toSnakeCase('generatedSuffix2X'), 'generated_suffix2_x');
    assert.equal(rules.toSnakeCase('root'), 'root');
});

test('オプションの値を .editorconfig の文字列にする', () => {
    assert.equal(rules.formatOptionValue('R', 'k', true), 'true');
    assert.equal(rules.formatOptionValue('R', 'k', [0, 1, -1]), '0,1,-1');
    assert.equal(rules.formatOptionValue('R', 'k', 0.5), '0.5');
    assert.equal(rules.formatOptionValue('R', 'k', [{ symbol: 'A', message: 'm' }, { symbol: 'B' }]), 'A=m|B');
    assert.throws(() => rules.formatOptionValue('R', 'k', 'a#b'), rules.RuleError);
});

test('override・disable・プロジェクトのルールをマージする', () => {
    const merged = rules.mergeCodeRules(COMMON, PROJECT);
    assert.deepEqual(merged.map(rule => rule.id), ['DOC-01', 'NAME-01', 'DESIGN-01', 'OLD-01', 'PJ-API-01']);
    const naming = merged[1];
    assert.equal(naming.severity, 'suggestion');
    assert.deepEqual([...naming.options], [['bannedWords', ['mgr', 'btn']], ['maxLength', 40], ['allowShortNames', true]]);
    assert.equal(merged[3].disabled, true);
});

test('規約の誤りは RuleError になる', () => {
    const cases = [
        [{ ...PROJECT, override: { 'NONE-01': {} } }, /override の NONE-01 は共通規約に無い/],
        [{ ...PROJECT, disable: ['NONE-01'] }, /disable の NONE-01/],
        [{ ...PROJECT, rules: [{ id: 'X-01', check: 'ai' }] }, /PJ- で始める/],
        [{ ...PROJECT, rules: [{ id: 'PJ-01', check: 'static' }] }, /diagnostics が要る/],
        [{ ...PROJECT, rules: [{ id: 'PJ-01', check: 'bad' }] }, /check が不正/],
        [{ ...PROJECT, rules: [{ id: 'PJ-01', check: 'static', diagnostics: ['AIT1001'] }] }, /診断 AIT1001 が DOC-01 と PJ-01 の両方にある/],
        [{ ...PROJECT, override: { 'DOC-01': { severity: 'loud' } } }, /severity が不正/],
    ];
    for (const [project, message] of cases) {
        assert.throws(() => rules.mergeCodeRules(COMMON, project), error => error instanceof rules.RuleError && message.test(error.message));
    }
});

test('管理ブロックは既存の改行コードに合わせ、既存のブロックを置き換える', () => {
    const merged = rules.mergeCodeRules(COMMON, PROJECT);
    const created = rules.composeEditorConfig(null, merged, PROJECT.scope).updated;
    assert.ok(created.startsWith('root = true\n\n# BEGIN ai-tools code-rules (generated)\n'));
    assert.ok(created.includes('\n[Assets/**.cs]\nai_tools.enabled = true\nai_tools.naming.banned_words = mgr,btn\nai_tools.naming.max_length = 40\n'));
    assert.ok(created.includes('ai_tools.banned_api.symbols = A.B=使わない|C.D\n'));
    assert.ok(created.includes('dotnet_diagnostic.AIT9999.severity = none\n'));
    assert.ok(created.includes('\n[Assets/**/Generated/**.cs]\ngenerated_code = true\n'));
    assert.ok(created.endsWith('[Assets/ThirdParty/**]\nai_tools.enabled = false\n\n# END ai-tools code-rules\n'));

    const crlf = rules.composeEditorConfig('root = true\r\n[*]\r\nindent_style = space', merged, PROJECT.scope).updated;
    assert.ok(crlf.startsWith('root = true\r\n[*]\r\nindent_style = space\r\n\r\n# BEGIN'));
    assert.equal(crlf.replace(/\r\n/g, '').includes('\n'), false);

    const replaced = rules.composeEditorConfig(`head\n${created}tail\n`, merged, PROJECT.scope);
    assert.equal(replaced.updated, `head\n${created}tail\n`);
    assert.equal(replaced.outside, 'head\nroot = true\n\n\ntail\n');
});

test('規約を解決して .editorconfig・review-points.md・rule-map.json を出す', context => {
    const root = createProject(context, { ...EXAMPLE, override: { ...EXAMPLE.override, 'NAME-01': { severity: 'suggestion' } } });
    const result = resolve(root, ['--common-rules', COMMON_RULES]);
    assert.equal(result.code, 0, result.stdout);
    assert.match(result.stdout, /editorconfig: updated/);
    assert.ok(fs.readFileSync(path.join(root, '.editorconfig'), 'utf8').includes('# resolve-code-rules.js が'));

    const map = JSON.parse(result.ruleMap);
    assert.equal(map.diagnostics.AIT5001, 'PJ-API-01');
    assert.ok(map.rules.some(rule => rule.id === 'NAME-01' && rule.severity === 'suggestion'));
    assert.match(result.reviewPoints, /### NAME-01: .+（候補＋AI: AIT6001）/);
    assert.match(result.reviewPoints, /\| PJ-API-01 \| ログは共通ロガーを使い.+ \| AIT5001 \|/);

    const again = resolve(root, ['--common-rules', COMMON_RULES, '--check']);
    assert.equal(again.code, 0);
    assert.match(again.stdout, /editorconfig: up-to-date/);
});

test('--check で管理ブロックが古ければ終了コード 1 で、書き換えない', context => {
    const root = createProject(context, EXAMPLE, 'root = true\n');
    const result = resolve(root, ['--common-rules', COMMON_RULES, '--check']);
    assert.equal(result.code, 1);
    assert.match(result.stdout, /editorconfig: stale/);
    assert.equal(fs.readFileSync(path.join(root, '.editorconfig'), 'utf8'), 'root = true\n');
    assert.ok(result.reviewPoints);
});

test('管理ブロック外で重大度を手書きしていると警告する', context => {
    const root = createProject(context, EXAMPLE, 'root = true\n[*.cs]\ndotnet_diagnostic.AIT1001.severity = error\n');
    const result = resolve(root, ['--common-rules', COMMON_RULES]);
    assert.equal(result.code, 0);
    assert.match(result.stdout, /WARNING: .+AIT1001（DOC-01）/);
});

test('プロジェクト規約が無ければ終了コード 2', context => {
    const result = resolve(createProject(context, null));
    assert.equal(result.code, 2);
    assert.match(result.stdout, /プロジェクト規約が無い/);
});

test('規約ファイルの誤り・共通規約が見つからない・引数の誤りは終了コード 3', context => {
    const badVersion = resolve(createProject(context, { ...EXAMPLE, version: 2 }), ['--common-rules', COMMON_RULES]);
    assert.equal(badVersion.code, 3);
    assert.match(badVersion.stdout, /規約ファイルの誤り: .+ の version は 1 にする/);

    const noCommon = resolve(createProject(context, EXAMPLE));
    assert.equal(noCommon.code, 3);
    assert.match(noCommon.stdout, /共通規約.+見つからない/);

    assert.equal(runScript(SCRIPT, ['--unknown']).code, 3);
});

test('共通規約を manifest の file: 参照と PackageCache から探す', context => {
    const viaManifest = createProject(context, EXAMPLE);
    const reference = path.relative(path.join(viaManifest, 'Packages'), path.join(REPOSITORY_ROOT, 'unity-AITools')).replace(/\\/g, '/');
    writeFile(path.join(viaManifest, 'Packages', 'manifest.json'), JSON.stringify({ dependencies: { 'com.gitryotaguchi.ai-tools': `file:${reference}` } }));
    assert.equal(rules.findCommonRules(viaManifest), path.resolve(COMMON_RULES));

    const viaCache = createProject(context, EXAMPLE);
    const cached = path.join(viaCache, 'Library', 'PackageCache', 'com.gitryotaguchi.ai-tools@1234', 'CodeRules', 'common.coderules.json');
    writeFile(cached, fs.readFileSync(COMMON_RULES));
    assert.equal(rules.findCommonRules(viaCache), cached);
    assert.equal(resolve(viaCache).code, 0);
});
