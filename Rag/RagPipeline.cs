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

        public RagPipeline(EmbeddingService embedding,IChatCompletionService chat)
        {
            _embedding = embedding;
            _chat = chat;
        }

        /// <summary>
        /// 离线阶段：清空旧索引 → 逐文档切分 → 附加来源元数据 → 双路入库（向量嵌入 + BM25 分词索引）。返回片段总数。
        /// onProgress 在每条嵌入完成后回调（已处理数, 总数），供 UI 显示进度。
        /// </summary>
        public async Task<int> IndexAsync(IEnumerable<LoadedDocument> documents, Action<int, int>? onProgress = null)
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

            int total = allChunks.Count;
            for (int i = 0; i < total; i++)
            {
                var (chunk, content) = allChunks[i];

                var vector = await _embedding.GetVectorAsync(content);
                _store.Add(chunk, vector);

                _bm25.Add(chunk); // 关键词索引：纯本地计算，无 API 调用

                onProgress?.Invoke(i + 1, total);
            }

            return total;
        }

        /// <summary>当前已索引的全部片段（评估器的锚文本健康检查用）。</summary>
        public IEnumerable<DocumentChunk> Chunks => _store.Chunks;

        /// <summary>
        /// 只检索不生成：问题向量化 → 双路检索 → RRF 融合。
        /// 评估器（Evaluator）直接消费本方法——检索质量评估无需调用 LLM；
        /// AskAsync 也复用本方法，保证“评估测的”与“实际在用的”是同一条检索路径。
        /// </summary>
        public async Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(string question)
        {
            var queryVector = await _embedding.GetVectorAsync(question);

            // 双路检索：向量管语义泛化，BM25 管字面精确；各取深一点（8）给融合留材料
            var vectorHits = _store.Search(queryVector, topK: 8);
            var keywordHits = _bm25.Search(question, topK: 8);
            return RrfFuse(vectorHits, keywordHits, topK: 5);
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
