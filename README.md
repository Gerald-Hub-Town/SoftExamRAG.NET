# SoftExamRAG.NET

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4) ![Semantic%20Kernel](https://img.shields.io/badge/Semantic%20Kernel-1.83-orange) ![License](https://img.shields.io/badge/license-MIT-green)

一个面向 .NET 开发者的**极简但完整**的 RAG（Retrieval-Augmented Generation，检索增强生成）入门项目：以软考系统架构设计师知识库为例，用几百行 C# 代码串起 RAG 的完整链路——语义切分、向量化、Top-K 检索、Prompt 组装与防幻觉生成。

## 项目特性

- **交互式控制台**：REPL 聊天循环、流式打字机输出、斜杠命令（/help /verbose /reload /stats /exit）、过程暗色 / 答案亮色的分层着色，长片段默认截断可展开
- **文档加载**：从 `docs/` 目录加载 `.md` / `.txt` / `.pdf` 构建知识库，数据与代码分离；UTF-8 优先 + GBK 兜底的编码策略，单文件失败自动跳过
- **语义切分**：按 `---`、`===`、`***` 等分隔符切分知识点；超长段落滑动窗口二次切分，窗口间保留 overlap 重叠，避免知识点被拦腰切断
- **向量化**：接入智谱 `embedding-3`，基于 `Microsoft.Extensions.AI` 的 `IEmbeddingGenerator` 统一抽象，更换模型只需改注册代码
- **混合检索**：向量（语义泛化）+ BM25（字面精确）双路检索，RRF 排名融合互补短板；BM25 为自研内存版，中文按字符 bigram 分词、ASCII 按整词切分，零额外依赖
- **向量检索**：内存向量库 + 余弦相似度，使用 `System.Numerics.Tensors.TensorPrimitives` 做硬件加速
- **重排序精排**：智谱 rerank 交叉编码器对粗筛候选池精排，补救双编码器的分数压缩损耗（低分真相关条目被捞回前排）；`/rerank` 随时开关做 A/B 对比，接口故障自动降级为粗筛排序
- **向量持久化**：条目级内容指纹（SHA256）增量缓存到本地 `vector-cache.json`——重启缓存全命中时亚秒级、0 次嵌入调用，改一篇笔记只重嵌该文件片段；缓存记录嵌入模型名，换模型整库自动作废；文件损坏/缺失安全降级为全量重嵌，绝不阻断启动
- **防幻觉**：System Prompt 约束模型仅依据检索资料作答，知识库无答案时明确回答“知识库中未找到相关信息”
- **检索评估**：`/eval` 一键评估检索质量（HitRate@5 / MRR@5 / Recall@5），只检索不生成、LLM 零调用；评估集用“来源文件 + 锚文本”标注期望片段，对切分变化鲁棒，并内置标注健康检查；任何检索改动（换模型、调参数、加 rerank）都能跑一次评估看涨没涨
- **引用溯源**：每个检索片段携带来源文件名，回答依据可追溯
- **安全认证**：API Key 通过 user-secrets / 环境变量注入；智谱 JWT 签名认证（HS256）为手写实现，便于理解认证机制

## 概念笔记

刚开始接触 RAG？推荐先读 [notes/rag-fundamentals.md](notes/rag-fundamentals.md)——本项目开发过程中沉淀的概念笔记：什么是 RAG、双路检索为什么互补、chunk size 从哪来、为什么 RAG 属于 AI，以及 AI 应用工程落地中程序员抓得到的与抓不到的。

## RAG 流程架构图

```mermaid
flowchart LR
    subgraph offline ["离线：索引阶段"]
        A["docs/ 目录<br/>(md / txt / pdf)"] --> A2["DocumentLoader<br/>按扩展名分派 Reader<br/>单文件失败跳过并警告"]
        A2 --> B["TextChunker<br/>分隔符切分 + 超长滑窗（overlap）"]
        B --> B2["DocumentChunk<br/>正文 + 来源文件元数据"]
        B2 --> C["EmbeddingService<br/>智谱 embedding-3"]
        C --> D["SimpleVectorStore<br/>内存向量库"]
        B2 --> D2["Bm25Index<br/>bigram 分词 + 词频统计"]
    end
    subgraph online ["在线：问答阶段"]
        Q["用户问题"] --> E["EmbeddingService<br/>问题向量化"]
        Q --> K["Bm25Index.Search<br/>关键词打分"]
        E --> F["SimpleVectorStore.Search<br/>余弦相似度"]
        D -.-> F
        D2 -.-> K
        F --> R["RRF 融合<br/>score = Σ 1/(60+rank)<br/>粗筛池 Top-24"]
        K --> R
        R --> R2["ZhipuReranker<br/>交叉编码器精排<br/>候选逐对打分 → Top-5"]
        R2 --> G["Prompt 组装<br/>【参考资料】+【问题】<br/>+ 防幻觉约束"]
        G --> H["glm-4-flash<br/>流式生成回答"]
    end
```

## 项目结构

| 路径 | 职责 |
|---|---|
| `Program.cs` | 组合根：读取密钥、组装 Kernel 与各组件，启动交互界面 |
| `Ui/ConsoleChat.cs` | 交互式聊天界面：REPL 循环、斜杠命令、分层着色、流式渲染 |
| `Loaders/DocumentLoader.cs` | 目录扫描 → 按扩展名分派 Reader → 单文件失败跳过并警告 |
| `Loaders/IDocumentReader.cs` | 读取器接口（统一中间表示 `LoadedDocument` 在 Models/） |
| `Loaders/TextFileReader.cs` | `.txt` / `.md` 读取，UTF-8 优先 + GBK 兜底 |
| `Loaders/PdfFileReader.cs` | `.pdf` 读取（PdfPig），扫描件无文本时视为失败 |
| `Models/` | 数据 record：DocumentChunk（片段+来源）、LoadedDocument、RetrievedChunk、RagAnswer |
| `Rag/TextChunker.cs` | 语义切分：分隔符切分 + 超长段落滑窗切分（overlap 重叠） |
| `Rag/EmbeddingService.cs` | 文本向量化，包装 `IEmbeddingGenerator`（支持单条与批量） |
| `Rag/SimpleVectorStore.cs` | 内存向量库：添加片段、余弦相似度 Top-K 检索、支持重建 |
| `Rag/Bm25Index.cs` | 自研 BM25 关键词索引：bigram 分词、IDF/词频/长度归一化打分，零依赖 |
| `Rag/ZhipuReranker.cs` | 智谱 rerank 接口封装：交叉编码器对“查询 + 候选”批量打分，复用 JWT 认证，零额外认证代码 |
| `Rag/VectorCache.cs` | 向量缓存：条目级指纹增量复用、嵌入模型名校验（换模型整库作废）、损坏/缺失安全降级为全量重嵌 |
| `Rag/RagPipeline.cs` | RAG 管道：双路索引、粗筛（RRF 融合池）→ 可选精排 → Top-5，流式问答产出结构化 `RagAnswer`；`RetrieveAsync` 为评估器与问答共用的唯一检索路径，精排失败自动降级粗筛 |
| `Eval/Evaluator.cs` | 检索质量评估器：只检索不生成（LLM 零调用），HitRate@5 / MRR@5 / Recall@5 汇总 + 锚文本标注健康检查 |
| `Eval/eval-set.json` | 评估集：13 条用例，覆盖双源命中、滑窗切片、语义改写、基线失败、库外拒答等场景 |
| `docs/` | 知识库目录（**会被程序加载索引**：md / txt / pdf） |
| `notes/` | 概念笔记目录（**不会被索引**，写给读者：RAG 认知与转型笔记） |
| `Security/ZhipuJwtHandler.cs` | 智谱 API 的 JWT 签名认证（HS256），`DelegatingHandler` 实现 |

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
├── soft-exam-notes.md        # Markdown 笔记（UTF-8，知识点用 --- 分隔）
├── architect-gbk.txt         # 记事本 ANSI 保存的 txt（GBK 编码自动兜底）
├── sample-en.pdf             # PDF 文件（扫描件会被警告跳过）
├── architecture.md           # 软件架构设计（原创笔记，24 个知识点）
├── quality-and-evaluation.md # 质量属性与架构评估（18 个知识点）
├── design-and-modeling.md    # 设计模式与 UML 建模（21 个知识点）
├── data-and-middleware.md    # 数据库与中间件（17 个知识点）
└── system-and-security.md    # 系统基础、可靠性与安全（24 个知识点）
```

后 5 个文件为 AI 撰写的原创学习笔记（基于公开通识知识，非任何教材原文，可安全分发），把知识库扩充到 130+ 片段——用于观察检索质量随体量增长的变化。注意：首次启动需全量嵌入（耗时随片段数线性增长），向量随后缓存于本地 `vector-cache.json`（已被 `.gitignore` 排除，内容可由 docs/ 完全重建）——重启全命中亚秒级、0 次嵌入调用，改笔记只重嵌变更片段。

支持的格式：`.md` / `.txt` / `.pdf`。往目录里增删文件后重新运行即可更新知识库，无需改动任何代码。

### 4. 运行

```bash
dotnet run
```

### 运行效果

程序启动后加载 `docs/` 并进入交互循环。检索过程以暗灰色输出（“思考过程”），回答以亮色流式输出（打字机效果），片段默认截断，`/verbose` 切换完整显示：

```text
> MTBF 是什么？
-- 查询："MTBF 是什么？"（9 字符）--
-- 检索到 5 个片段（粗筛（向量 + BM25 → RRF） → 精排（rerank），预览模式，/verbose 切换）--
  [精排 0.912] (architect-gbk.txt) 软件可靠性中，MTBF（平均故障间隔时间）...
      向量 0.5748 · 关键词 2.74

-- 回答 --
MTBF（平均故障间隔时间）指系统两次相邻故障之间的平均运行时间。
耗时 4.0s
```

第一行展示最终排序分：精排开启时为交叉编码器的相关性分（括号内为粗筛 RRF 融合分，可看出精排把谁捞了回来、又把谁排深了）；`/rerank` 可随时关闭精排回到纯粗筛。检索质量的量化测量用 `/eval`：精排开启下 13 条用例 HitRate@5 与 Recall@5 均达 100%（粗筛为 91.7% / 93.8%），曾因向量分仅 0.36 而失败的“系统挂了多久能修好”被精排捞回第 1 名；代价是 MRR@5 从 0.85 降至 0.75——精排偏宽的语义口径让部分字面精确用例排名变深（第 1 → 第 4）。RAG 场景中“没进 Top-5”（模型看不到答案）远比“排名靠后”致命，这一取舍正是评估集三指标组合揭示的第一课。

支持斜杠命令：`/help`（帮助）、`/verbose`（切换截断/完整）、`/reload`（改完笔记不重启重建索引）、`/stats`（知识库状态）、`/eval`（检索质量评估）、`/rerank`（切换精排开/关）、`/exit` 或 Ctrl+C（退出）。

## 安全提醒

- 任何情况下不要把 API Key 提交进 Git。如果 Key 曾出现在代码、聊天记录或截图中，请**立即**到开放平台重置。
- `.gitignore` 已排除 `bin/`、`obj/`、`.vs/` 及本地密钥文件（`*.env`、`secrets.json` 等）。

## Roadmap

- [x] 阶段 2：文档/目录加载器（md/txt/pdf），支持从真实笔记文件建库
- [x] 阶段 2：混合检索（BM25 + 向量 + RRF 融合）
- [x] 阶段 2：小型评估集与检索质量指标（HitRate@5 / MRR@5 / Recall@5）——已用评估驱动修复：碎片过滤使 HitRate@5 从 83.3% 升至 91.7%
- [x] 阶段 2：重排序（rerank）——精排使 HitRate@5 从 91.7% 升至 100%（“系统挂了”翻绿）、Recall@5 达 100%，代价 MRR@5 0.85 → 0.75，评估集完整记录了这一取舍
- [x] 阶段 2：向量持久化——条目级指纹增量缓存，重启从全量 32s 降为全命中 0.2s（0 次嵌入调用），改一篇笔记只重嵌其片段（实测 1.2s），检索质量与全量重建完全一致
- [ ] 阶段 3：本地模型支持（Ollama / ONNX）
- [ ] 阶段 3：Function Calling / MCP 接入，向 Agent 演进

欢迎 Star、Issue 与 PR。

## License

[MIT](LICENSE)
