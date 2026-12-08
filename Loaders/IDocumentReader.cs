using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Loaders
{
    /// <summary>
    /// 文档读取器接口：把某种格式的文件转换为统一的中间表示 LoadedDocument。
    /// 按格式拆分 Reader，新增格式只需新增实现类并在 DocumentLoader 注册，无需改动现有代码。
    /// </summary>
    public interface IDocumentReader
    {
        /// <summary>本读取器支持的文件扩展名（小写、含点，如 ".txt"）。</summary>
        IReadOnlyList<string> SupportedExtensions { get; }

        /// <summary>
        /// 读取文件并返回统一中间表示。
        /// 读取失败（文件损坏、编码异常、无可提取文本等）直接抛异常，由 DocumentLoader 统一容错。
        /// </summary>
        LoadedDocument Read(string filePath);
    }
}
