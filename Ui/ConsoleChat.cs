using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SoftExamRAG.NET.Eval;
using SoftExamRAG.NET.Loaders;
using SoftExamRAG.NET.Models;
using SoftExamRAG.NET.Rag;

namespace SoftExamRAG.NET.Ui
{
    /// <summary>
    /// 交互式控制台聊天界面：REPL 循环 + 斜杠命令 + 分层着色。
    /// 展示约定：检索过程等“中间产出”用暗色（DarkGray），最终答案用亮色（Cyan 前缀 + White 正文），
    /// 错误用红色——让用户一眼区分“过程噪音”与“结果”。
    /// 管道（RagPipeline）只产出数据与流式回调，所有展示细节（颜色、截断、前缀）由本类决定。
    /// </summary>
    public class ConsoleChat
    {
        private const string Prompt = "> ";
        private const int PreviewLength = 50;

        private const string HelpText = """
        命令：
          /help     显示本帮助
          /verbose  切换片段显示模式（截断 / 完整）
          /reload   重新加载 docs/ 并重建索引
          /stats    显示知识库状态
          /eval     运行检索质量评估（评估集 Eval/eval-set.json）
          /rerank   切换精排（rerank）开/关
          /exit     退出（或按 Ctrl+C，或输入 exit）
        直接输入问题后回车即可提问。
        """;

        private static readonly HashSet<string> ExitWords = new(StringComparer.OrdinalIgnoreCase)
            { "/exit", "/quit", "/q", "exit", "quit", "q" };

        private readonly RagPipeline _rag;
        private readonly DocumentLoader _loader;
        private readonly Evaluator _evaluator;
        private readonly string _docsPath;

        private bool _verbose;
        private bool _exitRequested;
        private int _documentCount;
        private int _chunkCount;

        public ConsoleChat(RagPipeline rag, DocumentLoader loader, string docsPath)
        {
            _rag = rag;
            _loader = loader;
            _docsPath = docsPath;
            _evaluator = new Evaluator(rag); // 复用同一管道实例，保证“评估测的”就是“实际在用的”检索路径
        }

        public async Task RunAsync()
        {
            Console.OutputEncoding = Encoding.UTF8;
            // 仅在输入为重定向流（如自动化测试的管道）时设置输入编码。
            // 交互终端下设置 InputEncoding=UTF8 会让 Windows 中文输入被读成一串 U+FFFD；
            // 终端路径走宽字符 API，本来就能正确读中文，绝不能碰它。
            if (Console.IsInputRedirected)
            {
                try { Console.InputEncoding = Encoding.UTF8; } catch { /* 环境不支持时忽略 */ }
            }
            PrintBanner();

            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true; // 拦截默认终止，交由主循环优雅退出
                _exitRequested = true;
            };

            await LoadAndIndexAsync();

            while (!_exitRequested)
            {
                Write(Prompt, ConsoleColor.Cyan);
                var input = Console.ReadLine();
                if (input == null) break; // Ctrl+C 会让 ReadLine 返回 null
                // 粘贴/管道可能带入 UTF-8 BOM（U+FEFF）等格式字符，Trim 不会去除它，会导致命令识别失效
                input = input.Trim().TrimStart('\uFEFF');
                if (input.Length == 0) continue;
                if (ExitWords.Contains(input)) break;
                if (input.StartsWith('/'))
                {
                    await HandleCommandAsync(input);
                    continue;
                }

                await AskSafelyAsync(input);
            }

            WriteLine("已退出，再见。", ConsoleColor.DarkGray);
        }

        /// <summary>提问（带错误韧性）：任何异常只提示并恢复循环，不终止程序。</summary>
        private async Task AskSafelyAsync(string question)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var headerShown = false;
                await _rag.AskAsync(question,
                    onRetrieved: chunks =>
                    {
                        // 查询回显：把实际送达嵌入服务的字符串显示出来（不可见字符转义），
                        // 排查“复制粘贴带入不可见字符导致检索异常”这类问题
                        WriteLine($"-- 查询：\"{Describe(question)}\"（{question.Length} 字符）--",
                            ConsoleColor.DarkGray);
                        if (_rag.LastRerankError != null)
                            WriteLine($"[警告] {_rag.LastRerankError}", ConsoleColor.Yellow);
                        PrintRetrieved(chunks);
                    },
                    onDelta: delta =>
                    {
                        if (!headerShown)
                        {
                            WriteLine("\n-- 回答 --", ConsoleColor.Cyan);
                            headerShown = true;
                        }
                        Write(delta, ConsoleColor.White);
                    });

                if (!headerShown)
                    WriteLine("\n-- 回答 --\n（模型未返回内容）", ConsoleColor.Cyan);

                Console.WriteLine();
                WriteLine($"耗时 {sw.Elapsed.TotalSeconds:F1}s", ConsoleColor.DarkGray);
                Console.WriteLine();
            }
            catch (Exception ex)
            {
                WriteLine($"\n[出错] {ex.Message}", ConsoleColor.Red);
                WriteLine("已恢复，可直接继续提问。", ConsoleColor.DarkGray);
            }
        }

        /// <summary>检索过程输出：暗色，显示最终排序分与各路原始分（精排开/关双态），片段默认截断预览，/verbose 切换完整显示。</summary>
        private void PrintRetrieved(IReadOnlyList<RetrievedChunk> chunks)
        {
            WriteLine($"\n-- 检索到 {chunks.Count} 个片段（{(_rag.RerankEnabled ? "粗筛（向量 + BM25 → RRF） → 精排（rerank）" : "粗筛：向量 + BM25 → RRF 融合")}，{(_verbose ? "完整" : "预览")}模式，/verbose 切换）--",
                ConsoleColor.DarkGray);
            foreach (var item in chunks)
            {
                var text = _verbose ? item.Chunk.Content : Preview(item.Chunk.Content);
                // 精排开启时 Score 为精排分、RrfScore 为粗筛融合分；关闭时 Score 即 RRF 分
                var head = item.RrfScore is { } rrf
                    ? $"[精排 {item.Score:F3}] (粗筛 RRF {rrf:F4})"
                    : $"[RRF {item.Score:F4}]";
                WriteLine($"  {head} ({item.Chunk.SourceFile}) {text}", ConsoleColor.DarkGray);
                WriteLine($"      向量 {item.VectorScore?.ToString("F4") ?? "未命中"} · 关键词 {item.KeywordScore?.ToString("F2") ?? "未命中"}",
                    ConsoleColor.DarkGray);
                if (_verbose)
                    WriteLine("  " + new string('-', 40), ConsoleColor.DarkGray);
            }
        }

        private async Task LoadAndIndexAsync()
        {
            WriteLine("正在从 docs/ 加载知识库...", ConsoleColor.DarkGray);
            try
            {
                // Loader 内部是裸打印；预先把前景色调暗，让加载日志自然呈现为“过程输出”
                Console.ForegroundColor = ConsoleColor.DarkGray;
                var documents = _loader.LoadFromDirectory(_docsPath);
                Console.ResetColor();

                if (documents.Count == 0)
                {
                    WriteLine($"[错误] docs/ 目录（{Path.GetFullPath(_docsPath)}）没有可加载的文档，" +
                              "请放入 .md / .txt / .pdf 文件后执行 /reload。", ConsoleColor.Red);
                    return;
                }

                _documentCount = documents.Count;
                var sw = Stopwatch.StartNew();
                var (total, embedded) = await _rag.IndexAsync(documents, (done, embedTotal) =>
                {
                    // 同行刷新进度（\r 回到行首覆盖），只显示真正调用嵌入 API 的新片段（缓存命中的零耗时，不占进度）
                    var previous = Console.ForegroundColor;
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.Write($"\r正在嵌入新片段向量 {done}/{embedTotal}...");
                    Console.ForegroundColor = previous;
                    if (done == embedTotal) Console.WriteLine();
                });
                _chunkCount = total;
                var cached = total - embedded;
                WriteLine(embedded == 0
                    ? $"知识库就绪：{_documentCount} 个文档，{_chunkCount} 个片段（缓存全命中 {cached}，0 次嵌入调用，耗时 {sw.ElapsedMilliseconds / 1000.0:F1}s）。" +
                      "输入问题开始提问，/help 查看命令。\n"
                    : $"知识库就绪：{_documentCount} 个文档，{_chunkCount} 个片段（缓存命中 {cached}，新嵌入 {embedded}，耗时 {sw.ElapsedMilliseconds / 1000.0:F1}s）。" +
                      "输入问题开始提问，/help 查看命令。\n", ConsoleColor.DarkGreen);
            }
            catch (Exception ex)
            {
                WriteLine($"[错误] 加载知识库失败：{ex.Message}", ConsoleColor.Red);
            }
        }

        private async Task HandleCommandAsync(string input)
        {
            switch (input.ToLowerInvariant())
            {
                case "/help":
                    Console.WriteLine(HelpText);
                    break;
                case "/verbose":
                    _verbose = !_verbose;
                    WriteLine($"片段显示模式：{(_verbose ? "完整" : "截断（预览 50 字符）")}", ConsoleColor.DarkGray);
                    break;
                case "/reload":
                    await LoadAndIndexAsync();
                    break;
                case "/stats":
                    PrintStats();
                    break;
                case "/eval":
                    await RunEvalAsync();
                    break;
                case "/rerank":
                    _rag.RerankEnabled = !_rag.RerankEnabled;
                    WriteLine($"精排（rerank）：{(_rag.RerankEnabled ? "开" : "关")}——粗筛不变，仅追加/取消交叉编码器精排",
                        ConsoleColor.DarkGray);
                    break;
                case "/exit":
                case "/quit":
                case "/q":
                    _exitRequested = true;
                    break;
                default:
                    WriteLine($"未知命令：{input}，输入 /help 查看可用命令。", ConsoleColor.Yellow);
                    break;
            }
        }

        private void PrintStats()
        {
            WriteLine($"知识库目录：{Path.GetFullPath(_docsPath)}", ConsoleColor.Gray);
            WriteLine($"文档数：{_documentCount}，片段数：{_chunkCount}", ConsoleColor.Gray);
            WriteLine($"显示模式：{(_verbose ? "完整" : "截断")}", ConsoleColor.Gray);
        }

        /// <summary>
        /// 运行检索质量评估：读 eval/eval-set.json，逐条只检索不生成（不调用 LLM），
        /// 对照期望锚文本输出 HitRate@5 / MRR@5 / Recall@5 与逐用例明细。
        /// </summary>
        private async Task RunEvalAsync()
        {
            var path = Path.Combine("Eval", "eval-set.json");
            if (!File.Exists(path))
            {
                WriteLine($"[错误] 找不到评估集文件：{Path.GetFullPath(path)}", ConsoleColor.Red);
                return;
            }

            WriteLine("开始评估：只执行检索段（嵌入 API 有调用，LLM 零调用）...", ConsoleColor.DarkGray);
            try
            {
                var report = await _evaluator.RunAsync(path);

                foreach (var warning in report.Warnings)
                    WriteLine($"[标注警告] {warning}", ConsoleColor.Red);

                var index = 0;
                foreach (var r in report.Results)
                {
                    index++;
                    if (r.ExpectedCount == 0)
                    {
                        WriteLine($"{index,2}. [库外] {r.Case.Question}（不计入指标）", ConsoleColor.DarkYellow);
                        var files = string.Join("、", r.Retrieved.Select(x => $"({x.Chunk.SourceFile})"));
                        WriteLine($"      Top-5 构成：{files}", ConsoleColor.DarkGray);
                    }
                    else
                    {
                        var mark = r.HitCount == r.ExpectedCount ? "[通过]"
                                 : r.HitCount > 0 ? "[部分]" : "[失败]";
                        var color = r.HitCount == r.ExpectedCount ? ConsoleColor.DarkGreen
                                  : r.HitCount > 0 ? ConsoleColor.Yellow : ConsoleColor.Red;
                        var summary = $"期望 {r.ExpectedCount} · 命中 {r.HitCount}"
                                    + (r.BestRank is { } rk ? $" · 最佳排名 {rk}" : "");
                        WriteLine($"{index,2}. {mark} {r.Case.Question}（{summary}）", color);
                    }

                    if (r.Case.Note is { } note)
                        WriteLine($"      注：{note}", ConsoleColor.DarkGray);

                    foreach (var e in r.Case.Expected)
                    {
                        var hit = !r.MissedAnchors.Contains(e);
                        WriteLine($"      {(hit ? "[命中]" : "[未命中]")} ({e.File}) \"{e.Anchor}\"",
                            hit ? ConsoleColor.DarkGreen : ConsoleColor.DarkGray);
                    }
                }

                WriteLine($"\n-- 汇总（计入 {report.ScoredCount} 条 / {report.TotalExpected} 个期望片段，耗时 {report.ElapsedSeconds:F1}s）--",
                    ConsoleColor.Cyan);
                WriteLine($"HitRate@5  {report.HitCases}/{report.ScoredCount} = {report.HitRateAt5:P1}   至少一个期望片段进入 Top-5", ConsoleColor.Gray);
                WriteLine($"MRR@5      {report.MrrAt5:F3}            期望片段最佳排名倒数的平均", ConsoleColor.Gray);
                WriteLine($"Recall@5   {report.TotalHits}/{report.TotalExpected} = {report.RecallAt5:P1}   总命中 / 总期望（微平均）", ConsoleColor.Gray);
            }
            catch (Exception ex)
            {
                WriteLine($"[出错] 评估失败：{ex.Message}", ConsoleColor.Red);
            }
        }

        private void PrintBanner()
        {
            WriteLine("==================================", ConsoleColor.Cyan);
            WriteLine("       SoftExamRAG 交互式问答", ConsoleColor.Cyan);
            WriteLine("==================================", ConsoleColor.Cyan);
        }

        /// <summary>把不可见字符（BOM、零宽/不间断空格、控制符）转义为 \uXXXX 形式，便于肉眼发现“查询被污染”。</summary>
        private static string Describe(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var c in s)
            {
                var category = char.GetUnicodeCategory(c);
                var escaped = category == System.Globalization.UnicodeCategory.Control
                              || category == System.Globalization.UnicodeCategory.Format
                              || (char.IsWhiteSpace(c) && c != ' ');
                sb.Append(escaped ? $"\\u{(int)c:X4}" : c.ToString());
            }
            return sb.ToString();
        }

        private static string Preview(string content) =>
            content.Length <= PreviewLength ? content : content[..PreviewLength] + "...";

        private static void Write(string text, ConsoleColor color)
        {
            var previous = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.Write(text);
            Console.ForegroundColor = previous;
        }

        private static void WriteLine(string text, ConsoleColor color) => Write(text + Environment.NewLine, color);
    }
}
