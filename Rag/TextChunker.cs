using System;
using System.Collections.Generic;
using System.Linq;

namespace SoftExamRAG.NET.Rag
{
    /// <summary>
    /// 语义切分器：优先按分隔符把文本切成语义完整的段落（如知识点），
    /// 超长段落再做滑动窗口二次切分，窗口间保留 overlap 重叠，避免知识点被硬切断。
    /// </summary>
    public static class TextChunker
    {
        /// <summary>知识点之间的分隔符，如软考笔记中的 “---”。</summary>
        private static readonly string[] Separators = { "---", "===", "***" };

        /// <summary>
        /// 切分文本：先按分隔符切出语义段落，超过 maxChunkLength 的段落按滑窗切分并保留 overlap 重叠。
        /// </summary>
        /// <param name="text">原始文本</param>
        /// <param name="maxChunkLength">单个片段最大字符数</param>
        /// <param name="overlap">相邻片段之间的重叠字符数，必须小于 maxChunkLength</param>
        public static List<string> Chunk(string text, int maxChunkLength = 300, int overlap = 30)
        {
            if (overlap < 0 || overlap >= maxChunkLength)
                throw new ArgumentException("overlap 必须在 [0, maxChunkLength) 范围内。");

            var chunks = new List<string>();

            var segments = text.Split(Separators,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var segment in segments)
            {
                // 语义段落本身不超长：整段作为一个片段，保证知识点完整
                if (segment.Length <= maxChunkLength)
                {
                    chunks.Add(segment);
                    continue;
                }

                // 超长段落：滑动窗口切分，窗口间保留 overlap 字符的重叠
                for (int i = 0; i < segment.Length; i += maxChunkLength - overlap)
                {
                    // 剩余部分已完全落在上一片段的尾部重叠区里，无需再切
                    if (i > 0 && segment.Length - i <= overlap)
                        break;

                    int length = Math.Min(maxChunkLength, segment.Length - i);
                    chunks.Add(segment.Substring(i, length).Trim());

                    if (i + length >= segment.Length)
                        break;
                }
            }

            return chunks.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        }
    }
}
