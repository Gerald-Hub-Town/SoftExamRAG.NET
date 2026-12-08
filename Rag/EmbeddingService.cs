using Microsoft.Extensions.AI;

namespace SoftExamRAG.NET.Rag
{
    /// <summary>
    /// 文本变向量
    /// </summary>
    public class EmbeddingService
    {
        private readonly IEmbeddingGenerator<string, Embedding<float>> _generator;

        public EmbeddingService(IEmbeddingGenerator<string,Embedding<float>> generator)
        {
            _generator = generator;
        }

        public async Task<float[]> GetVectorAsync(string text)
        {
            var embedding = await _generator.GenerateAsync(new[] { text });
            return embedding[0].Vector.ToArray();
        }

        public async Task<List<float[]>> GetVectorsAsync(IEnumerable<string> texts)
        {
            var embeddings = await _generator.GenerateAsync(texts);
            return embeddings.Select(e => e.Vector.ToArray()).ToList();
        }
    }
}
