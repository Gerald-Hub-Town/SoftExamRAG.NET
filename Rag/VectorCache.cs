using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Rag
{
    /// <summary>缓存文件里的一条记录：内容指纹 + 片段数据 + 嵌入向量。</summary>
    public sealed record CachedEntry(
        [property: JsonPropertyName("hash")] string Hash,
        [property: JsonPropertyName("source")] string Source,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("vector")] float[] Vector);

    /// <summary>
    /// 向量缓存：把“片段 + 嵌入向量”持久化到本地 JSON，避免每次启动重复调用嵌入 API。
    /// 嵌入是确定性函数（同文本 + 同模型 = 同向量），输入没变就不必重算——
    /// 省掉每次启动 30 秒级等待与按 token 计费的重复开销。
    /// 失效检测为条目级指纹（SHA256(来源文件 + 换行 + 正文)）：改一篇笔记只重嵌那几条；
    /// 模型名不匹配时整库作废——旧模型的向量与新查询不可比，这是正确性要求而非优化。
    /// BM25 索引不持久化：纯本地毫秒级重建，持久化收益趋近零。
    /// </summary>
    public static class VectorCache
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            // 单行紧凑写入：向量数组是体积大头，缩进只会让文件更大更难 diff
            WriteIndented = false,
        };

        /// <summary>条目级内容指纹：来源文件名参与哈希——文件改名同样触发重嵌（来源元数据不能错）。</summary>
        public static string ComputeHash(DocumentChunk chunk)
        {
            var bytes = Encoding.UTF8.GetBytes($"{chunk.SourceFile}\n{chunk.Content}");
            return Convert.ToHexString(SHA256.HashData(bytes));
        }

        /// <summary>
        /// 读取缓存。文件不存在、损坏、模型不匹配时返回 null（调用方视为全量重嵌）——
        /// 缓存永远只是加速手段，任何异常都不能阻断正常启动。
        /// </summary>
        public static IReadOnlyList<CachedEntry>? TryLoad(string path, string expectedModel)
        {
            try
            {
                if (!File.Exists(path)) return null;

                var file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path), JsonOptions);
                if (file is null || file.Model != expectedModel) return null; // 换了嵌入模型：旧向量全部作废

                return file.Entries;
            }
            catch
            {
                return null; // 文件损坏 / 版本不兼容：当无缓存处理，不阻断启动
            }
        }

        /// <summary>写回当前库的完整快照（调用方只传本次仍存在的条目，删除/修改的旧条目自然被剔除）。</summary>
        public static void Save(string path, string model, IReadOnlyList<CachedEntry> entries)
        {
            try
            {
                var file = new CacheFile(Version: 1, Model: model, Entries: entries);
                File.WriteAllText(path, JsonSerializer.Serialize(file, JsonOptions));
            }
            catch
            {
                // 写失败不影响本次运行（内存里已有全量索引），下次启动自动重嵌
            }
        }

        private sealed record CacheFile(
            [property: JsonPropertyName("version")] int Version,
            [property: JsonPropertyName("model")] string Model,
            [property: JsonPropertyName("entries")] IReadOnlyList<CachedEntry> Entries);
    }
}
