using Microsoft.SemanticKernel.ChatCompletion;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SoftExamRAG.NET.Loaders;
using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Rag
{
    public class RagPipeline
    {
        private readonly EmbeddingService _embedding;
        private readonly SimpleVectorStore _store = new();
        private readonly Bm25Index _bm25 = new();
        private readonly IChatCompletionService _chat;
        private readonly ZhipuReranker? _reranker;

        /// <summary>精排（rerank）开关：开启时粗筛后追加交叉编码器精排，默认开。</summary>
        public bool RerankEnabled { get; set; } = true;

        /// <summary>最近一次精排失败的降级说明（供 UI 展示）；成功时置回 null。</summary>
        public string? LastRerankError { get; private set; }

        public RagPipeline(EmbeddingService embedding, IChatCompletionService chat, ZhipuReranker? reranker = null)
        {
            _embedding = embedding;
            _chat = chat;
            _reranker = reranker;
        }

        /// <summary>
        /// 离线阶段：清空旧索引 → 逐文档切分 → 附加来源元数据 → 双路入库（向量嵌入 + BM25 分词索引）。
        /// 向量优先从本地缓存复用（条目级内容指纹比对），只有新增/变更的片段才调用嵌入 API——
        /// 启动耗时从“全量 30 秒级”降为“仅增量数秒”，缓存全命中时亚秒级。
        /// onProgress 在每条新嵌入完成后回调（已嵌入数, 待嵌入总数），供 UI 显示进度（缓存命中的不计入）。
        /// 返回 (片段总数, 本次新嵌入数)。
        /// </summary>
        public async Task<(int Total, int Embedded)> IndexAsync(IEnumerable<LoadedDocument> documents, Action<int, int>? onProgress = null)
        {
            _store.Clear();
            _bm25.Clear();

            // 先本地切分并收集全部片段，拿到总数后再统一嵌入，进度条才能显示准确比例
            var allChunks = new List<(DocumentChunk Chunk, string Content)>();
            foreach (var doc in documents)
            {
                foreach (var content in TextChunker.Chunk(doc.Content))
                {
                    // SourceFile 只保留文件名，不把本机绝对路径存进索引
                    allChunks.Add((new DocumentChunk(content, Path.GetFileName(doc.SourceFile)), content));
                }
            }

            // 缓存比对：命中的直接复用向量（0 次 API 调用），未命中的（新增/内容改了/文件改名了）才真正嵌入
            const string CachePath = "vector-cache.json";
            var model = _embedding.ModelName;
            var cachedEntries = VectorCache.TryLoad(CachePath, model);
            var byHash = cachedEntries is { } entries
                ? entries.ToDictionary(e => e.Hash)
                : new Dictionary<string, CachedEntry>();

            var validEntries = new List<CachedEntry>(); // 本次库仍有效的全部条目（写回快照用）
            var pending = new List<int>();              // 需要嵌入的片段下标
            var vectorByIndex = new float[allChunks.Count][];
            for (int i = 0; i < allChunks.Count; i++)
            {
                if (byHash.TryGetValue(VectorCache.ComputeHash(allChunks[i].Chunk), out var hit))
                {
                    vectorByIndex[i] = hit.Vector;
                    validEntries.Add(hit);
                }
                else
                {
                    pending.Add(i);
                }
            }

            int embedded = 0;
            foreach (var i in pending)
            {
                var (chunk, content) = allChunks[i];
                vectorByIndex[i] = await _embedding.GetVectorAsync(content);
                validEntries.Add(new CachedEntry(
                    VectorCache.ComputeHash(chunk), chunk.SourceFile, chunk.Content, vectorByIndex[i]));
                embedded++;
                onProgress?.Invoke(embedded, pending.Count);
            }

            for (int i = 0; i < allChunks.Count; i++)
            {
                var (chunk, _) = allChunks[i];
                _store.Add(chunk, vectorByIndex[i]);
                _bm25.Add(chunk); // 关键词索引：纯本地计算，无 API 调用，不持久化
            }

            // 缓存无变化（全命中且条目数一致）时不写盘，避免每次启动都动文件
            if (embedded > 0 || cachedEntries is null || cachedEntries.Count != validEntries.Count)
                VectorCache.Save(CachePath, model, validEntries);

            return (allChunks.Count, embedded);
        }

        /// <summary>当前已索引的全部片段（评估器的锚文本健康检查用）。</summary>
        public IEnumerable<DocumentChunk> Chunks => _store.Chunks;

        /// <summary>
        /// 只检索不生成：问题向量化 → 双路粗筛 → RRF 融合池 → （可选）精排 → Top-5。
        /// 评估器（Evaluator）直接消费本方法——检索质量评估无需调用 LLM；
        /// AskAsync 也复用本方法，保证“评估测的”与“实际在用的”是同一条检索路径。
        /// </summary>
        public async Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(string question)
        {
            var queryVector = await _embedding.GetVectorAsync(question);

            // 粗筛阶段：向量管语义泛化，BM25 管字面精确；各取 12 条，融合池约 24 条，
            // 给精排留足候选——粗筛看走眼的真相关条目要留在池里，精排才有机会捞回
            var vectorHits = _store.Search(queryVector, topK: 12);
            var keywordHits = _bm25.Search(question, topK: 12);
            var pool = RrfFuse(vectorHits, keywordHits, topK: 24);

            // 精排阶段（可开关）：交叉编码器对“问题 + 候选”逐对充分交互打分，
            // 补救双编码器的分数压缩损耗（如“系统挂了多久能修好”的 MTBF 条目向量分仅约 0.36）。
            // 失败降级：沿用粗筛顺序，精排接口故障不影响整体可用，错误信息供 UI 展示。
            if (RerankEnabled && _reranker != null && pool.Count > 0)
            {
                try
                {
                    var hits = await _reranker.ScoreAsync(
                        question, pool.Select(p => p.Chunk.Content).ToList());

                    LastRerankError = null;
                    return hits
                        .Take(5)
                        .Select(h => new RetrievedChunk(
                            pool[h.Index].Chunk,
                            h.Score,                                   // 精排分成为最终排序分
                            pool[h.Index].VectorScore,
                            pool[h.Index].KeywordScore,
                            pool[h.Index].Score))                      // RrfScore 保留粗筛融合分供对比
                        .ToList();
                }
                catch (Exception ex)
                {
                    LastRerankError = $"精排失败，已降级为粗筛排序：{ex.Message}";
                }
            }

            return pool.Take(5).ToList();
        }

        /// <summary>
        /// 问答：检索 → 组 Prompt → 流式生成。
        /// onRetrieved 在检索完成后回调（UI 可立即展示“思考过程”）；
        /// onDelta 在每段生成增量到达时回调（UI 可实现打字机效果）。
        /// 返回的 RagAnswer 含完整数据，展示细节完全由 UI 层决定。
        /// </summary>
        public async Task<RagAnswer> AskAsync(
            string question,
            Action<IReadOnlyList<RetrievedChunk>>? onRetrieved = null,
            Action<string>? onDelta = null)
        {
            var retrieved = await RetrieveAsync(question);

            onRetrieved?.Invoke(retrieved);

            var context = string.Join("\n---\n", retrieved.Select(r => r.Chunk.Content));

            var history = new ChatHistory();
            history.AddSystemMessage(
            "你是一个严谨的软考知识库助手。仅根据下方【参考资料】回答。" +
            "如果参考资料中没有答案，直接回答“知识库中未找到相关信息”，不要编造。");

            history.AddUserMessage($"""
            【参考资料】
            {context}

            【问题】
            {question}
            """);

            var answer = new StringBuilder();
            await foreach (var delta in _chat.GetStreamingChatMessageContentsAsync(history))
            {
                var text = delta.Content;
                if (string.IsNullOrEmpty(text)) continue;
                answer.Append(text);
                onDelta?.Invoke(text);
            }

            return new RagAnswer(question, retrieved,
                answer.Length > 0 ? answer.ToString() : "（模型未返回内容）");
        }

        /// <summary>
        /// Reciprocal Rank Fusion：两路结果按排名融合，score = Σ 1/(k + rank)。
        /// 只用排名不比分数，天然规避余弦 [0,1] 与 BM25 无上界的尺度不可比问题；
        /// k=60 是论文默认平滑参数，防止单路第一名独大。
        /// 两路都命中的片段得分相加，自然排在只被单路命中的片段之前。
        /// </summary>
        private static List<RetrievedChunk> RrfFuse(
            List<(DocumentChunk Chunk, double Score)> vectorHits,
            List<(DocumentChunk Chunk, double Score)> keywordHits,
            int topK)
        {
            const int K = 60;

            var fused = new Dictionary<DocumentChunk, (double Rrf, double? Vec, double? Kw)>();

            int rank = 1;
            foreach (var (chunk, vecScore) in vectorHits)
            {
                var cur = fused.GetValueOrDefault(chunk);
                fused[chunk] = (cur.Rrf + 1.0 / (K + rank), vecScore, cur.Kw);
                rank++;
            }

            rank = 1;
            foreach (var (chunk, kwScore) in keywordHits)
            {
                var cur = fused.GetValueOrDefault(chunk);
                fused[chunk] = (cur.Rrf + 1.0 / (K + rank), cur.Vec, kwScore);
                rank++;
            }

            return fused
                .OrderByDescending(x => x.Value.Rrf)
                .Take(topK)
                .Select(x => new RetrievedChunk(x.Key, x.Value.Rrf, x.Value.Vec, x.Value.Kw))
                .ToList();
        }
    }
}
