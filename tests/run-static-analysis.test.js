const assert = require('node:assert/strict');
const fs = require('fs');
const path = require('path');
const test = require('node:test');
const url = require('url');
const analysis = require('../claude/skills/review/scripts/run-static-analysis');
const { REPOSITORY_ROOT, canRun, createTempFolder, writeFile, runScript } = require('./helpers');

const SCRIPT = 'claude/skills/review/scripts/run-static-analysis.js';
const RESOLVE_SCRIPT = 'claude/skills/review/scripts/resolve-code-rules.js';
const ANALYZER_DLL = path.join(REPOSITORY_ROOT, 'unity-AITools', 'Analyzers', 'AIToolsAnalyzers.dll');
const HAS_DOTNET = canRun('dotnet', ['--version']);

const RULE_MAP = {
    rules: [
        { id: 'DOC-01', check: 'static' },
        { id: 'MAGIC-01', check: 'hybrid' },
    ],
    diagnostics: { AIT1001: 'DOC-01', AIT7001: 'MAGIC-01' },
};

test('パスをプロジェクト直下からの / 区切りの相対パスにする', () => {
    const root = path.resolve('project');
    assert.equal(analysis.toRelativePath(root, 'Assets\\Scripts\\A.cs'), 'Assets/Scripts/A.cs');
    assert.equal(analysis.toRelativePath(root, path.join(root, 'Assets', 'B.cs')), 'Assets/B.cs');
    assert.equal(analysis.toRelativePath(`${root}${path.sep}`, path.join(root.toUpperCase(), 'C.cs')).toLowerCase(), 'c.cs');
    const outside = path.resolve('other', 'D.cs');
    assert.equal(analysis.toRelativePath(root, outside), outside.replace(/\\/g, '/'));
});

test('大文字小文字を区別せずに重複を除いて並べる', () => {
    assert.deepEqual(analysis.sortUnique(['b.cs', 'A.cs', 'a.cs', 'C.cs']), ['A.cs', 'b.cs', 'C.cs']);
});

test('csproj の Compile 要素の Include を読む', () => {
    const xml = `<Project>
  <!-- <Compile Include="Commented.cs" /> -->
  <ItemGroup>
    <Compile Include="Assets\\Scripts\\A.cs" />
    <Compile Include='Assets\\B &amp; C.cs'/>
    <None Include="Assets\\D.cs" />
  </ItemGroup>
</Project>`;
    assert.deepEqual(analysis.readCompileIncludes(xml), ['Assets\\Scripts\\A.cs', 'Assets\\B & C.cs']);
});

test('SARIF から抑制されていない診断を読む', context => {
    const root = createTempFolder(context);
    const fileUri = url.pathToFileURL(path.join(root, 'Assets', 'A.cs')).href;
    const result = (ruleId, line, extra = {}) => ({
        ruleId,
        level: 'warning',
        message: { text: `${ruleId} の説明` },
        locations: [{ physicalLocation: { artifactLocation: { uri: fileUri }, region: { startLine: line, startColumn: 5 } } }],
        ...extra,
    });
    const sarifPath = path.join(root, 'a.sarif');
    writeFile(sarifPath, JSON.stringify({
        runs: [{
            results: [
                result('AIT1001', 3),
                result('CS0168', 4, { level: undefined, suppressions: [] }),
                result('AIT7001', 5, { suppressions: [{ kind: 'inSource' }] }),
                { ruleId: 'CS8032', message: { text: 'no location' } },
            ],
        }],
    }));
    assert.deepEqual(analysis.readSarifResults(sarifPath, root), [
        { File: 'Assets/A.cs', Line: 3, Column: 5, Diagnostic: 'AIT1001', Level: 'warning', Message: 'AIT1001 の説明' },
        { File: 'Assets/A.cs', Line: 4, Column: 5, Diagnostic: 'CS0168', Level: 'warning', Message: 'CS0168 の説明' },
    ]);
});

test('対象ファイルの診断だけを並べ、重複を除いてルールを付ける', () => {
    const finding = (File, Line, Column, Diagnostic) => ({ File, Line, Column, Diagnostic, Level: 'warning', Message: Diagnostic });
    const results = [
        finding('Assets/B.cs', 10, 1, 'AIT7001'),
        finding('Assets/A.cs', 2, 9, 'AIT7001'),
        finding('Assets/A.cs', 2, 3, 'AIT1001'),
        finding('assets/a.cs', 2, 3, 'AIT1001'),
        finding('Assets/Other.cs', 1, 1, 'CS0168'),
        finding('Assets/A.cs', 1, 1, 'CS0168'),
    ];
    const findings = analysis.buildFindings(results, ['Assets/A.cs', 'Assets/B.cs'], RULE_MAP);
    assert.deepEqual(findings.map(item => [item.File, item.Line, item.Column, item.Rule, item.Check]), [
        ['Assets/A.cs', 1, 1, null, null],
        ['Assets/A.cs', 2, 3, 'DOC-01', 'static'],
        ['Assets/A.cs', 2, 9, 'MAGIC-01', 'hybrid'],
        ['Assets/B.cs', 10, 1, 'MAGIC-01', 'hybrid'],
    ]);
    assert.ok(analysis.buildFindings(results, ['Assets/A.cs'], null).every(item => item.Rule === null));
});

test('結果の Markdown に件数表と判定ごとの節を出す', () => {
    const findings = analysis.buildFindings([
        { File: 'Assets/A.cs', Line: 2, Column: 3, Diagnostic: 'AIT1001', Level: 'warning', Message: 'summary が無い' },
        { File: 'Assets/A.cs', Line: 5, Column: 1, Diagnostic: 'AIT7001', Level: 'note', Message: '数値 3' },
        { File: 'Assets/A.cs', Line: 1, Column: 1, Diagnostic: 'CS0168', Level: 'warning', Message: '未使用' },
    ], ['Assets/A.cs'], RULE_MAP);
    const markdown = analysis.buildResultMarkdown(findings, ['Assets/A.cs', 'Assets/New.cs'], ['Assets/New.cs'], ['Editor.csproj']);
    assert.equal(markdown, [
        '## 0. 静的解析の結果',
        '',
        '対象: 2 ファイル（dotnet build + SARIF）',
        '',
        'csproj に含まれていないため未解析（Unity で csproj を再生成してから再実行する）: Assets/New.cs',
        '',
        'AIToolsAnalyzers.dll が入っていない csproj（AIT の診断は出ない。パッケージ導入後に Unity で csproj を再生成する）: Editor.csproj',
        '',
        '| ルール | 診断 | 重大度 | 件数 |',
        '| --- | --- | --- | --- |',
        '| （規約外） | CS0168 | warning | 1 |',
        '| DOC-01 | AIT1001 | warning | 1 |',
        '| MAGIC-01 | AIT7001 | note | 1 |',
        '',
        '### 確定（static）: そのまま修正すべき点に入れる',
        '',
        '- Assets/A.cs:2 [DOC-01 / AIT1001] summary が無い',
        '',
        '### 候補（hybrid）: AI が採否を判断する',
        '',
        '- Assets/A.cs:5 [MAGIC-01 / AIT7001] 数値 3',
        '',
        '### 規約外の診断（コンパイラ・既製アナライザ）',
        '',
        '- Assets/A.cs:1 [CS0168] 未使用',
        '',
    ].join('\n'));
    assert.match(analysis.buildResultMarkdown([], ['Assets/A.cs'], [], []), /\n\n指摘なし\n$/);
});

test('--files はカンマ区切りと複数回指定のどちらも受け付ける', () => {
    const options = analysis.parseOptions(['--files', 'a.cs, b.cs', '--files', 'c.cs', '--project-root', 'p']);
    assert.deepEqual(options.files, ['a.cs', 'b.cs', 'c.cs']);
});

test('対象の .cs が無ければ終了コード 0、csproj が無ければ 4', context => {
    const root = createTempFolder(context);
    const outDir = path.join(root, 'out');
    const none = runScript(SCRIPT, ['--project-root', root, '--out-dir', outDir, '--files', 'Missing.cs,readme.txt']);
    assert.equal(none.code, 0);
    assert.match(none.stdout, /対象の \.cs ファイルが無い/);

    writeFile(path.join(root, 'Assets', 'A.cs'), 'class A {}');
    const noProject = runScript(SCRIPT, ['--project-root', root, '--out-dir', outDir, '--files', 'Assets/A.cs']);
    assert.equal(noProject.code, 4);
    assert.match(noProject.stdout, /uloop compile と uloop get-logs に切り替える/);
});

test('git の差分と未追跡の .cs を対象にする', { skip: !canRun('git', ['--version']) && 'git が無い' }, context => {
    const root = createTempFolder(context);
    const git = (...args) => require('child_process').spawnSync('git', ['-C', root, ...args], { encoding: 'utf8' });
    git('init', '-q');
    writeFile(path.join(root, 'Assets', 'Old.cs'), 'class Old {}');
    git('add', '-A');
    git('-c', 'user.name=t', '-c', 'user.email=t@example.com', 'commit', '-qm', 'init');
    fs.appendFileSync(path.join(root, 'Assets', 'Old.cs'), '\n');
    writeFile(path.join(root, 'Assets', 'New.cs'), 'class New {}');
    // csproj が無いので終了コード 4 になるが、その前に対象が決まっていることを確かめる
    const result = runScript(SCRIPT, ['--project-root', root, '--out-dir', path.join(root, 'out')]);
    assert.equal(result.code, 4, result.stdout);
    assert.equal(result.stdout.includes('対象の .cs ファイルが無い'), false);
});

test('dotnet build で解析し、規約のルール ID ごとにまとめる', { skip: !HAS_DOTNET && 'dotnet が無い', timeout: 300000 }, context => {
    const root = createTempFolder(context);
    writeFile(path.join(root, 'Sample.csproj'), `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <RootNamespace>Sample</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Assets\\Scripts\\Runtime\\Battle\\Calculator.cs" />
    <Analyzer Include="${ANALYZER_DLL}" />
  </ItemGroup>
</Project>
`);
    writeFile(path.join(root, 'Assets', 'Scripts', 'Runtime', 'Battle', 'Calculator.cs'), `namespace Sample.Battle
{
    public class Calculator
    {
        public int Run()
        {
            int unused;
            return 42;
        }
    }
}
`);
    writeFile(path.join(root, 'Assets', 'Scripts', 'NotCompiled.cs'), 'class NotCompiled {}');
    writeFile(path.join(root, '.ai-tools', 'code-rules.json'), JSON.stringify({ version: 1, scope: { include: ['Assets/**.cs'] } }));
    const outDir = path.join(root, 'out');
    const common = path.join(REPOSITORY_ROOT, 'unity-AITools', 'CodeRules', 'common.coderules.json');
    assert.equal(runScript(RESOLVE_SCRIPT, ['--project-root', root, '--out-dir', outDir, '--common-rules', common]).code, 0);

    const result = runScript(SCRIPT, ['--project-root', root, '--out-dir', outDir, '--files',
        'Assets/Scripts/Runtime/Battle/Calculator.cs,Assets/Scripts/NotCompiled.cs']);
    assert.equal(result.code, 0, `${result.stdout}\n${fs.readFileSync(path.join(outDir, 'dotnet-build.log'), 'utf8')}`);

    const json = JSON.parse(fs.readFileSync(path.join(outDir, 'static-analysis.json'), 'utf8'));
    assert.deepEqual(json.notInProject, ['Assets/Scripts/NotCompiled.cs']);
    assert.deepEqual(json.projectsWithoutAnalyzer, []);
    const diagnostics = json.findings.map(finding => `${finding.Rule}:${finding.Diagnostic}:${finding.Line}`);
    // OS によってアナライザの診断が出ないときに原因を追えるよう、生成した .editorconfig とビルドログを添える
    const failureDetail = () => [
        diagnostics.join(', '),
        `root: ${root} (realpath: ${fs.realpathSync(root)})`,
        `--- .editorconfig ---\n${fs.readFileSync(path.join(root, '.editorconfig'), 'utf8')}`,
        `--- dotnet-build.log ---\n${fs.readFileSync(path.join(outDir, 'dotnet-build.log'), 'utf8')}`,
    ].join('\n');
    assert.ok(diagnostics.includes('UNUSED-01:CS0168:7'), failureDetail());
    assert.ok(diagnostics.includes('DOC-01:AIT1001:3'), failureDetail());
    assert.ok(diagnostics.includes('MAGIC-01:AIT7001:8'), failureDetail());
    assert.match(fs.readFileSync(path.join(outDir, 'static-analysis.md'), 'utf8'), /### 確定（static）/);
});
