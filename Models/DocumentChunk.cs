namespace SoftExamRAG.NET.Models
{
    /// <summary>
    /// 切分后的知识片段：正文 + 来源文件。
    /// 有了来源元数据，检索结果才能回答“这段话出自哪份文档”，
    /// 也是后续评估（按文档统计命中率）和引用溯源的基础。
    /// </summary>
    /// <param name="Content">片段正文（已切分，未嵌入）</param>
    /// <param name="SourceFile">来源文件名（仅文件名，不含本机路径，避免泄露目录结构）</param>
    public record DocumentChunk(string Content, string SourceFile);
}
