#pragma warning disable SKEXP0010

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using SoftExamRAG.NET.Loaders;
using SoftExamRAG.NET.Rag;
using SoftExamRAG.NET.Security;

namespace SoftExamRAG.NET
{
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

            var embeddingGenerator = kernel.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
            var chatService = kernel.GetRequiredService<IChatCompletionService>();

            var embeddingService = new EmbeddingService(embeddingGenerator);
            var rag = new RagPipeline(embeddingService, chatService);

            // 知识库从 docs 目录加载（数据与代码分离）：支持 .md / .txt / .pdf
            var loader = new DocumentLoader(new TextFileReader(), new PdfFileReader());
            var documents = loader.LoadFromDirectory("docs");

            if (documents.Count == 0)
            {
                throw new InvalidOperationException(
                    $"知识库目录（{Path.GetFullPath("docs")}）中没有加载到任何文档，" +
                    "请放入 .md / .txt / .pdf 文件后重试。");
            }

            await rag.IndexAsync(documents);

            Console.WriteLine(await rag.AskAsync("质量属性场景包括哪六个部分？"));

            Console.WriteLine(await rag.AskAsync("ATAM 的四个阶段是什么？"));

            Console.ReadKey();
        }
    }
}
