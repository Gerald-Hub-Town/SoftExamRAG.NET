namespace SoftExamRAG.NET.Models
{
    /// <summary>
    /// 一次问答的完整产出：用户问题、检索片段、模型回答。
    /// 管道只负责产出它；怎么展示（颜色、截断、前缀）完全由 UI 层决定——
    /// 将来换 Web 界面时，同一个管道直接复用这个结构。
    /// </summary>
    /// <param name="Question">用户的问题</param>
    /// <param name="Retrieved">检索命中片段（按相似度降序）</param>
    /// <param name="Answer">模型最终回答全文</param>
    public record RagAnswer(
        string Question,
        IReadOnlyList<RetrievedChunk> Retrieved,
        string Answer);
}
