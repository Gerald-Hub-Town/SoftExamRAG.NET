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
