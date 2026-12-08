using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace AITools.Editor.AIBridge
{
    /// <summary> ローカルのClaude Code CLIを非対話(-p)で起動するプロバイダ </summary>
    public class ClaudeCliProvider : IAIProvider
    {
        private const string ExecutablePathKey = "AITools.AIBridge.ClaudeExecutablePath";
        private const string DefaultExecutable = "claude";

        /// <summary> UnityのPATHにclaudeが無い環境向けに、フルパスを上書きできる </summary>
        public static string ExecutablePath
        {
            get => EditorPrefs.GetString(ExecutablePathKey, DefaultExecutable);
            set => EditorPrefs.SetString(ExecutablePathKey, value);
        }

        // CLIにモデル一覧を返すコマンドが無いため、常に最新を指すエイリアスを並べる。新モデルが出たらここへ足す
        private static readonly string[] ModelAliases = { "fable", "opus", "sonnet", "haiku" };

        /// <summary> 選択可能なモデル名の一覧を返す </summary>
        public IReadOnlyList<string> GetAvailableModels()
        {
            return ModelAliases;
        }

        /// <summary> Claude CLIを別スレッドで実行し、結果を非同期で返す </summary>
        public Task<AIResponse> RequestAsync(AIRequest request, CancellationToken cancellationToken)
        {
            // EditorPrefsはメインスレッド限定のため、別スレッドへ渡す前に取得する
            var executablePath = ExecutablePath;

            // 待機でエディタを止めないよう別スレッドで実行する
            return Task.Run(() => Run(executablePath, request, cancellationToken), cancellationToken);
        }

        /// <summary> Claude CLIプロセスを起動して完了まで待機し、出力を応答に変換する </summary>
        private static AIResponse Run(string executablePath, AIRequest request, CancellationToken cancellationToken)
        {
            var startInfo = CreateStartInfo(executablePath, request);

            using (var process = new Process { StartInfo = startInfo })
            {
                try
                {
                    process.Start();
                }
                catch (Exception exception)
                {
                    return AIResponse.Failure($"claudeを起動できません({executablePath}): {exception.Message}");
                }

                // 本文は引数長・エスケープの制約を避けるため標準入力で渡す
                process.StandardInput.Write(request.UserPrompt);
                process.StandardInput.Close();

                var standardError = new StringBuilder();
                process.ErrorDataReceived += (_, data) => standardError.AppendLine(data.Data);
                process.BeginErrorReadLine();
                var outputTask = process.StandardOutput.ReadToEndAsync();

                if (!WaitForExit(process, request.TimeoutSeconds, cancellationToken))
                {
                    return AIResponse.Failure(cancellationToken.IsCancellationRequested ? "キャンセルされました" : "AIの応答がタイムアウトしました");
                }

                process.WaitForExit();
                return ParseOutput(outputTask.Result, standardError.ToString(), process.ExitCode);
            }
        }

        /// <summary> Claude CLIを実行するためのプロセス起動情報を組み立てる </summary>
        private static ProcessStartInfo CreateStartInfo(string executablePath, AIRequest request)
        {
            var startInfo = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add("--output-format");
            startInfo.ArgumentList.Add("json");
            startInfo.ArgumentList.Add("--no-session-persistence");

            // 文章生成だけが目的なので、ファイル操作などのツールは一切渡さない
            startInfo.ArgumentList.Add("--tools");
            startInfo.ArgumentList.Add(string.Empty);

            AddOption(startInfo, "--system-prompt", request.SystemPrompt);
            AddOption(startInfo, "--json-schema", request.JsonSchema);
            AddOption(startInfo, "--model", request.Model);
            return startInfo;
        }

        /// <summary> 値が指定されているときだけCLIの引数にオプションを追加する </summary>
        private static void AddOption(ProcessStartInfo startInfo, string name, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            startInfo.ArgumentList.Add(name);
            startInfo.ArgumentList.Add(value);
        }

        /// <summary> 終了すればtrue。タイムアウト・キャンセル時はプロセスを落としてfalse </summary>
        private static bool WaitForExit(Process process, int timeoutSeconds, CancellationToken cancellationToken)
        {
            var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            while (!process.WaitForExit(200))
            {
                if (cancellationToken.IsCancellationRequested || DateTime.UtcNow > deadline)
                {
                    process.Kill();
                    return false;
                }
            }
            return true;
        }

        /// <summary> CLIの標準出力を解析して応答に変換する。終了コードが異常なら失敗として扱う </summary>
        private static AIResponse ParseOutput(string output, string standardError, int exitCode)
        {
            JObject json;
            try
            {
                json = JObject.Parse(output);
            }
            catch (Exception)
            {
                return AIResponse.Failure($"claudeの出力を解析できません(exit={exitCode}): {standardError}{output}");
            }

            if (json.Value<bool>("is_error"))
            {
                return AIResponse.Failure(json.Value<string>("result") ?? standardError);
            }

            // JSON Schema指定時はstructured_output、未指定時はresultに本文が入る
            var structured = json["structured_output"];
            return structured != null && structured.Type != JTokenType.Null
                ? AIResponse.Success(structured.ToString())
                : AIResponse.Success(json.Value<string>("result"));
        }
    }
}
