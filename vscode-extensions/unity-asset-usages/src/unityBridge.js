'use strict';

// uloop CLI を呼んで、起動中の Unity Editor でアセットを開く。開けないときは YAML を開く・エクスプローラーで表示する代替手段を出す。
//
// 対象（target）= { projectRoot, assetPath, gameObjectId?, objectPath?, line? }
//   assetPath はプロジェクトルートからの相対パス、gameObjectId はアセット内での fileID（文字列）

const { execFile } = require('child_process');
const path = require('path');
const vscode = require('vscode');

const OPEN_TIMEOUT_MS = 120000;
const FOCUS_TIMEOUT_MS = 15000;
const SETUP_GUIDE_URL = 'https://github.com/GitRyoTaguchi/ai-tools/blob/main/unity-AITools/Editor/UloopTool/README.md';
// uloop が open-asset を知らないとき（unity-AITools が古い・未導入）の出力
const UNKNOWN_COMMAND_PATTERN = /unknown (command|tool)|no such command|is not a (known|valid) command|command not found/i;

const ACTION_OPEN_YAML = 'YAML を開く';
const ACTION_REVEAL = 'エクスプローラーで表示';
const ACTION_SETUP_GUIDE = '導入手順を開く';

/**
 * 対象アセットの絶対パス
 */
function absolutePathOf(target) {
  return path.join(target.projectRoot, target.assetPath);
}

/**
 * アセットの YAML をテキストとして開き、使用箇所の行へ移動する
 */
async function openYaml(target) {
  const document = await vscode.workspace.openTextDocument(vscode.Uri.file(absolutePathOf(target)));
  const line = Math.max(0, Math.min((target.line || 1) - 1, document.lineCount - 1));
  const position = new vscode.Position(line, 0);
  await vscode.window.showTextDocument(document, {
    selection: new vscode.Range(position, position),
    preview: true,
  });
}

/**
 * アセットを OS のエクスプローラーで表示する
 */
async function revealInExplorer(target) {
  await vscode.commands.executeCommand('revealFileInOS', vscode.Uri.file(absolutePathOf(target)));
}

/**
 * アセットのパス（プロジェクトルートからの相対パス）をクリップボードへコピーする
 */
async function copyAssetPath(target) {
  await vscode.env.clipboard.writeText(target.assetPath);
  vscode.window.setStatusBarMessage(`コピーしました: ${target.assetPath}`, 3000);
}

/**
 * uloop の出力から JSON を取り出す。読めなければ null
 */
function parseUloopOutput(stdout) {
  const start = stdout.indexOf('{');
  const end = stdout.lastIndexOf('}');
  if (start < 0 || end < start) {
    return null;
  }
  try {
    return JSON.parse(stdout.slice(start, end + 1));
  } catch {
    return null;
  }
}

/**
 * uloop CLI の呼び出しと、失敗したときの代替手段の案内を受け持つ
 */
class UnityBridge {
  /**
   * @param {vscode.OutputChannel} output
   */
  constructor(output) {
    this.output = output;
  }

  /**
   * 起動中の Unity Editor でアセットを開き、GameObject を選択して Unity を前面に出す。失敗したら代替手段を通知する
   */
  async openInUnity(target) {
    const args = ['open-asset', '--asset-path', target.assetPath];
    if (target.gameObjectId && target.gameObjectId !== '0') {
      args.push('--file-id', target.gameObjectId);
    }
    if (target.objectPath) {
      args.push('--object-path', target.objectPath);
    }

    // シーンを開くときは Unity 側で保存確認のダイアログが出ることがあるので、先に Unity を前面に出しておく
    const isScene = target.assetPath.toLowerCase().endsWith('.unity');
    const earlyFocus = isScene ? this.focusUnity(target.projectRoot) : null;

    const result = await vscode.window.withProgress(
      { location: vscode.ProgressLocation.Window, title: `Unity で開いています: ${path.basename(target.assetPath)}` },
      () => this.runUloop(target.projectRoot, args, OPEN_TIMEOUT_MS),
    );
    if (result.json && result.json.Success) {
      if (!earlyFocus) {
        await this.focusUnity(target.projectRoot);
      }
      this.output.appendLine(`open-asset: ${result.json.Message || ''}`);
      vscode.window.setStatusBarMessage(`Unity: ${result.json.Message || 'アセットを開きました'}`, 5000);
      return;
    }
    await this.showFailure(result, target);
  }

  /**
   * Unity の Editor ウィンドウを前面に出す。失敗しても何もしない（開く操作自体は済んでいるため）
   */
  async focusUnity(projectRoot) {
    const result = await this.runUloop(projectRoot, ['focus-window'], FOCUS_TIMEOUT_MS);
    if (!result.json || !result.json.Success) {
      this.output.appendLine(`focus-window に失敗しました: ${this.describeFailure(result)}`);
    }
  }

  /**
   * uloop を実行し、結果の JSON と出力を返す。例外は投げない
   * @returns {Promise<{ json: object|null, stdout: string, stderr: string, error: Error|null }>}
   */
  runUloop(projectRoot, args, timeoutMs) {
    const uloopPath = vscode.workspace.getConfiguration('unityAssetUsages').get('uloopPath') || 'uloop';
    const fullArgs = [...args, '--project-path', projectRoot];
    this.output.appendLine(`> ${uloopPath} ${fullArgs.join(' ')}`);
    return new Promise((resolve) => {
      execFile(uloopPath, fullArgs, { cwd: projectRoot, timeout: timeoutMs, windowsHide: true }, (error, stdout, stderr) => {
        const output = String(stdout || '');
        resolve({ json: parseUloopOutput(output), stdout: output, stderr: String(stderr || ''), error });
      });
    });
  }

  /**
   * 失敗の理由を 1 行の文章にする
   */
  describeFailure(result) {
    const json = result.json;
    if (json) {
      const message = (json.Error && json.Error.Message) || json.Message || json.ErrorMessage;
      if (message) {
        return message;
      }
    }
    const text = (result.stderr || result.stdout).trim();
    if (text) {
      return text.split(/\r?\n/)[0];
    }
    if (result.error && result.error.killed) {
      return 'uloop が時間内に応答しませんでした';
    }
    return result.error ? result.error.message : '不明なエラー';
  }

  /**
   * 開けなかった理由に応じて、代替手段のボタン付きで通知する
   */
  async showFailure(result, target) {
    const description = this.describeFailure(result);
    this.output.appendLine(`open-asset に失敗しました: ${description}`);
    if (result.stdout || result.stderr) {
      this.output.appendLine((result.stdout + result.stderr).trim());
    }

    let message;
    const actions = [];
    if (result.error && result.error.code === 'ENOENT') {
      message = 'uloop コマンドが見つかりません。unity-AITools（uLoop）の導入手順を確認してください。';
      actions.push(ACTION_SETUP_GUIDE);
    } else if (UNKNOWN_COMMAND_PATTERN.test(description) || UNKNOWN_COMMAND_PATTERN.test(result.stdout + result.stderr)) {
      message = 'Unity 側に open-asset コマンドがありません。unity-AITools を更新し、`uloop sync` を実行してください。';
      actions.push(ACTION_SETUP_GUIDE);
    } else {
      message = `Unity で開けませんでした: ${description}`;
    }
    actions.push(ACTION_OPEN_YAML, ACTION_REVEAL);

    const choice = await vscode.window.showWarningMessage(message, ...actions);
    if (choice === ACTION_OPEN_YAML) {
      await openYaml(target);
    } else if (choice === ACTION_REVEAL) {
      await revealInExplorer(target);
    } else if (choice === ACTION_SETUP_GUIDE) {
      await vscode.env.openExternal(vscode.Uri.parse(SETUP_GUIDE_URL));
    }
  }
}

module.exports = {
  UnityBridge,
  openYaml,
  revealInExplorer,
  copyAssetPath,
};
