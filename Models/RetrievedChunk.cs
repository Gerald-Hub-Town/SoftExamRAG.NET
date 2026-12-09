namespace SoftExamRAG.NET.Models
{
    /// <summary>
    /// 一条检索命中：知识片段 + 最终排序分与各路原始分。
    /// Score 是最终排序依据：精排关闭时为 RRF 融合分；精排开启时为 rerank 相关性分（此时 RrfScore 保留粗筛融合分供对比）。
    /// </summary>
    /// <param name="Chunk">命中的知识片段（含来源文件）</param>
    /// <param name="Score">最终排序分（RRF 或精排分），越大越相关</param>
    /// <param name="VectorScore">向量路原始余弦相似度；该路未命中时为 null</param>
    /// <param name="KeywordScore">BM25 关键词路原始分；该路未命中时为 null</param>
    /// <param name="RrfScore">粗筛 RRF 融合分；仅精排开启时有值（null = 未经过精排）</param>
    public record RetrievedChunk(
        DocumentChunk Chunk,
        double Score,
        double? VectorScore = null,
        double? KeywordScore = null,
        double? RrfScore = null);
}
