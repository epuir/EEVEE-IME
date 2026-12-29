# macOS 模型连接

默认使用本机已登录 ChatGPT 的 Codex。请在 Mac 上安装 [Codex CLI](https://developers.openai.com/codex/cli/) 并完成登录。输入法会依次检查 Homebrew、系统应用程序和用户应用程序中的 Codex、用户目录下的 `.local/bin`、`.npm-global/bin` 和 `.volta/bin` 等路径。通过 npm 安装时也需要在这些路径中找到 Node。

普通指令发送指令和当前应用名。图片、独立聊天的上下文和查单摘要的发送范围见[模型和隐私](../README.md#模型和隐私)。Codex 每次请求通过 [app-server](https://developers.openai.com/codex/app-server/) 启动新的临时线程，使用空的临时目录、只读沙盒、空工具列表和空运行环境，禁用搜索。若 CLI 无法确认工具隔离、加载了额外指令文件或要求调用工具，本次请求会失败。更新 CLI 后可重试。

按 Control + G 或开启[停顿自动补全](../README.md#控制中心与智能补全)后，发送拼音、最多四项标准候选、已锁定的字和位置及单独授权的前文，不附应用名或截图。普通补全最多返回两项，默认等待上限为 12 秒，不自动重试。

DeepSeek 专用补全选项适用于 `https://api.deepseek.com/chat/completions` 或同域 `/v1/chat/completions`，模型名为 `deepseek-flash`、`deepseek-v4-flash` 或 `deepseek-v4-pro`。Control + Shift + G 预览后可选择仅 `deepseek-flash` 直接补全，或由它先提取截图语境，再调用 `deepseek-v4-pro` 处理文字。原始图片只交给 Flash。是否接受图片和思考强度参数取决于服务与账号。Pro 请求可能等待更长时间，Max 最长 5 分钟。

也可在设置中选择兼容 Chat Completions 的 API。填写完整的 HTTPS 地址（例如 `https://api.openai.com/v1/chat/completions`）和模型名称。接口地址不可包含用户名、密码、查询串或片段。请求不跟随重定向。该模式会把指令和应用名发送给所填服务商，按该服务商的规则计费。

密钥存入 macOS 登录钥匙串，服务名为 `EEVEE-IME.macOS.ChatCompletions`。同一接口可以留空沿用原密钥，换地址需重新填写。切回 Codex 会保留配置，清除密钥会同时清除 API 设置并切回 Codex。

两种模式均支持单行候选与独立聊天的多行回答。图片须由当前服务支持，应用不会自动改用其他模型。没有有效候选时会自动重试一次，可能增加用量。两次尝试合计最多等待 90 秒。取消会停止本机等待并清理连接，已发送的请求仍可能计费。

项目查询需要先在本机预览，确认后才发送本次问题和命中片段。跨应用记忆需单独授权，普通文字请求可附当前任务摘要、偏好和近期记录，系统补全另行允许后可附任务简述。终端编辑器单独确认要发送的需求和脚本，模型回复不能自行运行。三项功能均可在不调用模型的情况下本机使用。

「AI 自动整理」单独授权后，会把同一任务至多 8 条去重短期记录的文字发送给当前服务。自动整理不发送应用标识、手填摘要、任务名、偏好、项目资料和图片。生成摘要保存在本机，可核对和删除。网页自动读取仅访问逐条授权的公开 HTTPS 页面，快照参与项目问答仍需逐次核对。桌面特效和登录自启均不会触发模型请求，自行编写的脚本可能联网。

## 离线验证

在 Mac 上从仓库根目录执行 `bash macos/build.sh`，再执行 `bash macos/test.sh`。其中 `ModelTests.m` 会模拟 Codex 子进程并检查指令内容、候选顺序、异常处理和取消操作。测试不调用真实模型，也不需要账号。
