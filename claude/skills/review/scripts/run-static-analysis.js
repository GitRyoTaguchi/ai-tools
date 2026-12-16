#!/usr/bin/env node
/**
 * Unity が生成した csproj を dotnet build し、SARIF から対象ファイルの診断だけを取り出して、規約のルール ID ごとにまとめる。
 *
 * 使い方:
 *   node run-static-analysis.js --project-root <プロジェクト直下> --out-dir <出力先> --files <a.cs>,<b.cs>
 *
 * オプション:
 *   --project-root <パス>   Unity プロジェクトの直下。省略時はカレントフォルダ
 *   --files <パス,...>      対象の .cs（プロジェクト直下からの相対パスか絶対パス）。カンマ区切り・複数回指定のどちらでもよい。
 *                           省略時は git の差分（--base があればそこから、無ければ HEAD から）と未追跡の .cs
 *   --base <ref>            差分の基点（ブランチ名・コミット）。--files を省略したときだけ使う
 *   --out-dir <パス>        結果（static-analysis.json / static-analysis.md）の出力先。resolve-code-rules.js の rule-map.json もここから読む
 *
 * 終了コード: 0 解析できた（指摘の有無は問わない） / 4 dotnet build で解析できない（uloop compile と get-logs に切り替える）
 */
const childProcess = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const url = require('url');
const { parseArgs } = require('util');

const ANALYZER_FILE_NAME = 'AIToolsAnalyzers.dll';
const EXIT_SUCCESS = 0;
const EXIT_CANNOT_RUN = 4;
const FALLBACK_MESSAGE = 'uloop compile と uloop get-logs に切り替える';

/** 解析を続けられない理由。メッセージを出して終了コード 4 で終わる */
class CannotRunError extends Error {}

/**
 * 大文字小文字を区別せずに文字列を比べる（旧 PowerShell 版の Sort-Object と並びを揃える）。
 */
function compareText(a, b) {
    return String(a ?? '').localeCompare(String(b ?? ''), 'en', { sensitivity: 'accent' });
}

/**
 * 区切りを OS のものにそろえる。csproj の Include は Windows 以外でも \ で書かれているため。
 */
function toNativeSeparators(filePath) {
    return path.sep === '/' ? filePath.replace(/\\/g, '/') : filePath;
}

/**
 * パスをプロジェクト直下からの相対パス（区切りは / ）にする。プロジェクトの外なら絶対パスのまま / 区切りにする。
 */
function toRelativePath(root, filePath) {
    const native = toNativeSeparators(filePath);
    let full = path.resolve(path.isAbsolute(native) ? native : path.join(root, native));
    const prefix = root.replace(/[\\/]+$/, '') + path.sep;
    if (full.toLowerCase().startsWith(prefix.toLowerCase())) full = full.substring(prefix.length);
    return full.replace(/\\/g, '/');
}

/**
 * 大文字小文字を区別せずに重複を除いて並べる。
 */
function sortUnique(items) {
    const sorted = [...items].sort(compareText);
    return sorted.filter((item, index) => index === 0 || compareText(sorted[index - 1], item) !== 0);
}

/**
 * git を実行して出力の行を返す。git が失敗した（リポジトリでないなど）ときはエラーを表示して、出た分だけを返す。
 */
function runGitLines(root, args) {
    const result = childProcess.spawnSync('git', ['-C', root, ...args], { encoding: 'utf8', windowsHide: true });
    if (result.error) throw new Error(`git を起動できなかった: ${result.error.message}`);
    if (result.status !== 0) process.stderr.write(result.stderr);
    return result.stdout.split(/\r?\n/).filter(Boolean);
}

/**
 * git の差分と未追跡のファイルを返す。
 */
function getChangedFiles(root, baseRef) {
    const changed = runGitLines(root, ['diff', '--name-only', baseRef || 'HEAD']);
    const untracked = runGitLines(root, ['ls-files', '--others', '--exclude-standard']);
    return [...changed, ...untracked];
}

/**
 * XML の属性値の文字参照（&amp; など）を戻す。
 */
function decodeXmlEntities(text) {
    const named = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'" };
    return text.replace(/&(#x[0-9a-fA-F]+|#[0-9]+|[a-z]+);/g, (match, entity) => {
        if (entity.startsWith('#x')) return String.fromCodePoint(parseInt(entity.substring(2), 16));
        if (entity.startsWith('#')) return String.fromCodePoint(parseInt(entity.substring(1), 10));
        return named[entity] ?? match;
    });
}

/**
 * csproj の内容から Compile 要素の Include を取り出す。
 */
function readCompileIncludes(xml) {
    const withoutComments = xml.replace(/<!--[\s\S]*?-->/g, '');
    const includes = [];
    for (const match of withoutComments.matchAll(/<(?:[\w.-]+:)?Compile\b[^>]*?\sInclude\s*=\s*(["'])(.*?)\1/g)) {
        if (match[2]) includes.push(decodeXmlEntities(match[2]));
    }
    return includes;
}

/**
 * csproj の Compile 要素から、どの csproj がどのファイルをコンパイルするかを引く表を作る（キーは小文字の相対パス）。
 */
function buildCompileMap(root) {
    const map = new Map();
    const projects = fs.readdirSync(root, { withFileTypes: true })
        .filter(entry => entry.isFile() && entry.name.toLowerCase().endsWith('.csproj'))
        .map(entry => path.join(root, entry.name));
    for (const project of projects) {
        for (const include of readCompileIncludes(fs.readFileSync(project, 'utf8'))) {
            map.set(toRelativePath(root, include).toLowerCase(), project);
        }
    }
    return map;
}

/**
 * dotnet が使えるかを返す。
 */
function hasDotnet() {
    const result = childProcess.spawnSync('dotnet', ['--version'], { stdio: 'ignore', windowsHide: true });
    return !result.error;
}

/**
 * dotnet build を実行し、出力をログファイルへ追記する。終了コードを返す。
 */
function runDotnetBuild(args, logPath) {
    const result = childProcess.spawnSync('dotnet', ['build', ...args], { windowsHide: true, maxBuffer: 256 * 1024 * 1024 });
    if (result.error) throw new Error(`dotnet を起動できなかった: ${result.error.message}`);
    fs.appendFileSync(logPath, Buffer.concat([result.stdout || Buffer.alloc(0), result.stderr || Buffer.alloc(0)]));
    return result.status;
}

/**
 * SARIF の URI をファイルパスにする。
 */
function sarifUriToPath(uri) {
    try {
        return url.fileURLToPath(uri);
    } catch {
        return decodeURIComponent(uri);
    }
}

/**
 * SARIF ファイルから診断を読む。#pragma や SuppressMessage で抑制したものは違反として扱わない。
 */
function readSarifResults(sarifPath, root) {
    const sarif = JSON.parse(fs.readFileSync(sarifPath, 'utf8').replace(/^\uFEFF/, ''));
    // Mac \u306E /var \u2192 /private/var \u306E\u3088\u3046\u306B\u3001\u30B3\u30F3\u30D1\u30A4\u30E9\u304C\u30EA\u30F3\u30AF\u3092\u89E3\u6C7A\u3057\u305F\u30D1\u30B9\u3067\u5831\u544A\u3057\u3066\u3082\u76F8\u5BFE\u30D1\u30B9\u306B\u3067\u304D\u308B\u3088\u3046\u306B\u3059\u308B
    const realRoot = fs.realpathSync.native(root);
    const toProjectPath = filePath => {
        const relative = toRelativePath(root, filePath);
        return path.isAbsolute(toNativeSeparators(relative)) && realRoot !== root ? toRelativePath(realRoot, filePath) : relative;
    };
    const findings = [];
    for (const run of sarif.runs || []) {
        for (const result of run.results || []) {
            if (Array.isArray(result.suppressions) ? result.suppressions.length > 0 : result.suppressions) continue;
            const location = result.locations && result.locations[0] && result.locations[0].physicalLocation;
            if (!location) continue;
            const region = location.region || {};
            findings.push({
                File: toProjectPath(sarifUriToPath(location.artifactLocation.uri)),
                Line: Number(region.startLine) || 0,
                Column: Number(region.startColumn) || 0,
                Diagnostic: String(result.ruleId ?? ''),
                Level: result.level ? String(result.level) : 'warning',
                Message: String((result.message && result.message.text) ?? ''),
            });
        }
    }
    return findings;
}

/**
 * 対象ファイルの診断だけを残して重複を除き、規約のルール ID と判定方法（static / hybrid）を付ける。
 * @param {object[]} results SARIF から読んだ診断
 * @param {string[]} targets 対象ファイルの相対パス
 * @param {object|null} ruleMap rule-map.json の内容（無ければ null）
 */
function buildFindings(results, targets, ruleMap) {
    const targetSet = new Set(targets.map(target => target.toLowerCase()));
    const checkByRule = new Map();
    const ruleByDiagnostic = new Map();
    if (ruleMap) {
        for (const rule of ruleMap.rules || []) checkByRule.set(String(rule.id).toLowerCase(), rule.check);
        for (const [diagnostic, rule] of Object.entries(ruleMap.diagnostics || {})) ruleByDiagnostic.set(diagnostic.toLowerCase(), rule);
    }
    const compareFinding = (a, b) => compareText(a.File, b.File) || a.Line - b.Line || a.Column - b.Column
        || compareText(a.Diagnostic, b.Diagnostic);
    const sorted = results.filter(result => targetSet.has(result.File.toLowerCase())).sort(compareFinding);
    return sorted
        .filter((finding, index) => index === 0 || compareFinding(sorted[index - 1], finding) !== 0)
        .map(finding => {
            const rule = ruleByDiagnostic.get(finding.Diagnostic.toLowerCase()) ?? null;
            const check = rule ? (checkByRule.get(String(rule).toLowerCase()) ?? null) : null;
            return { ...finding, Rule: rule, Check: check };
        });
}

/**
 * 診断1件を Markdown の箇条書き1行にする。
 */
function formatFinding(finding) {
    const rule = finding.Rule ? `${finding.Rule} / ` : '';
    return `- ${finding.File}:${finding.Line} [${rule}${finding.Diagnostic}] ${finding.Message}`;
}

/**
 * ルール・診断・重大度ごとの件数の表の行を返す。
 */
function buildSummaryRows(findings) {
    const groups = new Map();
    for (const finding of findings) {
        const key = `${finding.Rule ?? ''}, ${finding.Diagnostic}, ${finding.Level}`;
        const lowerKey = key.toLowerCase();
        if (!groups.has(lowerKey)) groups.set(lowerKey, { key, first: finding, count: 0 });
        groups.get(lowerKey).count++;
    }
    return [...groups.values()]
        .sort((a, b) => compareText(a.key, b.key))
        .map(group => `| ${group.first.Rule || '（規約外）'} | ${group.first.Diagnostic} | ${group.first.Level} | ${group.count} |`);
}

/**
 * 静的解析の結果（static-analysis.md）の内容を作る。
 */
function buildResultMarkdown(findings, targets, notInProject, projectsWithoutAnalyzer) {
    const lines = ['## 0. 静的解析の結果', '', `対象: ${targets.length} ファイル（dotnet build + SARIF）`];
    if (notInProject.length > 0) {
        lines.push('', `csproj に含まれていないため未解析（Unity で csproj を再生成してから再実行する）: ${notInProject.join(', ')}`);
    }
    if (projectsWithoutAnalyzer.length > 0) {
        lines.push('', `${ANALYZER_FILE_NAME} が入っていない csproj（AIT の診断は出ない。パッケージ導入後に Unity で csproj を再生成する）: ${projectsWithoutAnalyzer.join(', ')}`);
    }
    lines.push('');
    if (findings.length === 0) {
        lines.push('指摘なし');
        return `${lines.join('\n')}\n`;
    }
    lines.push('| ルール | 診断 | 重大度 | 件数 |', '| --- | --- | --- | --- |', ...buildSummaryRows(findings));

    const sections = [
        { title: '確定（static）: そのまま修正すべき点に入れる', items: findings.filter(finding => finding.Check === 'static') },
        { title: '候補（hybrid）: AI が採否を判断する', items: findings.filter(finding => finding.Check === 'hybrid') },
        { title: '規約外の診断（コンパイラ・既製アナライザ）', items: findings.filter(finding => !finding.Check) },
    ];
    for (const section of sections.filter(item => item.items.length > 0)) {
        lines.push('', `### ${section.title}`, '');
        // 同じ行の診断は列の順に並べる（旧 PowerShell 版は同じ行の中の並びが不定だった）
        const items = [...section.items].sort((a, b) => compareText(a.File, b.File) || a.Line - b.Line || a.Column - b.Column);
        for (const finding of items) lines.push(formatFinding(finding));
    }
    return `${lines.join('\n')}\n`;
}

/**
 * コマンドライン引数を読む。不正なら例外を投げる。
 */
function parseOptions(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            'project-root': { type: 'string', default: process.cwd() },
            files: { type: 'string', multiple: true, default: [] },
            base: { type: 'string' },
            'out-dir': { type: 'string', default: path.join(os.tmpdir(), 'ai-tools-review') },
        },
    });
    return {
        projectRoot: values['project-root'],
        files: values.files.flatMap(value => value.split(',')).map(value => value.trim()).filter(Boolean),
        base: values.base,
        outDir: values['out-dir'],
    };
}

/**
 * 対象の .cs（プロジェクトにある .cs だけ）を相対パスで返す。
 */
function resolveTargets(root, options) {
    const files = options.files.length > 0 ? options.files : getChangedFiles(root, options.base);
    // root は実パスなので、絶対パスで渡されたファイルも実パスにそろえてから相対パスにする
    const toRealIfAbsolute = file => (path.isAbsolute(file) && fs.existsSync(file) ? fs.realpathSync.native(file) : file);
    return sortUnique(files.map(file => toRelativePath(root, toRealIfAbsolute(file)))
        .filter(relative => relative.endsWith('.cs') && fs.existsSync(path.join(root, relative))));
}

/**
 * 対象を含む csproj ごとにビルドして SARIF を読み、診断をすべて返す。
 */
function analyzeProjects(projects, root, outDir) {
    const logPath = path.join(outDir, 'dotnet-build.log');
    fs.writeFileSync(logPath, '', 'utf8');
    const results = [];
    for (const project of projects) {
        const name = path.basename(project, path.extname(project));
        const sarifPath = path.join(outDir, `${name}.sarif`);
        fs.rmSync(sarifPath, { force: true });

        // 依存先を先に通常ビルドしておき、対象の csproj だけを作り直して SARIF を取る（依存先の SARIF で上書きされないようにする）
        runDotnetBuild([project, '-nologo', '-v:q'], logPath);
        runDotnetBuild([project, '--no-dependencies', '--no-incremental', '-nologo', '-v:q', `-p:ErrorLog=${sarifPath}%2Cversion=2.1`], logPath);
        if (!fs.existsSync(sarifPath)) {
            throw new CannotRunError(`${name} の解析結果（SARIF）が出なかった。ログ: ${logPath}`);
        }
        results.push(...readSarifResults(sarifPath, root));
    }
    return results;
}

/**
 * 静的解析を実行して結果を出力し、終了コードを返す。
 */
function run(options) {
    const givenRoot = path.resolve(options.projectRoot);
    if (!fs.existsSync(givenRoot)) throw new Error(`プロジェクトのフォルダが無い: ${givenRoot}`);
    // シンボリックリンク越しのパス（Mac の /var → /private/var など）のままだと、コンパイラはソースを実パスで、
    // MSBuild は .editorconfig をリンク側のパスで扱い、[Assets/**.cs] などのセクションが当たらなくなるので実パスにそろえる
    const root = fs.realpathSync.native(givenRoot);
    fs.mkdirSync(options.outDir, { recursive: true });

    const targets = resolveTargets(root, options);
    if (targets.length === 0) {
        console.log('対象の .cs ファイルが無い');
        return EXIT_SUCCESS;
    }
    if (!hasDotnet()) {
        console.log(`dotnet が無いので解析できない。${FALLBACK_MESSAGE}`);
        return EXIT_CANNOT_RUN;
    }
    const compileMap = buildCompileMap(root);
    if (compileMap.size === 0) {
        console.log(`Unity が生成した csproj が無いので解析できない。Unity で csproj を生成するか、${FALLBACK_MESSAGE}`);
        return EXIT_CANNOT_RUN;
    }

    const notInProject = targets.filter(target => !compileMap.has(target.toLowerCase()));
    const projects = sortUnique(targets.map(target => compileMap.get(target.toLowerCase())).filter(Boolean));
    const projectsWithoutAnalyzer = projects
        .filter(project => !fs.readFileSync(project, 'utf8').toLowerCase().includes(ANALYZER_FILE_NAME.toLowerCase()))
        .map(project => path.basename(project));

    const results = analyzeProjects(projects, root, options.outDir);
    const ruleMapPath = path.join(options.outDir, 'rule-map.json');
    const ruleMap = fs.existsSync(ruleMapPath) ? JSON.parse(fs.readFileSync(ruleMapPath, 'utf8').replace(/^\uFEFF/, '')) : null;
    const findings = buildFindings(results, targets, ruleMap);

    const jsonPath = path.join(options.outDir, 'static-analysis.json');
    const json = { targets, notInProject, projectsWithoutAnalyzer, findings };
    fs.writeFileSync(jsonPath, `${JSON.stringify(json, null, 2)}\n`, 'utf8');

    const markdown = buildResultMarkdown(findings, targets, notInProject, projectsWithoutAnalyzer);
    fs.writeFileSync(path.join(options.outDir, 'static-analysis.md'), markdown, 'utf8');
    console.log(markdown);
    console.log(`json: ${jsonPath}`);
    if (!ruleMap) console.log('rule-map.json が無いのでルール ID を付けていない。先に resolve-code-rules.js を実行する');
    return EXIT_SUCCESS;
}

/**
 * 引数を読んで静的解析を実行し、終了コードを返す。失敗はメッセージを出して 4 を返す。
 */
function main(argv) {
    try {
        return run(parseOptions(argv));
    } catch (error) {
        const prefix = error instanceof CannotRunError ? '' : '静的解析に失敗した: ';
        console.log(`${prefix}${error.message}`);
        console.log(FALLBACK_MESSAGE);
        return EXIT_CANNOT_RUN;
    }
}

if (require.main === module) process.exitCode = main(process.argv.slice(2));

module.exports = {
    toRelativePath,
    sortUnique,
    readCompileIncludes,
    readSarifResults,
    buildFindings,
    buildResultMarkdown,
    parseOptions,
    main,
};
