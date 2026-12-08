#pragma warning disable SKEXP0010

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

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

            var sampleText = """
质量属性场景（Quality Attribute Scenario）是一种面向特定质量属性的需求，包含6部分：刺激源（生成刺激的实体）、刺激（到达系统时需要考虑的条件）、环境（刺激发生时的系统状态）、制品（系统中受刺激的部分）、响应（刺激到达后采取的行动）、响应度量（对响应进行测量）。这六个要素共同构成一个完整的场景描述，用于精确表达软件系统的质量属性需求。
---
管道-过滤器架构风格中，每个处理步骤封装为一个过滤器，数据在过滤器之间通过管道传递。过滤器彼此独立，不共享状态，只通过输入输出进行交互。这种风格支持过滤器复用、并发执行和逐步精化，但缺点是过滤器之间的数据传输可能带来性能开销，且不适合需要全局状态或交互式处理的场景。
---
分层架构将系统组织为若干层次，每一层只依赖于其下层，不依赖于上层。典型的分层包括表示层、业务逻辑层、数据访问层。分层架构的核心原则是“层间松耦合、层内高内聚”，每一层通过定义良好的接口向上层提供服务。这种风格便于替换和复用某一层的实现，但过多层次可能引入不必要的调用开销。
---
可用性战术分为错误检测、错误恢复和错误预防三类。错误检测包括心跳、异常检测、ping/echo；错误恢复包括冗余、回滚、降级；错误预防包括服务移除、事务、进程监控。质量属性战术是架构师在满足质量属性需求时可选的设计决策集合，它与质量属性场景配合使用：场景描述需求，战术给出满足需求的手段。
---
软件可靠性中，MTBF（平均故障间隔时间）指系统两次相邻故障之间的平均运行时间，MTTR（平均修复时间）指系统从故障发生到恢复正常所需的平均时间。可用性 = MTBF / (MTBF + MTTR)。提高可用性可以从增大MTBF（减少故障发生）或减小MTTR（加快恢复）两个方向入手，前者偏重设计与测试，后者偏重监控与运维。
---
观察者模式定义对象间的一对多依赖关系，当一个对象的状态发生改变时，所有依赖它的对象都会得到通知并自动更新。该模式包含主题（Subject）和观察者（Observer）两个角色，主题维护观察者列表并在状态变化时调用观察者的更新方法。观察者模式适用于事件驱动的场景，但需要注意观察者过多时通知开销和循环依赖问题。
---
第三范式（3NF）要求关系模式中的每个非主属性既不部分依赖于候选键，也不传递依赖于候选键。在满足第二范式的基础上，3NF进一步消除了非主属性对候选键的传递依赖。范式设计的目的是减少数据冗余和更新异常，但过度范式化可能增加连接查询的开销，实际工程中常根据读写比例在范式与反范式之间做权衡。
---
对称加密使用同一密钥进行加密和解密，典型算法包括AES、DES，优点是加解密速度快，适合大量数据的加密传输，但密钥分发是其主要挑战。非对称加密使用公钥加密、私钥解密，典型算法包括RSA、ECC，解决了密钥分发问题，但计算开销较大，通常用于密钥交换和数字签名，而不直接用于大数据量加密。实际系统中常采用混合加密：用非对称加密传递对称密钥，再用对称加密传输数据。
""";

            await rag.IndexAsync(sampleText);

            Console.WriteLine(await rag.AskAsync("质量属性场景包括哪六个部分？"));

            Console.WriteLine(await rag.AskAsync("ATAM 的四个阶段是什么？"));

            Console.ReadKey();
        }
    }
}
