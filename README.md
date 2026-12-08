# SoftExamRAG.NET

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4) ![Semantic%20Kernel](https://img.shields.io/badge/Semantic%20Kernel-1.83-orange) ![License](https://img.shields.io/badge/license-MIT-green)

一个面向 .NET 开发者的**极简但完整**的 RAG（Retrieval-Augmented Generation，检索增强生成）入门项目：以软考系统架构设计师知识库为例，用几百行 C# 代码串起 RAG 的完整链路——语义切分、向量化、Top-K 检索、Prompt 组装与防幻觉生成。

## 项目特性

- **文档加载**：从 `docs/` 目录加载 `.md` / `.txt` / `.pdf` 构建知识库，数据与代码分离；UTF-8 优先 + GBK 兜底的编码策略，单文件失败自动跳过
- **语义切分**：按 `---`、`===`、`***` 等分隔符切分知识点；超长段落滑动窗口二次切分，窗口间保留 overlap 重叠，避免知识点被拦腰切断
- **向量化**：接入智谱 `embedding-3`，基于 `Microsoft.Extensions.AI` 的 `IEmbeddingGenerator` 统一抽象，更换模型只需改注册代码
- **向量检索**：内存向量库 + 余弦相似度，使用 `System.Numerics.Tensors.TensorPrimitives` 做硬件加速
- **防幻觉**：System Prompt 约束模型仅依据检索资料作答，知识库无答案时明确回答“知识库中未找到相关信息”
- **引用溯源**：每个检索片段携带来源文件名，回答依据可追溯
- **安全认证**：API Key 通过 user-secrets / 环境变量注入；智谱 JWT 签名认证（HS256）为手写实现，便于理解认证机制

## RAG 流程架构图

```mermaid
flowchart LR
    subgraph offline ["离线：索引阶段"]
        A["docs/ 目录<br/>(md / txt / pdf)"] --> A2["DocumentLoader<br/>按扩展名分派 Reader<br/>单文件失败跳过并警告"]
        A2 --> B["TextChunker<br/>分隔符切分 + 超长滑窗（overlap）"]
        B --> B2["DocumentChunk<br/>正文 + 来源文件元数据"]
        B2 --> C["EmbeddingService<br/>智谱 embedding-3"]
        C --> D["SimpleVectorStore<br/>内存向量库（chunk + vector）"]
    end
    subgraph online ["在线：问答阶段"]
        Q["用户问题"] --> E["EmbeddingService<br/>问题向量化"]
        E --> F["Top-K 检索<br/>余弦相似度排序"]
        D -.-> F
        F --> G["Prompt 组装<br/>【参考资料】+【问题】<br/>+ 防幻觉约束"]
        G --> H["glm-4-flash<br/>生成回答"]
    end
```

## 项目结构

| 文件 | 职责 |
|---|---|
| `Program.cs` | 入口：从 user-secrets/环境变量读取密钥，注册 Kernel 服务，从 docs/ 加载知识库并演示问答 |
| `DocumentLoader.cs` | 目录扫描 → 按扩展名分派 Reader → 单文件失败跳过并警告 |
| `IDocumentReader.cs` | 读取器接口 + `LoadedDocument` 统一中间表示 |
| `TextFileReader.cs` | `.txt` / `.md` 读取，UTF-8 优先 + GBK 兜底 |
| `PdfFileReader.cs` | `.pdf` 读取（PdfPig），扫描件无文本时视为失败 |
| `DocumentChunk.cs` | 知识片段 record：正文 + 来源文件 |
| `TextChunker.cs` | 语义切分：分隔符切分 + 超长段落滑窗切分（overlap 重叠） |
| `EmbeddingService.cs` | 文本向量化，包装 `IEmbeddingGenerator`（支持单条与批量） |
| `SimpleVectorStore.cs` | 内存向量库：添加片段、余弦相似度 Top-K 检索 |
| `RagPipeline.cs` | RAG 编排：索引（加载→切分→嵌入→入库）与问答（检索→组 Prompt→生成） |
| `ZhipuJwtHandler.cs` | 智谱 API 的 JWT 签名认证（HS256），`DelegatingHandler` 实现 |

## 技术栈

| 组件 | 说明 |
|---|---|
| .NET 8 | 运行时与 SDK |
| Semantic Kernel 1.83 | LLM 编排框架 |
| Microsoft.Extensions.AI | `IChatCompletionService` / `IEmbeddingGenerator` 统一抽象，模型可替换 |
| System.Numerics.Tensors | `TensorPrimitives.CosineSimilarity` 余弦相似度计算 |
| 智谱 GLM | `glm-4-flash`（生成）+ `embedding-3`（向量化），OpenAI 兼容接口 |

## 快速开始

### 1. 前置要求

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [智谱开放平台](https://open.bigmodel.cn) 的 API Key（格式形如 `id.secret`）

### 2. 配置密钥

**不要把 API Key 写进源码或提交到 Git。** 项目已内置 `UserSecretsId`，无需 init，在项目根目录直接执行：

```bash
dotnet user-secrets set "ZhipuApiKey" "你的APIKey"
```

也可使用环境变量（优先级高于 user-secrets，适合 CI 场景）：

```powershell
$env:ZhipuApiKey = "你的APIKey"
```

### 3. 放入知识库文件

把你的笔记放入项目根目录的 `docs/` 文件夹（仓库已内置 3 个示例文件可直接运行）：

```text
docs/
├── soft-exam-notes.md   # Markdown 笔记（UTF-8，知识点用 --- 分隔）
├── architect-gbk.txt    # 记事本 ANSI 保存的 txt（GBK 编码自动兜底）
└── sample-en.pdf        # PDF 文件（扫描件会被警告跳过）
```

支持的格式：`.md` / `.txt` / `.pdf`。往目录里增删文件后重新运行即可更新知识库，无需改动任何代码。

### 4. 运行

```bash
dotnet run
```

### 运行效果

程序会先对内置的 8 条软考知识点建立索引，然后演示两个问题：

```text
===== 检索片段与相似度 =====
[0.7044] 质量属性场景（Quality Attribute Scenario）是一种面向特定质量属性的需求...
===== 检索结束，以下为模型回答 =====
质量属性场景包括以下六个部分：刺激源（生成刺激的实体）、刺激（到达系统时需要考虑
的条件）、环境（刺激发生时的系统状态）、制品（系统中受刺激的部分）、响应（刺激到
达后采取的行动）、响应度量（对响应进行测量）。
```

第二个问题（ATAM 的四个阶段）不在知识库中，模型会明确拒答：

```text
知识库中未找到相关信息。
```

## 安全提醒

- 任何情况下不要把 API Key 提交进 Git。如果 Key 曾出现在代码、聊天记录或截图中，请**立即**到开放平台重置。
- `.gitignore` 已排除 `bin/`、`obj/`、`.vs/` 及本地密钥文件（`*.env`、`secrets.json` 等）。

## Roadmap

- [x] 阶段 2：文档/目录加载器（md/txt/pdf），支持从真实笔记文件建库
- [ ] 阶段 2：混合检索（BM25 + 向量）与重排序（rerank）
- [ ] 阶段 2：小型评估集与检索质量指标（命中率/召回率）
- [ ] 阶段 2：向量持久化，避免每次启动重复嵌入
- [ ] 阶段 3：本地模型支持（Ollama / ONNX）
- [ ] 阶段 3：Function Calling / MCP 接入，向 Agent 演进

欢迎 Star、Issue 与 PR。

## License

[MIT](LICENSE)
