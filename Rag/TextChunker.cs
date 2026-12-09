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
        /// 片段最小长度阈值：低于它的片段直接丢弃。
        /// 动机：分隔符会把文件头部声明行、页眉页脚之类切出 3~10 字的碎片，
        /// 这类碎片嵌入后缺乏语义锚点，与任何查询都有 0.4~0.55 的中庸余弦相似度（“幽灵向量”），
        /// 在大体量知识库中会霸占向量路检索前排，把真相关条目挤出窗口
        /// （评估用例“系统挂了多久能修好”由此失败，见 Eval/eval-set.json）。
        /// 阈值 15 覆盖实测碎片（“分隔。”3 字、“知识点之间用”6 字），
        /// 不伤及最短的合法知识点（本库最短条目 100+ 字）；滑窗子片段长度 ≥ maxChunkLength - overlap，天然高于阈值。
        /// </summary>
        private const int MinChunkLength = 15;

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
                // 超短片段（声明行碎屑、页眉页脚之类）直接丢弃：防止幽灵向量挤占检索窗口
                if (segment.Length < MinChunkLength)
                    continue;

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
