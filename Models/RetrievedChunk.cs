namespace SoftExamRAG.NET.Models
{
    /// <summary>
    /// 一条检索命中：知识片段 + 融合得分与两路原始分。
    /// Score 是 RRF 融合分（排序依据）；VectorScore / KeywordScore 是两路的原始分（null = 该路未命中）。
    /// </summary>
    /// <param name="Chunk">命中的知识片段（含来源文件）</param>
    /// <param name="Score">RRF 融合分，越大越相关</param>
    /// <param name="VectorScore">向量路原始余弦相似度；该路未命中时为 null</param>
    /// <param name="KeywordScore">BM25 关键词路原始分；该路未命中时为 null</param>
    public record RetrievedChunk(
        DocumentChunk Chunk,
        double Score,
        double? VectorScore = null,
        double? KeywordScore = null);
}
