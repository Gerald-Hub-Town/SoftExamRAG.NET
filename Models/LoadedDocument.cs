namespace SoftExamRAG.NET.Models
{
    /// <summary>
    /// 加载后的文档统一中间表示：来源文件 + 提取出的纯文本。
    /// 上游（各 Reader）负责把不同格式归一化成它，下游（切分、嵌入）只认它。
    /// </summary>
    /// <param name="SourceFile">来源文件完整路径（仅加载期使用，入库前会转为文件名）</param>
    /// <param name="Content">提取出的纯文本内容</param>
    public record LoadedDocument(string SourceFile, string Content);
}
