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

        // 离线阶段：加载文档 → 切分 → 附加来源元数据 → 嵌入 → 入库
        public async Task IndexAsync(IEnumerable<LoadedDocument> documents)
        {
            foreach (var doc in documents)
            {
                var chunks = TextChunker.Chunk(doc.Content);

                foreach (var content in chunks)
                {
                    var vector = await _embedding.GetVectorAsync(content);
                    // SourceFile 只保留文件名，不把本机绝对路径存进向量库
                    _store.Add(new DocumentChunk(content, Path.GetFileName(doc.SourceFile)), vector);
                }

                Console.WriteLine($"[索引完成] {Path.GetFileName(doc.SourceFile)}：{chunks.Count} 个片段");
            }
        }

        public async Task<string> AskAsync(string question)
        {
            var queryVector = await _embedding.GetVectorAsync(question);
            var retrieved = _store.Search(queryVector, topK: 5);

            // ===== 验证用：打印到达模型之前的检索结果 =====
            Console.WriteLine("===== 检索片段与相似度 =====");
            foreach (var (chunk, score) in retrieved)
            {
                Console.WriteLine($"[{score:F4}] ({chunk.SourceFile}) {chunk.Content[..Math.Min(60, chunk.Content.Length)]}...");
                Console.WriteLine("----------------");
            }
            Console.WriteLine("===== 检索结束，以下为模型回答 =====");
            // =============================================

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

            var response = await _chat.GetChatMessageContentAsync(history);
            return response.Content ?? "（模型未返回内容）";
        }
    }
}
