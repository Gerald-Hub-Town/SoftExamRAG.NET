using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics.Tensors;
using System.Text;
using System.Threading.Tasks;
using SoftExamRAG.NET.Models;

namespace SoftExamRAG.NET.Rag
{
    public class SimpleVectorStore
    {
        // 存储单元从裸 string 升级为 (DocumentChunk, Vector)，让每个向量都携带来源元数据
        private readonly List<(DocumentChunk Chunk, float[] Vector)> _items = new();

        public void Add(DocumentChunk chunk, float[] vector)
        {
            _items.Add((chunk, vector));
        }

        /// <summary>当前已索引的片段数量。</summary>
        public int Count => _items.Count;

        /// <summary>当前已索引的全部片段（评估器的锚文本健康检查用）。</summary>
        public IEnumerable<DocumentChunk> Chunks => _items.Select(i => i.Chunk);

        /// <summary>清空全部索引（重建索引用）。</summary>
        public void Clear() => _items.Clear();

        public List<(DocumentChunk Chunk, double Score)> Search(float[] queryVector, int topK = 3)
        {
            return _items
                .Select(item => (
                    Chunk: item.Chunk,
                    Score: (double)TensorPrimitives.CosineSimilarity(queryVector, item.Vector)))
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .ToList();
        }
    }
}
