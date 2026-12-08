using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Loaders
{
    /// <summary>
    /// 文档加载器：扫描目录 → 按扩展名分派给对应 Reader → 统一容错。
    /// 支持的格式白名单由注册的 Readers 自动汇总：新增格式 = 新写一个 Reader 并注册，本类零修改。
    /// </summary>
    public class DocumentLoader
    {
        private readonly List<IDocumentReader> _readers;

        public DocumentLoader(params IDocumentReader[] readers)
        {
            _readers = readers.ToList();
        }

        /// <summary>所有已注册 Reader 支持的扩展名并集（小写、含点）。</summary>
        public IReadOnlyList<string> SupportedExtensions =>
            _readers.SelectMany(r => r.SupportedExtensions).Distinct().ToList();

        /// <summary>
        /// 递归加载目录下所有受支持格式的文件。
        /// 容错策略（阶段 2.1 决策）：单个文件失败 → 控制台警告 → 跳过，不中断整体构建。
        /// </summary>
        public List<LoadedDocument> LoadFromDirectory(string directory)
        {
            if (!Directory.Exists(directory))
                throw new DirectoryNotFoundException($"知识库目录不存在：{Path.GetFullPath(directory)}");

            var documents = new List<LoadedDocument>();
            var supported = SupportedExtensions.ToHashSet();

            foreach (var path in Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (!supported.Contains(ext))
                    continue; // 白名单外的格式（如图片、草稿）静默跳过

                var reader = _readers.First(r => r.SupportedExtensions.Contains(ext));
                try
                {
                    var doc = reader.Read(path);
                    documents.Add(doc);
                    Console.WriteLine($"[加载成功] {Path.GetFileName(path)}（{doc.Content.Length} 字符）");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[警告] 跳过 {Path.GetFileName(path)}：{ex.Message}");
                }
            }

            return documents;
        }
    }
}
