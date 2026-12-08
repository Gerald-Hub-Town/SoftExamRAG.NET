namespace SoftExamRAG.NET.Models
{
    /// <summary>
    /// 一条检索命中：知识片段 + 与查询向量的余弦相似度得分。
    /// </summary>
    /// <param name="Chunk">命中的知识片段（含来源文件）</param>
    /// <param name="Score">余弦相似度，越大越相关</param>
    public record RetrievedChunk(DocumentChunk Chunk, double Score);
}
