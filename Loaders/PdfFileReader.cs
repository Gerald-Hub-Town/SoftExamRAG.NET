using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SoftExamRAG.NET.Models;
using UglyToad.PdfPig;

namespace SoftExamRAG.NET.Loaders
{
    /// <summary>
    /// PDF 读取器：基于 PdfPig（MIT 许可）逐页提取文本。
    /// PDF 是“版面描述格式”，提取的文本可能乱序/丢空格，属于该格式的固有限制；
    /// 扫描件（整页为图片）提取不到文本，这里视为失败抛异常，由 DocumentLoader 统一警告跳过。
    /// </summary>
    public class PdfFileReader : IDocumentReader
    {
        private static readonly string[] Extensions = { ".pdf" };

        public IReadOnlyList<string> SupportedExtensions => Extensions;

        public LoadedDocument Read(string filePath)
        {
            var text = new StringBuilder();

            using (var document = PdfDocument.Open(filePath))
            {
                foreach (var page in document.GetPages())
                {
                    text.AppendLine(page.Text);
                }
            }

            var content = text.ToString().Trim();
            if (string.IsNullOrWhiteSpace(content))
                throw new InvalidDataException("未从 PDF 中提取到任何文本（可能是扫描件，需 OCR 能力，当前不支持）。");

            return new LoadedDocument(filePath, content);
        }
    }
}
