using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics.Tensors;
using System.Text;
using System.Threading.Tasks;

namespace SoftExamRAG.NET
{
    public class SimpleVectorStore
    {
        private readonly List<(string Text, float[] Vector)> _items = new();

        public void Add(string text, float[] vector)
        {
            _items.Add((text, vector));
        }

        public List<(string Text, double Score)> Search(float[] queryVector, int topK = 3)
        {
            return _items
                .Select(item => (
                    Text: item.Text,
                    Score : (double)TensorPrimitives.CosineSimilarity(queryVector, item.Vector)))
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .ToList();
        }
    }
}
