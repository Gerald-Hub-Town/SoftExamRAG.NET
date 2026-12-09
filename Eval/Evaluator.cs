using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SoftExamRAG.NET.Models;
using SoftExamRAG.NET.Rag;

namespace SoftExamRAG.NET.Eval
{
    /// <summary>一条期望：来源文件为 file 且正文包含锚文本 anchor 的片段，视为该期望被命中。</summary>
    public sealed record EvalExpected(string File, string Anchor);

    /// <summary>评估用例：问题 + 期望片段列表。expected 为空 = 知识库外用例，不计入指标。</summary>
    public sealed record EvalCase(string Question, List<EvalExpected> Expected, string? Note = null);

    /// <summary>单条用例的评估结果。</summary>
    public sealed record EvalCaseResult(
        EvalCase Case,
        int ExpectedCount,
        int HitCount,
        int? BestRank,
        IReadOnlyList<RetrievedChunk> Retrieved,
        IReadOnlyList<EvalExpected> MissedAnchors);

    /// <summary>整轮评估报告：逐用例结果 + 汇总指标 + 标注健康警告。</summary>
    public sealed record EvalReport(
        IReadOnlyList<EvalCaseResult> Results,
        int ScoredCount,
        int HitCases,
        double HitRateAt5,
        double MrrAt5,
        int TotalExpected,
        int TotalHits,
        double RecallAt5,
        IReadOnlyList<string> Warnings,
        double ElapsedSeconds);

    /// <summary>
    /// 检索质量评估运行器：对评估集逐条执行“只检索不生成”的管道（不调用 LLM），
    /// 对照期望锚文本计算 HitRate@5 / MRR@5 / Recall@5。
    /// 设计要点：
    /// 1. 期望片段用 (来源文件, 锚文本) 定位而非片段序号/哈希——对切分参数变化鲁棒，人可直接读懂；
    /// 2. 标注健康检查：任何锚文本在全库中零匹配即警告，防止无效标注悄悄污染指标；
    /// 3. 与 AskAsync 共用 RetrieveAsync，保证“评估测的”就是“实际在用的”检索路径。
    /// </summary>
    public sealed class Evaluator
    {
        private readonly RagPipeline _rag;

        public Evaluator(RagPipeline rag) => _rag = rag;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        public async Task<EvalReport> RunAsync(string evalSetPath)
        {
            var sw = Stopwatch.StartNew();

            var set = JsonSerializer.Deserialize<EvalSetFile>(
                File.ReadAllText(evalSetPath), JsonOptions)
                ?? throw new InvalidDataException($"评估集文件解析失败：{evalSetPath}");

            // 标注健康检查：锚文本必须真实存在于语料，否则该期望永远无法命中
            var corpus = _rag.Chunks.ToList();
            var warnings = new List<string>();
            foreach (var c in set.Cases)
                foreach (var e in c.Expected)
                    if (!corpus.Any(p => p.SourceFile == e.File
                                      && p.Content.Contains(e.Anchor, StringComparison.Ordinal)))
                        warnings.Add($"锚文本未在语料中找到：({e.File}) 未包含 \"{e.Anchor}\"，该期望永远无法命中，请核对标注");

            var results = new List<EvalCaseResult>();
            foreach (var c in set.Cases)
            {
                var retrieved = await _rag.RetrieveAsync(c.Question);

                var hits = new List<EvalExpected>();
                int? bestRank = null;
                for (int rank = 0; rank < retrieved.Count; rank++)
                {
                    var chunk = retrieved[rank].Chunk;
                    foreach (var e in c.Expected)
                    {
                        if (chunk.SourceFile == e.File
                            && chunk.Content.Contains(e.Anchor, StringComparison.Ordinal)
                            && !hits.Contains(e)) // record 值相等去重：同一片段可能同时命中两个锚
                        {
                            hits.Add(e);
                            bestRank ??= rank + 1; // 按名次顺序扫描，首个命中即最佳排名
                        }
                    }
                }

                results.Add(new EvalCaseResult(
                    c, c.Expected.Count, hits.Count, bestRank, retrieved,
                    c.Expected.Except(hits).ToList()));
            }

            // 汇总指标（expected 为空的库外用例不计入）
            var scored = results.Where(r => r.ExpectedCount > 0).ToList();
            int hitCases = scored.Count(r => r.HitCount > 0);
            int totalExpected = scored.Sum(r => r.ExpectedCount);
            int totalHits = scored.Sum(r => r.HitCount);

            return new EvalReport(
                results, scored.Count, hitCases,
                scored.Count == 0 ? 0 : (double)hitCases / scored.Count,
                scored.Count == 0 ? 0 : scored.Sum(r => r.BestRank is { } rk ? 1.0 / rk : 0) / scored.Count,
                totalExpected, totalHits,
                totalExpected == 0 ? 0 : (double)totalHits / totalExpected,
                warnings, sw.Elapsed.TotalSeconds);
        }

        private sealed record EvalSetFile(string? Description, List<EvalCase> Cases);
    }
}
