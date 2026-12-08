using System;
using System.Collections.Generic;
using System.Linq;
using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Rag
{
    /// <summary>
    /// 自研内存版 BM25 关键词检索索引（与 SimpleVectorStore 并列，构成混合检索的两路）。
    ///
    /// 分词策略：中文按字符 bigram（两字滑窗），ASCII 连续字母/数字按整词切分——
    /// 零依赖，对小规模中文知识库足够；将来升级真分词器只需替换 Tokenize。
    ///
    /// BM25 打分 = Σ IDF(q) · tf·(k1+1) / (tf + k1·(1-b+b·|D|/avgdl))
    ///   - tf：查询词在文档中的出现次数，带饱和（k1 控制边际递减，防长文档刷分）
    ///   - b ：长度归一化强度（长文档同样的词频含金量更低）
    ///   - IDF：查询词越稀有（越少文档包含），命中价值越高
    /// k1/b 取业界最常用的默认值（Lucene 同款）。
    /// </summary>
    public class Bm25Index
    {
        private const double K1 = 1.2;
        private const double B = 0.75;

        private readonly List<(DocumentChunk Chunk, Dictionary<string, int> TermFreq)> _docs = new();
        private readonly Dictionary<string, int> _docFreq = new(); // 词 → 包含它的文档数

        /// <summary>清空索引。</summary>
        public void Clear()
        {
            _docs.Clear();
            _docFreq.Clear();
        }

        /// <summary>把一个片段加入索引：分词 → 统计词频 → 累计文档频率。纯本地计算，无 API 调用。</summary>
        public void Add(DocumentChunk chunk)
        {
            var tokens = Tokenize(chunk.Content);
            var termFreq = tokens.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());

            _docs.Add((chunk, termFreq));
            foreach (var term in termFreq.Keys)
            {
                _docFreq[term] = _docFreq.GetValueOrDefault(term) + 1;
            }
        }

        /// <summary>BM25 检索：返回得分大于 0 的 Top-K（按分数降序）。零命中的词不贡献分数，全零命中返回空。</summary>
        public List<(DocumentChunk Chunk, double Score)> Search(string query, int topK = 5)
        {
            var queryTerms = Tokenize(query).Distinct().ToList();
            if (_docs.Count == 0 || queryTerms.Count == 0)
            {
                return new List<(DocumentChunk, double)>();
            }

            double avgLen = _docs.Average(d => d.TermFreq.Values.Sum());

            var scored = new List<(DocumentChunk Chunk, double Score)>();
            foreach (var (chunk, termFreq) in _docs)
            {
                double docLen = termFreq.Values.Sum();
                double score = 0;

                foreach (var term in queryTerms)
                {
                    if (!termFreq.TryGetValue(term, out int tf)) continue;

                    int n = _docFreq[term]; // 包含该词的文档数
                    // Lucene 同款 IDF 变体：保证恒为正
                    double idf = Math.Log(1 + (_docs.Count - n + 0.5) / (n + 0.5));

                    score += idf * tf * (K1 + 1)
                             / (tf + K1 * (1 - B + B * docLen / avgLen));
                }

                if (score > 0)
                {
                    scored.Add((chunk, score));
                }
            }

            return scored.OrderByDescending(s => s.Score).Take(topK).ToList();
        }

        /// <summary>
        /// 分词：ASCII 连续字母/数字作为一个整词（如 MTBF、3NF、Quality）；
        /// 中文等非 ASCII 文字按相邻两字滑窗成 bigram（如“观察者”→ 观察、察者）；
        /// 孤立单字按单字收录；标点、空白、符号跳过。
        /// </summary>
        internal static List<string> Tokenize(string text)
        {
            var tokens = new List<string>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];

                if (char.IsAsciiLetterOrDigit(c))
                {
                    int start = i;
                    while (i < text.Length && char.IsAsciiLetterOrDigit(text[i])) i++;
                    // ASCII 词统一转小写：让 “MTBF” 与查询 “mtbf” 能互相命中（大小写归一化是 BM25 标准环节）
                    tokens.Add(text[start..i].ToLowerInvariant());
                }
                else if (char.IsLetter(c)) // 中文等非 ASCII 文字
                {
                    int start = i;
                    while (i < text.Length && char.IsLetter(text[i]) && text[i] > 127) i++;
                    var run = text[start..i];

                    for (int j = 0; j + 1 < run.Length; j++)
                    {
                        tokens.Add(run.Substring(j, 2)); // 两字滑窗
                    }
                    if (run.Length == 1)
                    {
                        tokens.Add(run); // 孤立单字保底
                    }
                }
                else
                {
                    i++; // 跳过空白、标点、符号
                }
            }
            return tokens;
        }
    }
}
