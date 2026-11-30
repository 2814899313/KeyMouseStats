# 模型可用性探测（Model Probe）

一个本地网页工具：填入 OpenAI 兼容 API 的 Base URL 和 API Key，一键检测当前**真正能调用**的模型。

`/v1/models` 只是“目录”，并不代表每个模型都有权限或上游可用。这个工具会逐个模型发一次最小请求，以实际响应判断可用性。

## 为什么需要本地服务

星驰 API 等中转站不会返回 CORS 响应头，浏览器直接打开 HTML 会拦截跨域请求。因此附带了一个只监听 `127.0.0.1` 的 Node.js 小服务：

- 提供网页；
- 把网页里的探测请求转发到目标 API（绕开 CORS）；
- 不把 API Key 写到磁盘，也不替用户保存。

## 使用方法

1. 安装 [Node.js](https://nodejs.org/) 18 或更高版本。
2. 双击 `start.bat`。
3. 浏览器会自动打开 <http://127.0.0.1:8787>（如果没有，手动打开）。
4. 填入 API Key，点击 **开始探测**。

默认 Base URL 已填为 `https://api.xingchiapi.com/v1`，其他中转站改成对应的 `/v1` 地址即可。

## 功能

- 自动拉取 `/models`，也支持手动追加模型 ID。
- 三种协议模式：自动（先 Responses 再 Chat）、仅 Responses、仅 Chat。
- 可配置 `User-Agent`：部分中转站只允许白名单编程客户端（如 OpenCode、Codex、Claude Code）。
- 并发探测、单模型超时、可随时停止。
- 实时状态：可用、不可用、限流、超时、接口不支持、密钥无效等。
- 顶部直接列出“现在可用的模型”，点击即复制。
- 筛选、搜索、重测失败项、导出 JSON（不含 API Key）。
- 可选在本机 `localStorage` 记住 API Key。

## 判定规则

- **可用**：HTTP 2xx，且响应体中没有 `error` 对象。
- **不可用**：404 模型不存在 / 403 无权限 / 400 请求被拒等。
- **限流**：429（模型存在，但当前被限流）。
- **接口不支持**：404/405 路由不存在，或返回 `chat_completions_disabled`。
- **密钥无效**：401，会立即停止整轮探测。

自动模式会先试 `/responses`，失败后再试 `/chat/completions`；超时或网络错误不会重复等待第二次。

## 关于星驰 API 的当前情况

截至 2026-11-29，该 key 的 `/v1/models` 只返回：

```text
gpt-6.1-sol
```

并且该站已停用 `/v1/chat/completions`，只能走 `/v1/responses`。所以配置里写再多模型也没用，实际只能调用 `gpt-6.1-sol`；其他模型会返回：

```text
Model "xxx" is not supported by any configured account in this group
```

此外，该站还会校验客户端 `User-Agent`，只允许 Codex、OpenCode、Claude Code 等编程客户端。普通 `node`、`curl`、`python-requests` 或自定义 UA 会被拒绝：

```json
{"error":{"code":"client_not_allowed","message":"本站仅支持编程客户端使用..."}}
```

工具默认发送 `opencode/1.18.21 model-probe/1.0`（可通过“高级”修改），以便在 OpenCode 环境下正常探测。如果以后站点调整白名单，改这里的 UA 即可。

## 安全说明

- 服务只监听 `127.0.0.1`，不会暴露到局域网。
- 代理接口要求启动时随机生成的令牌，防止其他网页借用本机代理。
- 请求日志只记录方法、目标主机/路径、状态码和耗时，不记录 API Key 或请求体。
- 导出的 JSON 不包含 API Key。
- 若不勾选“记住 API Key”，密钥只存在于当前页面内存中。
- 建议不要把本工具部署到公网服务器。

## 文件

| 文件 | 作用 |
| --- | --- |
| `index.html` | 网页界面与探测逻辑 |
| `server.js` | 本地静态服务 + API 转发代理 |
| `start.bat` | Windows 一键启动 |

## 常见问题

**页面提示“当前是直接打开 HTML 的模式”**  
不要双击 `index.html`，请双击 `start.bat`，通过 `http://127.0.0.1:8787` 访问。

**端口 8787 被占用**  
服务会自动尝试 8788、8789……，以控制台输出的地址为准。

**所有模型都显示“接口不支持”**  
检查 Base URL 是否以 `/v1` 结尾，以及该站是否只支持 Responses 或 Chat 中的一种。

**模型列表为空**  
部分中转站不实现 `/models`，展开“高级：手动添加模型 ID”，每行填一个模型 ID 后重新探测。

**出现 `client_not_allowed`**  
该中转站只允许白名单客户端。展开“高级”，把 `User-Agent` 改成白名单内的值（星驰 API 可用默认的 `opencode/...`）。
