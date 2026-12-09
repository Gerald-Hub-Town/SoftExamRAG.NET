using Microsoft.Extensions.AI;

namespace SoftExamRAG.NET.Rag
{
    /// <summary>
    /// 文本变向量
    /// </summary>
    public class EmbeddingService
    {
        private readonly IEmbeddingGenerator<string, Embedding<float>> _generator;
        private readonly string _modelName;

        public EmbeddingService(IEmbeddingGenerator<string,Embedding<float>> generator, string modelName)
        {
            _generator = generator;
            _modelName = modelName;
        }

        /// <summary>嵌入模型名（写进向量缓存：换模型时旧向量整库作废，防止语义错配）。</summary>
        public string ModelName => _modelName;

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
