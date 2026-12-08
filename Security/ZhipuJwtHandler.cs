using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace SoftExamRAG.NET.Security
{
    public class ZhipuJwtHandler : DelegatingHandler
    {
        private readonly string _apiKey;

        public ZhipuJwtHandler(string apiKey) : base(new HttpClientHandler())
        {
            _apiKey = apiKey;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var parts = _apiKey.Split('.');
            if (parts.Length != 2)
                throw new InvalidOperationException("智谱 API Key 格式应为 <id>.<secret>");

            var id = parts[0];
            var secret = parts[1];
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var exp = now + 3_600_000; // 1 小时有效期

            var header = Base64UrlEncode(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new { alg = "HS256", sign_type = "SIGN" })));

            var payload = Base64UrlEncode(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new { api_key = id, exp, timestamp = now })));

            var signingInput = $"{header}.{payload}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var signature = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput)));

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", $"{signingInput}.{signature}");

            return await base.SendAsync(request, cancellationToken);
        }

        private static string Base64UrlEncode(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
