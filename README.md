<div align="center">

# Agent2API · Windows 7 SP1 x86 / x64 兼容分支

**基于上游 Agent2API 的 Win7 专项适配版：兼容 32/64 位 Windows 7 SP1，提供原生 WebView2 桌面窗口、离线组件安装与进程/服务管理**

[![版本](https://img.shields.io/badge/version-V5.0.0-blue)](https://github.com/hlookup/Agent2API/releases/tag/v5.0.0)
[![架构](https://img.shields.io/badge/arch-x86%20%7C%20x64-orange)](https://github.com/hlookup/Agent2API/releases/tag/v5.0.0)
[![系统](https://img.shields.io/badge/OS-Windows%207%20SP1%2B-teal)](https://github.com/hlookup/Agent2API/releases/tag/v5.0.0)
[![许可](https://img.shields.io/badge/license-AGPL--3.0-green)](./LICENSE)

[📌 来源与分支定位](#-来源与分支定位) • [🏗️ 架构与系统兼容](#️-架构与系统兼容) • [🔍 与上游原仓库的差别](#-与上游原仓库的差别) • [🚀 安装与使用操作说明](#-安装与使用操作说明) • [🛠️ Win7 运行与维护](#️-win7-运行与维护) • [❓ 常见问题](#-常见问题) • [🔧 从源码构建](#-从源码构建)

</div>

---

## 📌 来源与分支定位

| 项目 | 说明 |
| --- | --- |
| **上游原仓库** | [**aimod-cc/Agent2API**](https://github.com/aimod-cc/Agent2API)（AGPL-3.0，原作者与官方发行版） |
| **本仓库（Fork）** | [**hlookup/Agent2API**](https://github.com/hlookup/Agent2API) |
| **本分支** | `release/v5.0.0`（从 `main` 创建），标签与 Release：[**v5.0.0**](https://github.com/hlookup/Agent2API/releases/tag/v5.0.0) |
| **分支性质** | 面向 **Windows 7 SP1（32 位 / 64 位）** 的兼容定制分支，**非上游官方发布**；仅新增 Win7 适配与配套工具，核心网关能力沿用上游 |

- 上游原版功能、多语言说明与最新动态请以原仓库为准：[https://github.com/aimod-cc/Agent2API](https://github.com/aimod-cc/Agent2API)
- 本仓库内也保留了上游的[简体中文功能说明](./docs/README.zh-CN.md)与[英文说明](https://github.com/aimod-cc/Agent2API/blob/main/README.md)，可用于了解网关、路由、插件、网关 Key、报表等基础功能。
- 本分支的打包内详细中文手册见 [`packaging/windows/win7/README-Win7.txt`](./packaging/windows/win7/README-Win7.txt) 与 `START-HERE-Win7.txt`。

---

## 🏗️ 架构与系统兼容

### 发行包与适用架构

在 Win7 中右键「计算机」→「属性」→ 查看「系统类型」，按位数选择：

| 发行文件 | 目标架构 | 编译目标 | 适用系统 | 说明 |
| --- | --- | --- | --- | --- |
| `Agent2API-Win7-SP1-x86.zip` | **x86（32 位）** | `i686-win7-windows-gnu` | Windows 7 SP1 32 位 / 64 位，以及更高版本 Windows 32 位 | 不确定选哪个就选它；32 位包在 64 位 Win7 上可正常运行 |
| `Agent2API-Win7-SP1-x64.zip` | **x64（64 位）** | `x86_64-win7-windows-gnu` | Windows 7 SP1 64 位，以及更高版本 Windows 64 位 | 64 位系统推荐，插件性能更好 |
| `Agent2API-Win7-SP1-x86-x64-Full.zip` | **x86 + x64 双架构** | 同上 | 同上 | 含两套运行包、完整 **V5.0.0 源码**、升级工具与说明，适合归档/离线分发 |
| `Agent2API-Upgrade.exe` | 跟随系统（自动 x86/x64） | .NET Framework 4.5 | Win7 SP1 及以上 | 独立升级 / WebView2·Edge 安装 / 服务与进程管理工具 |

> **架构一致性要求**：`agent2api-server.exe`、`api-ms-win-core-winrt-error-l1-1-0.dll`、`WebView2Loader.dll` 与 `Agent2API.exe` 必须同目录且架构一致，不可把 32 位 shim DLL 混入 64 位包（或反过来），否则启动会报 `0xC0000135`。

### 系统组件与兼容性要点

| 组件 | 要求 / 行为 |
| --- | --- |
| **操作系统** | 目标最低 **Windows 7 SP1（build 7601）**；实测在 Windows 7 Professional SP1 x86 虚拟机通过，同样兼容 Win8 / 8.1 / 10 / 11 |
| **服务端主程序** | Rust 静态链接交叉编译，**无需 VC / UCRT 运行库**；附带 Win7 WinRT API Set 兼容 shim `api-ms-win-core-winrt-error-l1-1-0.dll` |
| **桌面窗口启动器** | `Agent2API.exe`：原生 Win32 + C++17 编写，**不需 .NET**；通过 WebView2 内嵌窗口显示管理面板 |
| **WebView2 运行库** | **109.0.1518.140**（微软官方支持 Win7 SP1 的最终版本）；支持本地免安装运行库优先、系统运行库回退，也可由升级工具离线下载安装 |
| **升级工具** | `Agent2API-Upgrade.exe`：C# / **.NET Framework 4.5+**（Win7 SP1 需先安装 .NET 4.5 / 4.7.2 / 4.8） |
| **服务安装脚本** | `install-service.ps1` 兼容 Win7 自带 **PowerShell 2.0**（无 `Get-CimInstance`、无 `$PSScriptRoot` 时自动回退/推导） |
| **管理面板 UI** | CSS 针对 **Microsoft Edge 109（Chromium 109）** 降级，预计算主题色，避免旧内核不支持 `oklch()` / `color-mix()` |
| **Wasm 插件** | x86 使用 Wasmtime `pulley32` 解释器（不需要 64 位 JIT）；32 位初始虚拟内存预留降至 32 MiB，并加入最多 3 次启动失败自动重试 |
| **已知限制** | ① 面板提示 `unsupported_arch` 属正常，Win7 包不支持应用内自动更新，需手动替换新版发行包；② Magpie 脚本插件依赖 Bun，Bun 官方不支持 Win7，故不可用；官方/社区 Wasm 插件可用 |

---

## 🔍 与上游原仓库的差别

以 **上游 `aimod-cc/Agent2API@main`（3.7.7）** 与 **本分支 `hlookup/Agent2API@release/v5.0.0`（5.0.0）** 对比，共变更 **46 个文件（+7596 / -41）**：

### 1. 版本号统一
- `package.json` / `package-lock.json`、`desktop-tauri` 前后端与移动端 `Cargo.toml` / `package.json` / `tauri.conf.json`、服务端 `Cargo.toml` 全部由 `3.7.7` 升级为 `5.0.0`；`/api/panel/status` 返回 `data.version = "5.0.0"`。

### 2. 新增原生 WebView2 桌面窗口启动器（v4.0.0 起引入，V5.0.0 沿用）
- 新增 `packaging/windows/win7-launcher/Agent2API-Desktop.cpp`（774 行）、`app.rc`、`app.ico`、`build.py`，以及 `packaging/windows/webview2_loader/{x86,x64}/WebView2Loader.dll`。
- 严格按以下顺序查找运行库：
  1. 程序目录及多层子目录内的**免安装（绿色）WebView2 运行库**，并用 PE 头校验 x86/x64 架构匹配；匹配到本地版本后**优先于系统版本**使用（固定版本模式，不改注册表）；
  2. 系统已安装的 WebView2 / Edge 运行库（EdgeUpdate 注册表 + Application 目录）；
  3. 两者都没有时弹窗提示，并自动打开 `Agent2API-Upgrade.exe` 的组件安装页；装好后点「重试」即可继续。
- 启动前探测 `127.0.0.1:<port>/health`：已有 Agent2API 服务则复用、关窗不杀生产服务；端口空闲才后台拉起同目录服务端并在关窗时回收。支持 `/port:xxxx` 与 `--check-runtime`。

### 3. 升级工具大幅扩展（C# / .NET 4.5）
- 新增 `packaging/windows/win7-upgrader/`（`MainForm.cs`、`UpgradeEngine.cs`、`AgentProcessControl.cs`、`WebViewEdgeInstaller.cs`、`VistaFolderDialog.cs`、`Program.cs` 等）及预编译 `packaging/windows/win7/Agent2API-Upgrade.exe`。
- **第 1 页「一键升级程序」**：选 ZIP / 文件夹、架构校验、完整备份、保留或导入旧 `data\`、SHA256 校验、按原方式重启；管理员提权重试。
- **第 2 页「WebView2 / Edge 下载安装」**：固定微软官方 Win7 最终版 `109.0.1518.140`；WebView2 内嵌安装器直装参数 `--msedgewebview --system-level`，Edge 企业 CAB → `expand.exe` → MSI；HTTP Range 断点续传 + 字节数 / SHA256 / Authenticode 三重校验；支持本地包安装与 `/installcomp:wv2|edge|both` 静默命令行。
- **第 3 页「服务与进程」**：停止 Windows 服务、目录级或全局 Agent2API 进程树、清理残留 `START.bat` 窗口、文件占用复查、管理员提权重试、一键启动/重新运行；命令行 `/stopagent`、`/startagent`、`/result`。
- **交互体验**：所有 exe 注入程序图标与版本资源；所有选目录/选文件对话框统一使用 **Vista 新样式 `IFileOpenDialog`**（顶部完整路径栏，可直接粘贴路径回车定位）。

### 4. 服务端 Win7 兼容与稳定性修复
- `desktop-tauri/src-tauri/server/Cargo.toml`：按指针宽度拆分 `wasmtime` 依赖，新增 `win7-compat` feature。
- `wasm/compilation.rs`：32 位强制 `pulley32` 解释器；32 位初始内存预留由 1 GiB 改为 32 MiB + 按需增长，避免开机多插件并发时地址空间不足。
- `plugin_host/bootstrap.rs`：插件启动失败最多自动重试 3 次，并在重试前关闭失败宿主。
- `wasm/errors.rs`：输出完整非 Trap 错误链，便于定位插件启动失败原因。
- `script/bun.rs`：仅在真正启用脚本插件时才显示 Bun 平台不支持的全局错误条。
- `packaging/windows/install-service.ps1`：PowerShell 2.0 兼容（`$PSScriptRoot` 推导、`Get-CimInstance` 回退 `Get-WmiObject`、MSVCRT 规则拼接 `sc.exe` 参数、shim DLL 复制、删除重试）。

### 5. 新增 Win7 构建与打包资产
- `scripts/build-win7.mjs`、`scripts/win7-ui-compat.mjs`、`scripts/set_pe_icon.py`、`packaging/windows/win7_shims/`、`packaging/windows/win7/`（START/INSTALL-SERVICE/UNINSTALL-SERVICE/UPGRADE 批处理与说明）、`README-Win7.txt`、`START-HERE-Win7.txt`。
- 未改动上游核心业务逻辑：AI 路由、账号池与选路、模型映射、网关 Key、插件体系、请求报表、Agent 客户端接管等均与上游一致；许可仍为 **AGPL-3.0**。

---

## 🚀 安装与使用操作说明

从「解压」到「客户端正常对话」的完整流程如下（默认管理面板端口 `3065`）：

```mermaid
flowchart LR
    A["1 创建管理员账户<br/>首次访问注册并登录"] --> B["2 安装供应商插件<br/>插件 → 提供商 → 搜索安装"]
    B --> C["3 账号模块登录<br/>选登录方式并登录并添加"]
    C --> D["4 模型管理启用模型<br/>勾选模型 + 批量启用 + 映射名"]
    D --> E["5 客户端添加自定义模型<br/>WorkBuddy / DeepSeek harness"]
    E --> F["6 选取正常使用<br/>按网关 Key 发起请求"]
```

> 配套操作：第 1 步登录后先在「网关 Key」创建密钥；多供应商用相同映射名可实现额度耗尽自动接续；日常可在「签到中心」一键签到领取积分；「路由 → 并发请求」仅适合多客户端并发场景。

### 步骤 0：下载对应架构、解压并选择启动方式

1. 从 [Releases → v5.0.0](https://github.com/hlookup/Agent2API/releases/tag/v5.0.0) 下载与系统位数对应的 zip（32 位选 `x86`，64 位选 `x64`，不确定选 `x86`）。
2. 完整解压到任意目录，例如 `D:\Agent2API-Win7\`。**不要**把 `agent2api-server.exe` 与 `api-ms-win-core-winrt-error-l1-1-0.dll`、`WebView2Loader.dll` 拆开。
3. 选择启动方式（详见 [🛠️ Win7 运行与维护](#️-win7-运行与维护)）：

| 方式 | 操作 | 适用场景 | 是否需要 WebView2 |
| --- | --- | --- | --- |
| **桌面窗口模式（推荐桌面用户）** | 双击 `Agent2API.exe` | 想直接弹出「Agent2API v5.0.0 管理面板」窗口 | 需要 |
| **纯后台服务模式** | 双击 `START.bat`，再用浏览器访问面板 | Win7 未装 WebView2 / Edge，或当作无界面服务器 | **不需要** |
| **Windows 服务自启** | 管理员运行 `INSTALL-SERVICE.bat` | 需要开机自动运行 | **不需要** |

### 步骤 1：首次访问，创建管理员账户并登录

1. 启动后打开管理面板：<http://127.0.0.1:3065/>（桌面窗口模式已自动打开；后台/服务模式用浏览器打开；局域网其他机器用 `http://<本机IP>:3065/`）。
2. 首次访问会自动跳转到登录页，按提示点击「**首次使用：创建一个管理员账号**」，填写用户名和密码完成注册并登录。
3. **建议账号密码设置得简单好记一些，不要太复杂，以免日后忘记**（例如用户名 `admin`，密码用自己不会混淆的简短组合）。管理员账号保存在本机 `data\` 目录，后续登录面板、恢复配置都需要它。

### 步骤 2：在「网关 Key」页创建网关密钥

登录后，在左侧栏点击「**网关 Key**」→ 右上角「**新建 Key**」，设置名称与范围（默认「全部提供商与模型」即可），创建后保持启用开关打开；页面顶部会显示「已启用授权 · 1 把 Key 生效」。这把 `sk-` 开头的密钥要填到后面 WorkBuddy / DeepSeek harness 的客户端配置里。

![网关 Key 列表与新建 Key](https://github.com/user-attachments/assets/ff275f1e-96ba-4ca3-ac34-4d2948aa382f)

### 步骤 3：安装对应供应商智能体接口平台插件

1. 在左侧栏点击「**插件**」→「**提供商**」，在右上角搜索框搜索需要的 AI Agent 智能体平台，例如 **Loomy**、**魔塔（ModelScope）**、**DevEco Code**、**TeleAgent 星辰** 等，点击对应卡片上的「**安装**」。

![插件模块：提供商列表与搜索](https://github.com/user-attachments/assets/37fcb0fb-f4bf-4c36-a13b-9fe5403ad130)

2. 点击插件名称可查看详情与更新日志，卡片中含该插件的 **GitHub 开源仓库**链接（如 `wanvfx/agent2api-wasm-teleagent`）、更新日志与版本号。

![TeleAgent 星辰插件卡片与开源仓库链接](https://github.com/user-attachments/assets/57194e7f-cb61-4f5c-ba61-97dc29a03c42)
![插件详情与更新日志](https://github.com/user-attachments/assets/8e787dc1-0f71-47db-a57b-104410cb6092)

3. 点击「安装」后会弹出「安装第三方插件」确认框，列出**允许访问的网络域名**与**核心权限概览**，确认无误后点「**确认安装**」（插件在隔离沙箱中运行，无法写本地文件或执行系统命令）。

![安装第三方插件权限确认](https://github.com/user-attachments/assets/612647ea-f2ec-4494-a45e-580af33c1401)

4. **在线安装识别不到 / GitHub 仓库下载失败时，手动本地上传安装**：
   - 先进入该插件列出的 GitHub 仓库（或发行页）把插件包下载到本地；
   - 在「插件」模块右上角点击「**…**」→「**选择安装**」→ 选择「**本地文件**」；
   - 把 zip（≤ 24 MiB）、`.tgz / .tar.gz / .tar` 插件脚本包（≤ 32 MiB）拖入或点击选择上传即可；也可切到「在线地址」直接填地址安装。账号和原有设置均会保留。

![本地文件 / 在线地址上传安装插件](https://github.com/user-attachments/assets/78c009aa-80a6-4851-a0eb-1bee33ef73a3)

> Win7 提示：请优先安装「Agent2API」官方与社区 **Wasm 插件**；Magpie 脚本插件依赖 Bun 运行时，而 Bun 不支持 Win7，无法在 Win7 上使用。

### 步骤 4：在「账号」模块登录并添加账号

1. 插件安装成功后，点击左侧「**账号**」→「**添加账号**」，在弹出窗口的「选择提供商」中选择已安装的 **Agent**（如 Loomy、PhanthyWork、TeleAgent 星辰），或选择 44 家内置 API 模板。

![添加账号：选择提供商](https://github.com/user-attachments/assets/076a4dce-a673-4355-85d3-e8c11a37e8d6)

2. 在「登录与凭证」中选择该提供商支持的登录方式（不同插件可用的方式不同）：
   - **手机验证码登录**：填手机号 → 获取验证码 → 点「**登录并添加**」（如 Loomy）；
   - **网页登录 / 浏览器登录**：**先点击右下角「登录并添加」**生成授权链接并打开浏览器完成登录，再按页面提示把回调链接 / 凭据粘贴回来（如 PhanthyWork、TeleAgent 星辰）；
   - 此外还支持**扫码登录（手机 App）**、**账号密码登录**、**粘贴 refresh_token / credentials.json**、**导入本机登录态**等；部分插件还支持邀请注册。

![添加 Loomy 账号：手机验证码等方式](https://github.com/user-attachments/assets/bcc48ce2-bbfb-47b8-8490-17b643c77a54)
![添加 TeleAgent 星辰账号：网页登录等方式](https://github.com/user-attachments/assets/c7d55229-79b8-4567-abcc-ee2d55904d6d)
![添加 PhanthyWork 账号：网页登录授权链接](https://github.com/user-attachments/assets/769f4fd3-7ad0-4b22-922f-86c1e49373ea)

3. 添加完成后，回到「**账号**」列表即可看到已登录账号、**开启状态**开关、连接状态（正常）、代理与限额等信息；有的提供商还会在账号处显示积分余额。需要停用某个账号时关闭对应开关即可。

![账号列表：已登录账号与启用状态](https://github.com/user-attachments/assets/56a5e49c-c1f6-449e-a1e4-28893ecd8d21)

### 步骤 5：在「模型管理」模块启用模型并设置映射名

1. 点击左侧「**模型管理**」，从左侧提供商列表选择已登录账号对应的供应商，右侧会列出该供应商**当前可用模型**。
2. 勾选需要使用的模型，点击上方「**批量启用**」；也可以逐个点模型右侧的启用开关。已启用数量会显示在列表顶部。

![模型管理：可用模型与批量启用](https://github.com/user-attachments/assets/203e2139-fb32-48c7-ac03-221a1864d8c5)

3. **设置模型映射（实现供应商自动接续）**：在「模型映射」列点击「**+ 映射**」，或打开模型详情 →「**映射与等级**」→ 在「**对外映射名（下游请求用）**」填写简短别名，再点「**+ 添加映射**」。例如把 `deepseek-v4.1-flash-1214` 映射为 `deepseek-flash`，之后客户端只需请求 `deepseek-flash`。

![添加对外映射名](https://github.com/user-attachments/assets/8e71d5d2-106d-4d4c-85f6-94461aad698b)

4. **给不同供应商的同类模型设置相同的对外映射名**：当其中一个供应商额度耗尽或不可用时，Agent2API 会自动把请求切换到另一个使用相同映射名的供应商接续，**客户端无需改任何配置**。

### 步骤 6：在 WorkBuddy / DeepSeek harness 添加自定义模型并选取使用

在上述设置完成后，打开 **WorkBuddy**、**DeepSeek harness** 或其他支持 OpenAI 兼容协议的客户端，在「自定义模型 / 添加模型」中填写：

| 配置项 | 填写内容 |
| --- | --- |
| 接口地址（base URL） | `http://127.0.0.1:3065/v1` |
| 完整接口地址（如客户端要求完整路径） | `http://127.0.0.1:3065/v1/chat/completions` |
| API Key | 步骤 2 在「网关 Key」页创建的 `sk-` 开头密钥 |
| 模型名称 | 步骤 5 设置的对外映射名，例如 `deepseek-flash`（或直接填上游模型 ID） |

保存后，在客户端模型列表中**选取该自定义模型即可正常使用**。连通性自测：`curl http://127.0.0.1:3065/health` 应返回 `{"status":"ok"}`。

### 步骤 7（可选）：签到中心一键签到领积分

点击左侧「**签到中心**」→「**全部签到**」，可一键签到多个已登录账号，领取积分 / tokens；页面还提供「每日签到」「福利与任务」「定时签到」「定时补签」「签到记录」等视图，方便长期维护各账号额度。

![签到中心：一键签到多个账号](https://github.com/user-attachments/assets/45bdbec9-9f68-49dc-b593-8722338e6f99)

### 步骤 8（可选）：路由与并发请求

点击左侧「**路由**」→「**并发请求**」：
- **作用**：同时向多个可用候选账号发起请求，首个成功后立即取消其余请求；可配置同时发起路数、失败补位次数、补位间隔、会话粘滞与生效范围。
- **适用场景**：多个客户端同时请求、且已接入多个供应商 / 多账号时用于提速与容错。
- **建议**：**个人单客户端使用不建议开启**，保持「已停用」即可，避免额外消耗多份额度。

![路由 → 并发请求（默认已停用）](https://github.com/user-attachments/assets/83ba50d7-3ed4-4baa-a750-0300e520a284)
![路由 → 并发请求（启用后的生效范围与过程推演）](https://github.com/user-attachments/assets/d9d7303d-078f-4b8e-a1aa-6a4f0778058d)

---

## 🛠️ Win7 运行与维护

### 方式 A：桌面窗口模式（双击 `Agent2API.exe`）

1. 保持 `Agent2API.exe`、`agent2api-server.exe`、`WebView2Loader.dll`、`Agent2API-Upgrade.exe` 与 `ui\` 在同一层目录。
2. 双击 `Agent2API.exe`，窗口标题为「Agent2API v5.0.0 管理面板」，内嵌 WebView2 直接显示面板，无需外部浏览器。
3. WebView2 运行库按「本地免安装 → 系统已安装 → 提示并打开升级工具」顺序自动查找；本地免安装运行库可放在 `Agent2API.exe` 旁，或类似 `WebView2\109.0.1518.78\x86\msedgewebview2.exe` 的多层子目录。
4. 可选参数：`Agent2API.exe /port:13065`（更换端口）、`Agent2API.exe --check-runtime`（仅诊断，输出 `RESULT=LOCAL / SYSTEM / MISSING` 及命中路径）。
5. WebView2 用户数据保存在 `data\webview2-profile\`，诊断日志在 `%TEMP%\Agent2API-Desktop.log`。
6. 启动前探测 `127.0.0.1:<port>/health`：已有服务则复用、关窗不杀生产服务；端口空闲才后台拉起同目录服务端并在关窗时回收。

### 方式 B：纯后台服务模式（双击 `START.bat`，无需 WebView2）

1. 双击 `START.bat`，首次启动会在同目录 `data\` 下创建数据库与日志。
2. 用浏览器打开 <http://127.0.0.1:3065/> 完成步骤 1～8；停止服务请关闭黑色命令行窗口或按 `Ctrl+C`。
3. 可选环境变量（先 `set` 再运行 `START.bat`）：
   - `set AGENT2API_PROXY_PORT=13065`（自定义端口）
   - `set AGENT2API_PROXY_HOME=D:\my-data`（自定义数据目录）
   - `set AGENT2API_ADMIN_USER=admin` 与 `set AGENT2API_ADMIN_PASSWORD=你的密码`（仅首次播种生效）

### 方式 C：安装为 Windows 服务（开机自启，可选）

1. 先关闭正在运行的 `START.bat` 窗口，避免 3065 端口被占用。
2. 以管理员身份运行 `INSTALL-SERVICE.bat`（内部调用 `install-service.ps1`，兼容 Win7 PowerShell 2.0）。默认程序目录 `C:\Agent2API`、数据目录 `C:\ProgramData\Agent2API`、端口 `3065`。
3. 卸载服务：管理员身份运行 `UNINSTALL-SERVICE.bat`（默认保留程序与数据）。
4. 自定义端口或沿用现有数据，可在管理员 PowerShell 中执行：
   ```powershell
   .\install-service.ps1 -InstallDir "C:\Agent2API" -DataDir "D:\Agent2API-Win7\agent2api-server-win7-x86\data" -Port 3065
   ```

### 安装 WebView2 / Edge 109（仅桌面窗口模式需要）

打开 `Agent2API-Upgrade.exe` → 第 2 个标签页「WebView2 / Edge 下载安装」：
- 自动下载微软官方 `109.0.1518.140` 离线包并安装；WebView2 使用 `--msedgewebview --system-level`，Edge 使用企业 MSI。
- 也可直接选择本地已有安装包；下载支持断点续传与字节数 / SHA256 / 数字签名三重校验。
- 批量静默部署：
  ```text
  Agent2API-Upgrade.exe /installcomp:wv2
  Agent2API-Upgrade.exe /installcomp:both /arch:x64 /force:true /result:C:\result.txt
  ```
- 建议先安装 KB4474419（SHA-2 签名支持）与 KB4490628（服务栈更新）。

### 手动结束服务 / 进程与重新运行

打开 `Agent2API-Upgrade.exe` → 第 3 个标签页「服务与进程」，可一键停止服务与所有相关进程（含残留 `START.bat` 窗口），替换文件后点「启动 / 重新运行」恢复；权限不足时支持管理员重开并自动重试。命令行等效用法：

```text
Agent2API-Upgrade.exe /stopagent /target "D:\Agent2API-Win7\agent2api-server-win7-x86"
Agent2API-Upgrade.exe /stopagent /all:true
Agent2API-Upgrade.exe /startagent /target "D:\Agent2API-Win7\agent2api-server-win7-x86"
```

### 从旧版本升级并保留账号数据

所有账号、登录态、API Key、已安装插件和设置都在旧目录的 `data\` 中，升级时**不要删除或覆盖 `data\`**：

1. **图形界面（推荐，需 .NET 4.5+）**：运行新版包内的 `Agent2API-Upgrade.exe` → 第 1 页选择新版 ZIP/文件夹与旧程序目录 → 选择「保留目标目录原有的 data」或「从指定的旧程序文件夹读取数据」→ 确认升级。工具会自动备份、校验并重启。
2. **脚本方式（免 .NET）**：新版 zip 解压到全新目录，右键 `UPGRADE.bat` → 以管理员身份运行。
3. **手动覆盖**：关闭旧 `START.bat` / 服务，备份 `data\`，用新版 `agent2api-server.exe`、shim DLL、`ui\` 与脚本覆盖旧目录，再启动并按 `Ctrl+F5` 刷新面板。

---

## ❓ 常见问题

- **启动报 `0xC0000135` / 找不到 DLL / 无法定位程序输入点**：`api-ms-win-core-winrt-error-l1-1-0.dll` 必须与 `agent2api-server.exe` 同目录且架构一致。
- **提示 3065 端口被占用**：设置 `AGENT2API_PROXY_PORT=13065` 换端口，或先用「服务与进程」页结束旧实例。
- **面板显示 `unsupported_arch`**：正常。Win7 兼容包不支持应用内自动更新，需手动替换新版发行包。
- **按钮文字看不见 / 弹窗样式异常**：按 `Ctrl+F5` 强制刷新，清除旧版面板 CSS 缓存。
- **插件安装失败 / 在线搜索不到**：优先从官方/社区 Wasm 插件安装；若 GitHub 直连超时，按步骤 3 第 4 点从插件列出的仓库下载到本地后「选择安装」上传。Magpie 脚本插件依赖 Bun，Bun 不支持 Win7，无法使用。
- **面板顶部出现红色 Bun 运行时错误条**：仅当启用了脚本插件时才应提示；V5.0.0 已修正纯 Wasm 用户误报问题，如仍出现请升级到本分支 V5.0.0。
- **关机重开后插件需手动开关才恢复**：V5.0.0 已降低 32 位初始虚拟内存预留并加入 3 次自动重试，升级后应可自动加载。
- **忘记管理员密码**：账号保存在本机 `data\` 数据库，请妥善保管；升级时务必保留 `data\`，必要时可在「网关 Key」页重建新 Key，避免泄漏旧密钥。

更完整的排错与命令说明见包内 [`packaging/windows/win7/README-Win7.txt`](./packaging/windows/win7/README-Win7.txt)。

---

## 🔧 从源码构建

- 服务端双架构 Win7 构建：`node scripts/build-win7.mjs`（MinGW 交叉编译 `i686 / x86_64-win7-windows-gnu`，并对 exe 注入图标与版本资源）。
- UI 兼容处理：`node scripts/win7-ui-compat.mjs`（针对 Edge 109 预计算 CSS 颜色）。
- 升级工具编译：`python packaging/windows/win7-upgrader/build.py`（C# / .NET Framework 4.5）。
- 如使用上游常规桌面端构建，仍遵循上游要求：Rust >= 1.77 + Tauri 2 + Node.js >= 18.17，详见[上游开发说明](https://github.com/aimod-cc/Agent2API#-development--build)。

---

## 📄 许可与致谢

本项目沿用上游 [**AGPL-3.0**](./LICENSE) 许可，版权与贡献归上游作者及社区所有；本分支仅作 Windows 7 SP1 兼容适配与配套工具扩展。

[⬇️ 下载 V5.0.0 发行包](https://github.com/hlookup/Agent2API/releases/tag/v5.0.0) • [🏠 上游原仓库 aimod-cc/Agent2API](https://github.com/aimod-cc/Agent2API)
