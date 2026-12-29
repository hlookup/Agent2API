============================================================
Agent2API v5.0.0 - Windows 7 SP1 开箱即用版（桌面窗口 + 服务端）
============================================================

【一、先选对版本】
右键“计算机” -> “属性” -> 查看“系统类型”：
  * 32 位操作系统 -> 用 Agent2API-Win7-SP1-x86.zip
  * 64 位操作系统 -> 用 Agent2API-Win7-SP1-x64.zip
不确定就选 x86（32 位包在 64 位 Win7 上也能运行）。

v5.0.0 新增原生桌面启动器 Agent2API.exe（C++ 编写、纯 Win32 静态链接，
运行本身不需要 .NET 或 VC 运行库），内嵌 WebView2 窗口直接显示管理面板，
无需打开外部浏览器。同时也保留 START.bat 纯后台服务模式（用浏览器访问）。

管理面板的 CSS 已针对 Microsoft Edge 109（Chromium 109，Win7 最终支持版本）做降级：
主题色与混合色均已预计算为十六进制/RGBA，避免旧内核不认 oklch() / color-mix()
导致背景透明、弹窗叠加和文字错位。

【二、使用方式一：桌面窗口模式（双击 Agent2API.exe，推荐桌面用户使用）】
1. 把 zip 完整解压到任意目录，例如 D:\Agent2API-Win7\
   请保持 Agent2API.exe、agent2api-server.exe、WebView2Loader.dll、
   Agent2API-Upgrade.exe 和 ui\ 在同一层目录。
2. 双击 Agent2API.exe（窗口标题为“Agent2API v5.0.0 管理面板”）。

【手动结束服务/进程与重新运行（Agent2API-Upgrade.exe 第 3 个标签页“服务与进程”）】
- 适合手动覆盖升级：选择程序目录（可勾选处理全部目录），点“结束 Agent2API 服务与进程”，会先停止 Windows 服务，
  再结束 agent2api-server.exe、Agent2API.exe 桌面窗口及残留 START.bat 窗口；权限不足可一键管理员重开并自动重试。
- 手动复制替换完文件后，点“启动 / 重新运行”（优先启动本目录服务，其次 START.bat / Agent2API.exe）即可恢复运行。
- 也可命令行执行：Agent2API-Upgrade.exe /stopagent [/target "目录"] [/all:true] [/result "结果文件"] 或 /startagent /target "目录"。

   WebView2 运行库查找顺序（严格按此顺序）：
     第 1 步：搜寻 Agent2API.exe 所在文件夹内已解压的免安装 WebView2 运行库
               （即目录里能找到匹配当前架构的 msedgewebview2.exe，支持多层子目录）。
               例如下面几种放置方式都能自动识别：
                 Agent2API.exe 旁边直接放 msedgewebview2.exe 及其全部文件
                 WebView2\109.0.1518.78\x86\msedgewebview2.exe（含 msedge.dll）
                 WebView2Runtime\109.0.1518.78.x86\msedgewebview2.exe
                 任意其他子目录下的免安装运行库目录（跳过 data、logs、备份目录）
               找到本地免安装运行库后，即使系统里也装了 WebView2，也会优先使用
               本地这份免安装运行库（固定版本模式加载，不修改系统注册表）。
     第 2 步：本地没有找到时，搜寻系统中已安装的 WebView2 运行库
               （读取 EdgeUpdate 注册表版本号及 EdgeWebView\Application 目录）。
     第 3 步：如果本地和系统都没有 WebView2 运行库，会弹窗提示“缺少 WebView2
               运行库”，点击“确定”后自动打开同目录的 Agent2API-Upgrade.exe
               并直接进入“WebView2 / Edge 下载安装”标签页。你在该工具里装好
               WebView2（或用本地安装包安装）后，回到启动器的提示框点“重试”，
               无需重新双击即可继续打开桌面窗口；点“取消”则退出启动。

3. 面板加载与后端生命周期：
   - 启动器先检查 http://127.0.0.1:3065/health：
     若端口上已经有正在运行的 Agent2API 服务，直接连接复用，绝不结束该进程；
     关闭桌面窗口时也不会关闭这个原本就在运行的服务。
   - 若 3065 端口空闲，启动器会静默后台启动同目录的 agent2api-server.exe，
     并在关闭桌面窗口时一并停止它刚启动的这个后台进程。
   - 指定其他端口：Agent2API.exe /port:13065（支持任意空闲端口）。
   - 只检测运行库不开窗口（诊断用）：
     Agent2API.exe --check-runtime
     会输出 RESULT=LOCAL / SYSTEM / MISSING 以及命中的运行库路径。
   - WebView2 用户数据（缓存/Cookie）保存在 data\webview2-profile\ 下。
   - 诊断日志位于 %TEMP%\Agent2API-Desktop.log。

【二-附、使用方式二：纯后台服务模式（双击 START.bat，无需 WebView2）】
1. 双击 START.bat。首次启动会自动在同目录 data\ 下创建数据库和日志。
   此模式是 headless 服务端，不依赖 WebView2，直接通过浏览器访问管理面板。
2. 打开浏览器访问：http://127.0.0.1:3065/
   首次打开会自动跳到登录页，按提示「首次使用：创建一个管理员账号」
   设置用户名和密码，之后用该账号登录管理面板。
   局域网其他机器访问：http://<本机IP>:3065/
3. 停止服务：关闭黑色命令行窗口，或按 Ctrl+C。

自定义端口：先执行 set AGENT2API_PROXY_PORT=13065，再运行 START.bat。
自定义数据目录：先执行 set AGENT2API_PROXY_HOME=D:\my-data，再运行 START.bat。
预置管理员（可选，仅首次播种生效）：
   set AGENT2API_ADMIN_USER=admin
   set AGENT2API_ADMIN_PASSWORD=你的密码

【三、开机自启 / 安装为 Windows 服务（可选）】
先关闭正在运行的 START.bat 命令行窗口（否则 3065 端口被占用，服务会启动失败）。
再以管理员身份运行 INSTALL-SERVICE.bat（内部调用 install-service.ps1，已实测兼容 Win7 自带 PowerShell 2.0）。
默认安装目录 C:\Agent2API，数据目录 C:\ProgramData\Agent2API，端口 3065。
卸载服务：以管理员身份运行 UNINSTALL-SERVICE.bat（默认保留程序与数据）。
修改端口：在管理员 PowerShell 中执行 .\install-service.ps1 -Port 13065
脚本已兼容 Windows 7 自带的 PowerShell 2.0，并会自动复制 shim DLL 到安装目录。

补充：INSTALL-SERVICE.bat 全新安装服务时，默认程序目录是 C:\Agent2API，默认数据目录是
C:\ProgramData\Agent2API（这是一个独立的新库，不会自动带上桌面目录 data\ 里的账号）。
若希望 Windows 服务直接沿用你现有的账号数据，请先关闭 START.bat 窗口，然后在包目录用管理员
PowerShell 执行（路径按你的实际目录修改）：
  .\install-service.ps1 -InstallDir "C:\Agent2API" -DataDir "C:\Users\admin\Desktop\Agent2API-Win7-SP1-x86\agent2api-server-win7-x86\data" -Port 3065

【四、常见问题】
Q: 启动报 0xC0000135 / 找不到 DLL / 无法定位程序输入点？
A: 不要把 agent2api-server.exe 单独拷走。api-ms-win-core-winrt-error-l1-1-0.dll
   必须与 exe 同目录，且架构要匹配（x86 包配 x86 shim，x64 包配 x64 shim）。

Q: 提示端口 3065 被占用？
A: 按上文设置 AGENT2API_PROXY_PORT=13065 换端口。

Q: 面板里显示更新能力 unsupported_arch？
A: 正常。Win7 兼容包不支持自动更新/自安装，需要手动替换新发行包。

Q: 32 位系统上 Wasm 插件能用吗？
A: 能。32 位使用 pulley32 解释执行，不依赖 64 位 JIT；性能低于原生 64 位。

Q: 日志在哪里？
A: 双击 START.bat 启动时日志直接显示在命令行窗口；如需写文件可先设置
   AGENT2API_LOG_FILE=D:\Agent2API-Win7\data\logs\server.log 再启动。
   服务模式日志在 C:\ProgramData\Agent2API\logs\server.log。


Q: 按钮文字看不见或弹窗样式异常？
A: 旧版 CSS 可能被浏览器缓存，请在面板页面按 Ctrl+F5 强制刷新一次。

Q: 插件安装不上？
A: 插件分三类：
   1) 官方 Wasm 插件（来源选 Agent2API）：支持 Win7（x86 走 pulley32 解释器），已实测可装可运行。
   2) 社区 Wasm 插件（来源选社区/第三方）：同样支持 Win7，首次安装需按提示确认信任来源。
   3) Magpie 脚本插件（推荐列表里约 730 个）：依赖 Bun 运行时，而 Bun 官方不支持 Windows 7
      （32 位无 Bun 版本；64 位 Bun 依赖 Win8+ 系统 API），因此这类插件在 Win7 上无法运行。
   另外，若虚拟机直连 github.com 超时，从 GitHub Releases 下载的插件包也可能失败；
   官方源 agent2api.dev 可达，可优先在「Agent2API」官方来源中安装。

Q: 关机重开后 PhanthyWork 等插件提示无法加载，手动开关一次才恢复？
A: 旧版在 32 位系统下每个 Wasm 插件实例会预留 1 GiB 连续虚拟内存，开机并发启动时
   32 位进程约 2 GiB 的用户态地址空间容易不够，导致首次实例化失败（数据/账号其实没丢）。
   本修复版已把 32 位初始虚拟内存预留降为 32 MiB（运行时单实例内存上限不变），并加入
   启动失败自动重试（最多 3 次）。升级后重启系统也会自动加载，无需手动开关插件。

Q: 没装脚本插件，插件页顶部却出现红色 Bun 运行时错误条？
A: 旧版在未安装任何脚本插件时也会把“Bun 不支持当前系统”误报为全局错误条。
   本修复版已修正：只有真正启用了脚本插件才提示 Bun 不可用；官方/社区 Wasm 插件不受影响。

【四-附、从旧版本升级（保留账号与插件数据）】
所有账号、登录态、API 密钥、已安装插件和设置都保存在旧目录的 data\ 子目录里。
升级时只需替换程序文件（exe、shim DLL、ui\、脚本），保留 data\ 不动即可。

方式一：图形界面升级工具（推荐，C# .NET 4.5 编写，双击即用）
1. 找到随包附带的 Agent2API-Upgrade.exe（新包里也已自带）。
   要求系统已安装 .NET Framework 4.5 及以上（Win7 SP1 可安装 .NET 4.5 / 4.7.2 / 4.8）。
   界面美观与选目录体验：包内所有 exe（Agent2API.exe、agent2api-server.exe、
   Agent2API-Upgrade.exe）均已嵌入官方蓝底双向箭头程序图标；所有“选文件夹”按钮均使用
   Vista 新样式文件对话框（IFileOpenDialog），顶部带完整面包屑路径地址栏，可直接粘贴
   完整路径（如 D:\Agent2API）后按回车定位，底部“选择文件夹”一键确认；选择文件按钮
   同样启用 Vista 新样式对话框。
2. 双击打开 Agent2API-Upgrade.exe，默认位于第 1 个标签页「一键升级程序」：
   - 第 1 步“选择升级包”：点“选文件夹…”选解压后的文件夹，或点“选 ZIP…”直接选未解压的
     zip 压缩包（也支持把文件夹或 zip 拖进输入框）。架构不匹配（x86/x64）会直接红字提示。
   - 第 2 步“旧程序所在目录”（即本次要升级的目标目录）：默认自动检测（优先找正在运行的
     旧进程或桌面默认路径），也可手动输入或点“自动检测”。
   - 第 3 步“登录与设置数据来源”（三选一）：
     1) 勾选“保留目标目录原有的 data”（默认）：原地升级，账号、登录态、API Key、设置和
        已装插件全部保留不变。
     2) 勾选“从指定的旧程序文件夹读取数据”：在下方输入框或点“选旧文件夹…”指定另一个
        旧程序文件夹（也可填它的 data 子目录或之前的 Agent2API-backup- 备份目录）。
        工具会把该来源的 data 导入到第 2 步的目标目录，适合“新目录运行 + 沿用旧目录账号”
        或“从备份恢复账号”的场景。源文件夹只读不改（不修改其文件，也不结束源目录正在
        运行的进程）；目标目录原有 data 会先备份再替换。若来源就是目标目录自身，自动按
        保留原 data 处理。
     3) 两项都不勾选：升级前备份原 data 后清空重建，升级后需重新登录（界面会二次警告）。
   - 点“确认升级”，核对确认框（会清楚列出本次用哪一种数据来源）后选“是”。
3. 程序会自动：停止目标目录的 Agent2API 服务和旧进程（含跨会话进程查找）-> 主程序文件
   占用预检（在备份和覆盖前发现其他会话/服务占用）-> 完整备份目标目录（含 data）到旁边的
   Agent2API-backup-日期时间 文件夹（备份失败绝不覆盖）-> 替换主程序、shim DLL、ui 和各
   脚本 -> 按所选方式保留或导入 data 并校验密钥/数据库 -> 校验主程序 SHA256 -> 按原方式
   （服务或 START.bat，勾选自动启动时）重新启动。
4. 若遇到权限不足或高权限/其他会话进程无法终止，工具会在改动文件前中止，并弹出提示询问
   是否立即以管理员身份重新打开（已填写的路径和选项全部自动保留）。也可以随时手动点
   界面上的“以管理员身份重启”。浏览器刷新面板请按 Ctrl+F5。

方式二：自动升级脚本（免 .NET，兼容 Win7 自带 PS 2.0）
1. 把新版 zip 解压到一个全新文件夹（不要直接覆盖旧文件夹）。
2. 右键新解压目录里的 UPGRADE.bat -> 以管理员身份运行（或普通双击，若未开 UAC 亦可）。
3. 脚本会自动：
   - 停止占用旧目录的运行进程或 Agent2API 服务；
   - 把旧 data\ 完整备份到旧目录旁边的 Agent2API-backup-日期时间\ 文件夹；
   - 替换主程序、shim DLL、ui\ 与启动/安装脚本（data\ 原封不动）；
   - 按原方式（START.bat 或服务）启动新版服务。
4. 如果旧目录不在默认路径，命令行执行：
     UPGRADE.bat "D:\你的旧目录\agent2api-server-win7-x86"

方式三：手动覆盖（30 秒）
1. 关闭旧 START.bat 黑窗口（或停止 Agent2API 服务）。
2. 先把旧目录的 data\ 文件夹复制一份到别处做备份。
3. 用新版 zip 解压出来的 agent2api-server.exe、api-ms-win-core-winrt-error-l1-1-0.dll、
   ui\ 文件夹、各个 .bat / .ps1 覆盖到旧目录（不要删除或覆盖旧目录里的 data\）。
4. 双击 START.bat（或服务模式启动服务），浏览器按 Ctrl+F5 强制刷新面板。

【四-附二、一键下载安装 WebView2 / Edge（Agent2API-Upgrade.exe 第 2 个标签页）】
打开 Agent2API-Upgrade.exe，切换到「WebView2 / Edge 下载安装」标签页即可使用。
界面上方会实时显示当前系统已安装的 WebView2 与 Edge 版本，可随时点「刷新状态」。

1. 为什么固定安装 109.0.1518.140？
   微软 2026 年最新的在线引导安装器已不再支持 Windows 7（依赖 Win8+ 系统 API）。
   本工具固定从微软官方 Windows Update 更新目录下载微软原版离线包，版本为
   109.0.1518.140 —— 这是 WebView2 与 Edge 官方支持 Win7 SP1 的最终版本。
   架构默认「自动」（按当前系统位数选择 x86 或 x64），也可手动指定。

2. WebView2 运行库安装方式
   - 自动下载安装：下载微软官方离线包后自动提取内嵌安装器
     MicrosoftEdgeWebView2RuntimeInstallerX32V109.0.1518.140.exe（x64 为 X64），
     然后按直装参数执行：
         --msedgewebview --system-level
   - 选择本地包安装：如果你电脑里已经有 WebView2 安装器（.exe），直接选中即可安装，
     无需重新下载。参数下拉框可选：
         --msedgewebview --system-level   （默认，微软 mini_installer 直装参数）
         /silent /install                 （微软在线引导器 Evergreen Bootstrapper 参数）
     注意：提取出来的内嵌离线安装器请用默认的 --msedgewebview --system-level，
     不要使用 --silent（内嵌安装器白名单校验不支持该参数，会报 exit code 53）。

3. Microsoft Edge 浏览器安装方式
   - 自动下载安装：下载微软官方企业离线 CAB 包，调用 Win7 系统自带的 expand.exe
     解压出 MicrosoftEdgeEnterpriseX86.msi / X64.msi，再执行 msiexec 安装
     （界面模式 /passive /norestart，命令行静默模式 /qn /norestart）。
   - 选择本地包安装：支持直接选择本地的 Edge .msi、.cab 或 .exe 安装包安装。

4. 速度、断点续传与安全校验
   - 下载过程有独立进度条，支持 HTTP Range 断点续传；若当前节点速度过慢会自动切换节点。
   - 针对 Win7 原生 Schannel 不支持现代 AES-GCM 套件的问题，内置了优选 CDN 节点 HTTP
     直连加速。下载内容绝对不可被篡改，因为每个包都经过三重严格校验：
     1) 精确文件字节数核对；2) 官方钉扎 SHA256 哈希比对；3) WinVerifyTrust 微软官方
     数字签名（Authenticode）验证。任一校验不通过都不会执行安装。
   - 安装器通过系统 UAC「以管理员身份运行」单独提权执行，无需重启整个升级工具。
   - 下载与提取的文件缓存在 %TEMP%\Agent2API-Setup\，已下载且校验一致的包不会重复下载。
   - 建议先安装微软补丁 KB4474419（SHA-2 签名支持）与 KB4490628（服务栈更新），
     以确保 Win7 能正常验证微软新版数字签名。

5. 命令行静默安装（可选，便于批量部署）
   Agent2API-Upgrade.exe /installcomp:wv2
   Agent2API-Upgrade.exe /installcomp:edge /arch:x64
   Agent2API-Upgrade.exe /installcomp:both /force:true /log:C:\install.log /result:C:\result.txt
   Agent2API-Upgrade.exe /installcomp:wv2 /localfile:D:\MicrosoftEdgeWebView2RuntimeInstallerX32.exe
   参数说明：/installcomp 可选 wv2、edge、both；/arch 可选 x86、x64（默认自动）；
   /force:true 表示已安装也强制重装；/result 文件首行为 OK 或 FAIL。

【五、文件清单】
  agent2api-server.exe                   主程序（静态链接，无需 VC/UCRT 运行库）
  api-ms-win-core-winrt-error-l1-1-0.dll Win7 兼容 shim，请勿删除或与 exe 分离
  ui\                                    管理面板静态资源（已适配 Edge 109）
  START.bat                              双击启动
  INSTALL-SERVICE.bat                    安装为 Windows 服务（需管理员）
  UNINSTALL-SERVICE.bat                  卸载服务（需管理员）
  install-service.ps1                    服务安装脚本（兼容 PowerShell 2.0）
  README-Win7.txt                        本说明
  UPGRADE.bat / upgrade-win7.ps1         一键保留数据升级脚本
  Agent2API-Upgrade.exe                  一键升级 + WebView2/Edge 下载安装工具（C# / .NET 4.5）
  Agent2API.exe                          原生 WebView2 桌面窗口启动器（C++，免 .NET）
  WebView2Loader.dll                     WebView2 加载器（与 Agent2API.exe 配套，勿删）

版本 5.0.0 | 构建目标 i686 / x86_64-win7-windows-gnu | 已实测 Windows 7 SP1 build 7601
