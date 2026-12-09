#pragma warning disable SKEXP0010

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using SoftExamRAG.NET.Loaders;
using SoftExamRAG.NET.Rag;
using SoftExamRAG.NET.Security;
using SoftExamRAG.NET.Ui;

namespace SoftExamRAG.NET
{
    /// <summary>
    /// 组合根（Composition Root）：只负责读取密钥、组装 Kernel 与各组件，
    /// 然后把控制权交给交互界面。所有业务逻辑都在 Rag / Loaders / Ui 各层中。
    /// </summary>
    internal class Program
    {
        static async Task Main(string[] args)
        {
            // 密钥从环境变量 / user-secrets 读取，禁止硬编码进源码（防止开源时泄露）
            var config = new ConfigurationBuilder()
                .AddEnvironmentVariables()
                .AddUserSecrets<Program>()
                .Build();

            var apiKey = config["ZhipuApiKey"]
                ?? throw new InvalidOperationException(
                    "未找到智谱 API Key。请先执行：dotnet user-secrets set \"ZhipuApiKey\" \"<你的Key>\"，" +
                    "或设置环境变量 ZhipuApiKey 后重试。");

            var endpoint = new Uri("https://open.bigmodel.cn/api/paas/v4/");
            var httpClient = new HttpClient(new ZhipuJwtHandler(apiKey))
            {
                BaseAddress = endpoint
            };

            var builder = Kernel.CreateBuilder();

            // Chat：智谱 glm-4-flash
            builder.AddOpenAIChatCompletion(
                modelId: "glm-4-flash",
                apiKey: apiKey,
                endpoint: endpoint);

            // Embedding：智谱 embedding-3
            builder.AddOpenAIEmbeddingGenerator(
                modelId: "embedding-3",
                apiKey: apiKey,
                httpClient: httpClient);

            var kernel = builder.Build();

            var embeddingService = new EmbeddingService(
                kernel.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
                "embedding-3"); // 模型名同时写进向量缓存，换模型时缓存自动作废
            var chatService = kernel.GetRequiredService<IChatCompletionService>();

            var rag = new RagPipeline(embeddingService, chatService, new ZhipuReranker(httpClient));
            var loader = new DocumentLoader(new TextFileReader(), new PdfFileReader());

            // 组装完成，交给交互界面驱动
            await new ConsoleChat(rag, loader, "docs").RunAsync();
        }
    }
}
