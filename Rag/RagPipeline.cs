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
        private readonly IChatCompletionService _chat;

        public RagPipeline(EmbeddingService embedding,IChatCompletionService chat)
        {
            _embedding = embedding;
            _chat = chat;
        }

        /// <summary>
        /// 离线阶段：清空旧索引 → 逐文档切分 → 附加来源元数据 → 嵌入 → 入库。返回片段总数。
        /// </summary>
        public async Task<int> IndexAsync(IEnumerable<LoadedDocument> documents)
        {
            _store.Clear();

            int total = 0;
            foreach (var doc in documents)
            {
                var chunks = TextChunker.Chunk(doc.Content);

                foreach (var content in chunks)
                {
                    var vector = await _embedding.GetVectorAsync(content);
                    // SourceFile 只保留文件名，不把本机绝对路径存进向量库
                    _store.Add(new DocumentChunk(content, Path.GetFileName(doc.SourceFile)), vector);
                }

                total += chunks.Count;
            }

            return total;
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
            var queryVector = await _embedding.GetVectorAsync(question);
            var retrieved = _store.Search(queryVector, topK: 5)
                .Select(r => new RetrievedChunk(r.Chunk, r.Score))
                .ToList();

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
    }
}
