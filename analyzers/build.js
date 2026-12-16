#!/usr/bin/env node
/**
 * 自作アナライザをテストしてから Release でビルドし、Unity パッケージ（unity-AITools/Analyzers）へ DLL をコピーする。
 * .meta は既存のものを使う（RoslynAnalyzer ラベルとプラットフォーム設定を保つため、DLL だけを差し替える）。
 *
 * 使い方:
 *   node analyzers/build.js
 *   node analyzers/build.js --skip-tests
 *
 * オプション:
 *   --skip-tests           テストを省く
 *   --destination <パス>   DLL のコピー先。既定は unity-AITools/Analyzers/AIToolsAnalyzers.dll（動作確認用）
 *
 * 終了コード: 0 成功 / 1 失敗（dotnet が無い・テストやビルドの失敗）
 */
const fs = require('fs');
const path = require('path');
const { parseArgs } = require('util');
const platform = require('../scripts/lib/platform');

const ANALYZERS_ROOT = __dirname;
const SOLUTION = path.join(ANALYZERS_ROOT, 'AIToolsAnalyzers.sln');
const PROJECT = path.join(ANALYZERS_ROOT, 'AIToolsAnalyzers', 'AIToolsAnalyzers.csproj');
const BUILT_DLL = path.join(ANALYZERS_ROOT, 'AIToolsAnalyzers', 'bin', 'Release', 'netstandard2.0', 'AIToolsAnalyzers.dll');
const DESTINATION = path.join(ANALYZERS_ROOT, '..', 'unity-AITools', 'Analyzers', 'AIToolsAnalyzers.dll');

/**
 * dotnet を実行し、失敗したらメッセージ付きで例外を投げる。
 */
function runDotnet(args, failureMessage) {
    if (platform.runCommand('dotnet', args) !== 0) throw new Error(failureMessage);
}

/**
 * 引数に従ってテスト・ビルド・コピーを行う。
 */
function main(argv) {
    const { values } = parseArgs({
        args: argv,
        options: {
            'skip-tests': { type: 'boolean', default: false },
            destination: { type: 'string', default: DESTINATION },
        },
    });
    if (!platform.findExecutable('dotnet')) throw new Error('dotnet が見つかりません。.NET SDK をインストールしてください。');

    if (!values['skip-tests']) runDotnet(['test', SOLUTION, '-nologo', '-v:q'], 'テストが失敗した');
    runDotnet(['build', PROJECT, '-c', 'Release', '-nologo', '-v:q'], 'ビルドが失敗した');

    const destination = path.resolve(values.destination);
    fs.copyFileSync(BUILT_DLL, destination);
    console.log(`copied: ${destination}`);
}

try {
    main(process.argv.slice(2));
} catch (error) {
    console.error(error.message);
    process.exitCode = 1;
}
