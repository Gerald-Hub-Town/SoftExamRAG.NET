using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Loaders
{
    /// <summary>
    /// 纯文本读取器（.txt / .md）。
    /// 编码策略：先按严格模式 UTF-8 解码（非法字节序列会抛异常），
    /// 失败则回退 GBK——覆盖中文 Windows 记事本以 ANSI（代码页 936）保存的常见情况。
    /// </summary>
    public class TextFileReader : IDocumentReader
    {
        private static readonly string[] Extensions = { ".txt", ".md" };

        public IReadOnlyList<string> SupportedExtensions => Extensions;

        public LoadedDocument Read(string filePath)
        {
            // 先读原始字节再手动解码：ReadAllText 只能给定一种编码，无法“先试一种失败换另一种”
            byte[] bytes = File.ReadAllBytes(filePath);

            string content = TryDecodeUtf8Strict(bytes) ?? DecodeGbk(bytes);

            // 去掉 UTF-8 BOM 字符（若存在），避免它混进第一个 chunk 影响嵌入
            content = content.TrimStart('\uFEFF');

            if (string.IsNullOrWhiteSpace(content))
                throw new InvalidDataException("文件内容为空。");

            return new LoadedDocument(filePath, content);
        }

        /// <summary>
        /// 严格 UTF-8 解码：throwOnInvalidBytes = true 时，GBK 字节流几乎必然触发解码失败，
        /// 这是最可靠的编码判定信号（GBK 的双字节组合极少能同时通过 UTF-8 校验）。
        /// </summary>
        private static string? TryDecodeUtf8Strict(byte[] bytes)
        {
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                return strictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        /// <summary>
        /// GBK 解码。注意：.NET Core / .NET 5+ 默认不再内置 936 等代码页编码，
        /// 必须注册 CodePagesEncodingProvider（需引用 System.Text.Encoding.CodePages 包）才能使用。
        /// </summary>
        private static string DecodeGbk(byte[] bytes)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(936).GetString(bytes);
        }
    }
}
