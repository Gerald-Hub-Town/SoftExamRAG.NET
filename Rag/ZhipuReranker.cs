using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace SoftExamRAG.NET.Rag
{
    /// <summary>一条精排结果：候选在原列表中的下标 + 相关性分（归一化 [0,1]，越大越相关）。</summary>
    public sealed record RerankHit(int Index, double Score);

    /// <summary>
    /// 智谱 rerank 接口封装（POST /paas/v4/rerank，模型 rerank）。
    /// 交叉编码器（cross-encoder）架构：把“查询 + 候选文本”拼在一起送进模型，
    /// 词与词充分交互后输出相关性分——判断力远高于各自独立编码再比向量的
    /// 双编码器（bi-encoder / 余弦相似度），但每个候选都要跑一次推理，
    /// 因此只用于对粗筛后的少量候选做精排（全库精排不可行）。
    /// 复用组合根注入的 HttpClient：JWT 认证由 ZhipuJwtHandler 自动附加，零额外认证代码。
    /// </summary>
    public sealed class ZhipuReranker
    {
        private readonly HttpClient _http;

        public ZhipuReranker(HttpClient httpClient) => _http = httpClient;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>
        /// 对候选文本批量打分，返回按相关性降序的 (下标, 分数) 列表。
        /// 一次 API 调用完成全部候选打分；接口失败时抛出异常，由调用方决定降级策略。
        /// </summary>
        public async Task<IReadOnlyList<RerankHit>> ScoreAsync(string query, IReadOnlyList<string> documents)
        {
            var body = new { model = "rerank", query, documents };
            using var response = await _http.PostAsJsonAsync("rerank", body);
            response.EnsureSuccessStatusCode();

            var payload = await response.Content.ReadFromJsonAsync<RerankResponse>(JsonOptions)
                ?? throw new InvalidOperationException("rerank 响应解析失败");

            return payload.Results
                .Select(r => new RerankHit(r.Index, r.RelevanceScore))
                .OrderByDescending(h => h.Score)
                .ToList();
        }

        private sealed record RerankResponse(
            [property: JsonPropertyName("results")] IReadOnlyList<RerankResult> Results);

        private sealed record RerankResult(
            [property: JsonPropertyName("index")] int Index,
            [property: JsonPropertyName("relevance_score")] double RelevanceScore,
            [property: JsonPropertyName("document")] string? Document);
    }
}
