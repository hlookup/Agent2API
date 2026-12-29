using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32;

namespace Agent2ApiUpgrader
{
    public sealed class ComponentInstallOptions
    {
        public string Kind = "wv2";          // "wv2" 或 "edge"
        public string Arch = "auto";         // "auto"、"x86"、"x64"
        public string LocalFile = "";        // 非空时使用本地安装包，不下载
        public string Wv2LocalArgs = "--msedgewebview --system-level";
        public string CacheDir = "";         // 默认 %TEMP%\Agent2API-Setup
        public bool Force = false;           // 已安装也强制重装
        public bool Quiet = false;           // 使用全静默（无 MSI 进度条）模式
    }

    public sealed class ComponentInstallResult
    {
        public bool Success = false;
        public bool Skipped = false;
        public bool RebootRequired = false;
        public string VersionAfter = "";
        public string Message = "";
    }

    public static class WebViewEdgeInstaller
    {
        private const string WV2_GUID = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        private const string EDGE_GUID = "{56EB18F8-B008-4CBD-B6D2-8C97FE7E9062}";
        public const string Wv2VersionLabel = "109.0.1518.140";

        private sealed class PkgMeta
        {
            public string Url;
            public long OuterSize;
            public string OuterSha256;
            public long InnerOffset;
            public long InnerLength;
            public string InnerSha256;
            public string InnerName;
            public string MsiName;
            public long MsiSize;
            public string MsiSha256;
        }

        private static PkgMeta GetWv2Meta(string arch)
        {
            PkgMeta m = new PkgMeta();
            m.InnerOffset = 8185104;
            if (arch == "x64")
            {
                m.Url = "https://catalog.s.download.windowsupdate.com/c/msdownload/update/software/updt/2023/09/microsoftedgestandaloneinstallerx64_1c890b4b8dd6b7c93da98ebdc08ecdc5e30e50cb.exe";
                m.OuterSize = 150552536;
                m.OuterSha256 = "eac95c8095ec5f9971eade9827d8fb67fd251f5c16e702b5312d31067e39119b";
                m.InnerLength = 140696008;
                m.InnerSha256 = "70d496873a0a1ca14ae0a038d25856b2121b1b4b7bad9801ce639b144bac41f8";
                m.InnerName = "MicrosoftEdgeWebView2RuntimeInstallerX64V109.0.1518.140.exe";
            }
            else
            {
                m.Url = "https://catalog.s.download.windowsupdate.com/c/msdownload/update/software/updt/2023/09/microsoftedgestandaloneinstallerx86_179f59bc54d73843d9288a9fd5609de0e507b911.exe";
                m.OuterSize = 138366936;
                m.OuterSha256 = "60b22c71128f10abc5e92dd8fed90ff6ca55b8382ba01e48d87faf1664746a31";
                m.InnerLength = 128512968;
                m.InnerSha256 = "2b48ce3b304b7b9a8f9377a42d8661ecdc53c5f2c6ee708da9d62127c7802c18";
                m.InnerName = "MicrosoftEdgeWebView2RuntimeInstallerX32V109.0.1518.140.exe";
            }
            return m;
        }

        private static PkgMeta GetEdgeMeta(string arch)
        {
            PkgMeta m = new PkgMeta();
            if (arch == "x64")
            {
                m.Url = "https://catalog.s.download.windowsupdate.com/c/msdownload/update/software/updt/2023/09/microsoftedgeenterprisex64_1f83a194c1919bb272a7ab8b3c0ad7d8d401ae86.cab";
                m.OuterSize = 145865075;
                m.OuterSha256 = "fdaeeef303d2cf41923b0810d2a44c7124be8d04052ebb9715f86e4d6fc9d123";
                m.MsiName = "MicrosoftEdgeEnterpriseX64.msi";
                m.MsiSize = 146075648;
                m.MsiSha256 = "20566108f1920dc3b6096f19038ee86bb2b8756434c51f320215c28a80684018";
            }
            else
            {
                m.Url = "https://catalog.s.download.windowsupdate.com/c/msdownload/update/software/updt/2023/09/microsoftedgeenterprisex86_860e34f30e167735cb30898672cfaa13ab5400a7.cab";
                m.OuterSize = 133506281;
                m.OuterSha256 = "55d5269edf6898d5512de58756903ccc3eca80244304870b7adc6dd1d2cc12f6";
                m.MsiName = "MicrosoftEdgeEnterpriseX86.msi";
                m.MsiSize = 133718016;
                m.MsiSha256 = "4d1bc96a037c8bb7498c5ea2a0c3e26de5b1eb3b073492a201bcb727b029d45a";
            }
            return m;
        }

        public static string DefaultCacheDir()
        {
            return Path.Combine(Path.GetTempPath(), "Agent2API-Setup");
        }

        public static bool IsOs64Bit()
        {
            try { if (Environment.Is64BitOperatingSystem) return true; } catch { }
            string a = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432");
            if (string.IsNullOrEmpty(a)) a = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
            return a != null && a.IndexOf("64", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string ResolveArch(string arch)
        {
            if (string.Equals(arch, "x86", StringComparison.OrdinalIgnoreCase)) return "x86";
            if (string.Equals(arch, "x64", StringComparison.OrdinalIgnoreCase)) return "x64";
            return IsOs64Bit() ? "x64" : "x86";
        }

        public static string GetInstalledVersion(string kind)
        {
            string guid = string.Equals(kind, "edge", StringComparison.OrdinalIgnoreCase) ? EDGE_GUID : WV2_GUID;
            string sub = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + guid;
            List<string> vals = new List<string>();

            RegistryView[] views = new RegistryView[] { RegistryView.Registry32, RegistryView.Registry64 };
            foreach (RegistryView view in views)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey k = baseKey.OpenSubKey(sub, false))
                    {
                        if (k != null)
                        {
                            object v = k.GetValue("pv");
                            if (v != null && !string.IsNullOrWhiteSpace(v.ToString())) vals.Add(v.ToString().Trim());
                        }
                    }
                }
                catch { }
            }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(sub, false))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("pv");
                        if (v != null && !string.IsNullOrWhiteSpace(v.ToString())) vals.Add(v.ToString().Trim());
                    }
                }
            }
            catch { }

            string best = "";
            Version bestVer = null;
            foreach (string s in vals)
            {
                Version cur;
                if (Version.TryParse(s, out cur))
                {
                    if (bestVer == null || cur > bestVer) { bestVer = cur; best = s; }
                }
                else if (best.Length == 0) best = s;
            }

            // 注册表缺失时尝试从主程序文件版本兜底（Edge）
            if (best.Length == 0 && guid == EDGE_GUID)
            {
                string[] dirs = new string[] {
                    Environment.GetEnvironmentVariable("ProgramFiles"),
                    Environment.GetEnvironmentVariable("ProgramFiles(x86)")
                };
                foreach (string d in dirs)
                {
                    if (string.IsNullOrEmpty(d)) continue;
                    string p = Path.Combine(d, @"Microsoft\Edge\Application\msedge.exe");
                    try
                    {
                        if (File.Exists(p)) { best = FileVersionInfo.GetVersionInfo(p).ProductVersion; break; }
                    }
                    catch { }
                }
            }
            return best;
        }

        public static ComponentInstallResult Run(ComponentInstallOptions opts, Action<string> log, Action<int> progress, Func<string, bool> confirm)
        {
            if (opts == null) opts = new ComponentInstallOptions();
            if (log == null) log = delegate(string s) { };
            if (progress == null) progress = delegate(int p) { };

            ComponentInstallResult result = new ComponentInstallResult();
            string kindName = string.Equals(opts.Kind, "edge", StringComparison.OrdinalIgnoreCase) ? "Edge 浏览器" : "WebView2 运行库";
            bool isEdge = string.Equals(opts.Kind, "edge", StringComparison.OrdinalIgnoreCase);

            try
            {
                EnableModernTls(log);

                string cacheDir = string.IsNullOrWhiteSpace(opts.CacheDir) ? DefaultCacheDir() : opts.CacheDir.Trim();
                Directory.CreateDirectory(cacheDir);

                string beforeVer = GetInstalledVersion(opts.Kind);
                log("当前已安装 " + kindName + " 版本：" + (beforeVer.Length > 0 ? beforeVer : "未安装"));

                if (beforeVer.Length > 0 && !opts.Force)
                {
                    if (confirm != null)
                    {
                        if (!confirm("检测到电脑已经安装了 " + kindName + "：\n当前版本 " + beforeVer + "\n\n是否仍要重新安装 / 覆盖安装？"))
                        {
                            result.Success = true;
                            result.Skipped = true;
                            result.VersionAfter = beforeVer;
                            result.Message = "已跳过安装，保留现有 " + kindName + "（版本 " + beforeVer + "）。";
                            log(result.Message);
                            progress(100);
                            return result;
                        }
                    }
                    else
                    {
                        result.Success = true;
                        result.Skipped = true;
                        result.VersionAfter = beforeVer;
                        result.Message = "已安装 " + kindName + "（版本 " + beforeVer + "），已跳过。如需强制重装请追加 /force:true。";
                        log(result.Message);
                        progress(100);
                        return result;
                    }
                }

                if (isEdge) InstallEdge(opts, cacheDir, log, progress, result);
                else InstallWv2(opts, cacheDir, log, progress, result);

                string afterVer = GetInstalledVersion(opts.Kind);
                result.VersionAfter = afterVer;
                log("安装后检测 " + kindName + " 版本：" + (afterVer.Length > 0 ? afterVer : "（未检测到）"));
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = kindName + " 安装未完成：" + ex.Message;
                log("[错误] " + ex.Message);
            }
            return result;
        }

        private static void InstallWv2(ComponentInstallOptions opts, string cacheDir, Action<string> log, Action<int> progress, ComponentInstallResult result)
        {
            string installerExe;
            string runArgs = string.IsNullOrWhiteSpace(opts.Wv2LocalArgs) ? "--msedgewebview --system-level" : opts.Wv2LocalArgs.Trim();

            if (!string.IsNullOrWhiteSpace(opts.LocalFile))
            {
                string lf = opts.LocalFile.Trim().Trim('"');
                if (!File.Exists(lf)) throw new InvalidOperationException("找不到指定的本地安装包：\n" + lf);
                if (!lf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("WebView2 本地安装包请选择 .exe 文件（若已有 MSI 请改用官方自动下载或对应命令）。");
                FileInfo fi = new FileInfo(lf);
                if (fi.Length < 1024 * 1024) throw new InvalidOperationException("所选文件体积异常（小于 1 MB），不是有效的 WebView2 安装器：\n" + lf);
                if (!HasMzHeader(lf)) throw new InvalidOperationException("所选文件不是有效的 Windows 可执行程序（缺少 MZ 头）：\n" + lf);
                CheckSignatureForLocalFile(lf, log);
                installerExe = lf;
                log("使用本地 WebView2 安装包：" + installerExe);
                log("执行参数：" + runArgs);
                progress(10);
            }
            else
            {
                string arch = ResolveArch(opts.Arch);
                PkgMeta m = GetWv2Meta(arch);
                log("已选择 WebView2 " + m.InnerName + "（架构 " + arch + "，Win7 最终支持版本 " + Wv2VersionLabel + "）。");

                string innerPath = Path.Combine(cacheDir, m.InnerName);
                bool useCachedInner = false;
                if (File.Exists(innerPath) && new FileInfo(innerPath).Length == m.InnerLength)
                {
                    log("发现已缓存的内嵌安装器，正在核对 SHA256…");
                    if (string.Equals(ComputeSha256(innerPath), m.InnerSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        useCachedInner = true;
                        log("缓存安装器 SHA256 校验一致，跳过下载（节省 138~150 MB 流量）。");
                    }
                    else
                    {
                        log("缓存安装器校验不一致，将重新准备。");
                        TryDelete(innerPath);
                    }
                }

                if (useCachedInner)
                {
                    installerExe = innerPath;
                    progress(60);
                }
                else
                {
                    string outerPath = Path.Combine(cacheDir, "wv2_109_official_outer_" + arch + ".exe");
                    DownloadVerified(m.Url, outerPath, m.OuterSize, m.OuterSha256, log, delegate(int p)
                    {
                        progress((int)(p * 0.65));
                    });
                    installerExe = innerPath;
                    ExtractEmbedded(outerPath, m.InnerOffset, m.InnerLength, installerExe, m.InnerSha256, log);
                    progress(75);
                    // 内嵌安装器已校验无误，删除外层冗余包节省磁盘空间
                    TryDelete(outerPath);
                }
                CheckSignaturePinned(installerExe, log);
            }

            log("即将以管理员权限静默安装（参数 " + runArgs + "），若弹出 UAC 授权框请点击“是”…");
            int rc = RunElevated(installerExe, runArgs, 20 * 60 * 1000, log, progress, 80, 18);
            log("WebView2 安装程序退出码：" + rc);

            string afterVer = GetInstalledVersion("wv2");
            if (afterVer.Length > 0)
            {
                result.Success = true;
                result.VersionAfter = afterVer;
                result.Message = "WebView2 运行库安装成功！\n\n当前版本：" + afterVer + "\n运行参数：" + runArgs;
                progress(100);
            }
            else
            {
                string tail = ReadInstallerLogTail();
                result.Success = false;
                result.Message = "WebView2 安装程序返回退出码 " + rc + "，未检测到已安装的 WebView2。"
                    + (rc == -1223 ? "\n原因：您在管理员授权（UAC）提示中点击了取消。" : "")
                    + (tail.Length > 0 ? "\n\n安装日志末尾：\n" + tail : "");
            }
        }

        private static void InstallEdge(ComponentInstallOptions opts, string cacheDir, Action<string> log, Action<int> progress, ComponentInstallResult result)
        {
            string msiPath = "";

            if (!string.IsNullOrWhiteSpace(opts.LocalFile))
            {
                string lf = opts.LocalFile.Trim().Trim('"');
                if (!File.Exists(lf)) throw new InvalidOperationException("找不到指定的本地 Edge 安装包：\n" + lf);
                CheckSignatureForLocalFile(lf, log);

                if (lf.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    msiPath = lf;
                    log("使用本地 Edge MSI：" + msiPath);
                }
                else if (lf.EndsWith(".cab", StringComparison.OrdinalIgnoreCase))
                {
                    msiPath = Path.Combine(cacheDir, "LocalEdge_" + DateTime.Now.ToString("HHmmss") + ".msi");
                    ExpandCab(lf, msiPath, log, progress);
                }
                else if (lf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    log("使用本地 Edge 安装器 EXE：" + lf);
                    int rcExe = RunElevated(lf, "/silent /install", 20 * 60 * 1000, log, progress, 10, 88);
                    log("Edge 安装器退出码：" + rcExe);
                    FinishEdge(result, rcExe, progress);
                    return;
                }
                else
                {
                    throw new InvalidOperationException("不支持的 Edge 安装包格式，请选择 .msi、.cab 或 .exe 文件。");
                }
            }
            else
            {
                string arch = ResolveArch(opts.Arch);
                PkgMeta m = GetEdgeMeta(arch);
                log("已选择 Edge 企业版离线包 " + m.MsiName + "（架构 " + arch + "，Win7 最终支持版本 109.0.1518.140）。");

                string cabPath = Path.Combine(cacheDir, "edge_109_official_" + arch + ".cab");
                DownloadVerified(m.Url, cabPath, m.OuterSize, m.OuterSha256, log, delegate(int p)
                {
                    progress((int)(p * 0.65));
                });
                msiPath = Path.Combine(cacheDir, m.MsiName);

                bool msiOk = false;
                if (File.Exists(msiPath) && new FileInfo(msiPath).Length == m.MsiSize)
                {
                    log("发现已解出的缓存 MSI，正在核对 SHA256…");
                    if (string.Equals(ComputeSha256(msiPath), m.MsiSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        msiOk = true;
                        log("缓存 MSI 校验一致，跳过解包。");
                    }
                }
                if (!msiOk)
                {
                    ExpandCab(cabPath, msiPath, log, progress);
                    if (new FileInfo(msiPath).Length != m.MsiSize || !string.Equals(ComputeSha256(msiPath), m.MsiSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("解出的 MSI 大小或 SHA256 与官方包不一致，请重试。");
                    log("MSI 完整性（大小 + SHA256）核对通过。");
                }
                progress(72);
            }

            string msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            string msiArgs = "/i " + Quote(msiPath) + (opts.Quiet ? " /qn /norestart" : " /passive /norestart");
            log("即将以管理员权限调用 Windows Installer 安装 Edge（" + (opts.Quiet ? "静默" : "被动进度条") + "模式），若弹出 UAC 提示请点击“是”…");
            int rc = RunElevated(msiexec, msiArgs, 20 * 60 * 1000, log, progress, 74, 24);
            log("msiexec 退出码：" + rc);
            FinishEdge(result, rc, progress);
        }

        private static void FinishEdge(ComponentInstallResult result, int rc, Action<int> progress)
        {
            string afterVer = GetInstalledVersion("edge");
            bool rcOk = (rc == 0 || rc == 3010);
            if (rcOk && afterVer.Length > 0)
            {
                result.Success = true;
                result.RebootRequired = (rc == 3010);
                result.VersionAfter = afterVer;
                result.Message = "Edge 浏览器安装成功！\n\n当前版本：" + afterVer
                    + (rc == 3010 ? "\n\n提示：安装程序返回 3010，建议稍后重启电脑以完成全部配置。" : "");
                progress(100);
            }
            else
            {
                result.Success = false;
                result.Message = "Edge 安装未完成（退出码 " + rc + "，当前检测版本 " + (afterVer.Length > 0 ? afterVer : "无") + "）。"
                    + (rc == 1603 ? "\n1603 常见原因：权限不足或系统组件服务异常，可尝试以管理员身份运行本工具后重试。" : "")
                    + (rc == -1223 ? "\n原因：您在管理员授权（UAC）提示中点击了取消。" : "");
            }
        }

        private static void ExpandCab(string cabPath, string msiOutPath, Action<string> log, Action<int> progress)
        {
            string expandExe = Path.Combine(Environment.SystemDirectory, "expand.exe");
            if (!File.Exists(expandExe)) expandExe = "expand.exe";

            TryDelete(msiOutPath);
            log("正在用系统 expand.exe 解出 MSI 文件（约 3~15 秒）…");
            ProcessStartInfo psi = new ProcessStartInfo(expandExe, Quote(cabPath) + " " + Quote(msiOutPath));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;

            using (Process p = Process.Start(psi))
            {
                if (!p.WaitForExit(180000))
                {
                    try { p.Kill(); } catch { }
                    throw new InvalidOperationException("expand.exe 解包 CAB 超时（超过 3 分钟）。");
                }
                if (p.ExitCode != 0)
                    throw new InvalidOperationException("expand.exe 解包失败，退出码：" + p.ExitCode);
            }
            if (!File.Exists(msiOutPath)) throw new InvalidOperationException("解包后未找到 MSI 文件：" + msiOutPath);
            if (!HasOleHeader(msiOutPath)) throw new InvalidOperationException("解出的文件不是有效的 MSI（缺少 D0CF11E0 头）。");
            log("解包完成：" + msiOutPath + "（" + new FileInfo(msiOutPath).Length + " 字节）");
        }

        private static int RunElevated(string exePath, string args, int timeoutMs, Action<string> log, Action<int> progress, int startPct, int spanPct)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exePath, args);
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            try
            {
                string dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
            }
            catch { }

            Process p;
            try
            {
                p = Process.Start(psi);
            }
            catch (Win32Exception wex)
            {
                if (wex.NativeErrorCode == 1223) return -1223;
                throw new InvalidOperationException("无法启动安装程序（错误 " + wex.NativeErrorCode + "）：" + wex.Message);
            }
            if (p == null) throw new InvalidOperationException("安装程序启动失败（Process.Start 返回空）。");

            using (p)
            {
                int pid = p.Id;
                log("安装进程已启动 PID=" + pid + "，等待其结束…");
                DateTime t0 = DateTime.Now;
                int lastLoggedSec = -10;
                while (!p.HasExited)
                {
                    int elapsed = (int)(DateTime.Now - t0).TotalSeconds;
                    if (elapsed - lastLoggedSec >= 10)
                    {
                        lastLoggedSec = elapsed;
                        log("安装进行中，已用时 " + elapsed + " 秒…");
                        int pct = startPct + Math.Min(spanPct, elapsed / 10);
                        progress(Math.Min(97, pct));
                    }
                    if (elapsed * 1000 > timeoutMs)
                    {
                        throw new InvalidOperationException("安装等待超时（超过 20 分钟），安装进程仍在运行，请检查桌面是否有安装窗口未关闭。");
                    }
                    System.Threading.Thread.Sleep(500);
                }
                try { p.WaitForExit(5000); } catch { }
                return p.ExitCode;
            }
        }

        private static void DownloadVerified(string url, string destFinal, long expectedSize, string expectedSha256, Action<string> log, Action<int> progress)
        {
            if (File.Exists(destFinal) && new FileInfo(destFinal).Length == expectedSize)
            {
                log("发现本地已下载的完整安装包，正在校验 SHA256…");
                string cachedHash = ComputeSha256(destFinal);
                if (string.Equals(cachedHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    log("缓存安装包校验通过，直接复用，无需重新下载：" + destFinal);
                    progress(100);
                    return;
                }
                log("本地缓存包校验不一致，删除后重新下载。");
                TryDelete(destFinal);
            }

            string partPath = destFinal + ".part";
            long startOffset = 0;
            if (File.Exists(partPath))
            {
                startOffset = new FileInfo(partPath).Length;
                if (startOffset >= expectedSize) { TryDelete(partPath); startOffset = 0; }
                else log("检测到未下载完的临时文件，尝试从断点继续（已下载 " + (startOffset / 1048576.0).ToString("F1") + " MB）…");
            }

            // Win7 原生 Schannel 不支持 AES-GCM，无法与新版 HTTPS CDN 握手；
            // 优先走微软官方 catalog.s（Fastly 高速节点）的 HTTP 源，再由精确 SHA256 + 微软签名校验保证内容绝对可信。
            Uri u = new Uri(url);
            string pathAndQuery = u.PathAndQuery;
            string cdnHost = u.Host;

            List<string[]> endpoints = new List<string[]>(); // [url, hostHeader]
            bool isWin7 = Environment.OSVersion.Version.Build <= 7601;
            if (cdnHost == "catalog.s.download.windowsupdate.com")
            {
                if (!isWin7)
                    endpoints.Add(new string[] { url, null });
                // 优选 Fastly 高速边缘节点（实测 6~7 MB/s，避免 DNS 轮询落到 50KB/s 慢节点）
                endpoints.Add(new string[] { "http://151.101.1.172" + pathAndQuery, cdnHost });
                endpoints.Add(new string[] { "http://146.75.114.172" + pathAndQuery, cdnHost });
                if (isWin7)
                    endpoints.Add(new string[] { url, null });
                endpoints.Add(new string[] { "http://" + cdnHost + pathAndQuery, null });
                endpoints.Add(new string[] { "http://download.windowsupdate.com" + pathAndQuery, null });
            }
            else
            {
                endpoints.Add(new string[] { url, null });
            }

            int maxAttempts = Math.Max(4, endpoints.Count);
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                string[] ep = endpoints[Math.Min(attempt - 1, endpoints.Count - 1)];
                string curUrl = ep[0];
                string hostHeader = ep[1];
                try
                {
                    string label = hostHeader != null ? (curUrl.Split('/')[2] + "（微软 CDN 高速节点）") : curUrl;
                    log("开始连接下载节点：" + label + "（下完后强制核对官方 SHA256）");
                    DownloadOnce(curUrl, hostHeader, partPath, expectedSize, startOffset, log, progress);
                    break;
                }
                catch (Exception ex)
                {
                    log("该节点本次下载未完成（" + ex.Message + "），准备切换节点/断点续传…");
                    if (attempt >= maxAttempts) throw;
                    if (File.Exists(partPath)) startOffset = new FileInfo(partPath).Length;
                    else startOffset = 0;
                    if (startOffset >= expectedSize) { TryDelete(partPath); startOffset = 0; }
                    System.Threading.Thread.Sleep(800);
                }
            }

            FileInfo doneInfo = new FileInfo(partPath);
            if (!doneInfo.Exists || doneInfo.Length != expectedSize)
            {
                throw new InvalidOperationException("下载文件大小不正确（期望 " + expectedSize + "，实际 " + (doneInfo.Exists ? doneInfo.Length : 0) + "），请重试。");
            }

            log("下载完成，正在计算 SHA256 校验完整性…");
            string hash = ComputeSha256(partPath);
            if (!string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(partPath);
                throw new InvalidOperationException("SHA256 校验失败（期望 " + expectedSha256 + "，实际 " + hash + "），已删除损坏文件。");
            }

            TryDelete(destFinal);
            File.Move(partPath, destFinal);
            log("SHA256 校验通过：" + destFinal);
            progress(100);
        }

        private static void DownloadOnce(string url, string hostHeader, string partPath, long expectedSize, long startOffset, Action<string> log, Action<int> progress)
        {
            HttpWebRequest req = null;
            HttpWebResponse resp = null;
            long existing = startOffset;

            req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = false;
            if (!string.IsNullOrEmpty(hostHeader)) req.Host = hostHeader;
            req.UserAgent = "Mozilla/5.0 (Windows NT 6.1) Agent2API-Setup";
            req.KeepAlive = false;
            try { req.Proxy = null; } catch { }
            if (startOffset > 0) req.AddRange(startOffset);

            resp = (HttpWebResponse)req.GetResponse();
            long totalToWrite;
            using (resp)
            {
                if (startOffset > 0 && resp.StatusCode != HttpStatusCode.PartialContent)
                {
                    log("服务器不支持断点续传，将从 0 重新下载。");
                    existing = 0;
                }
                long contentLen = resp.ContentLength; // -1 if unknown/chunked
                long fullLength = (existing > 0 && contentLen > 0) ? (existing + contentLen) : (contentLen > 0 ? contentLen : expectedSize);
                totalToWrite = fullLength > 0 ? fullLength : expectedSize;

                using (Stream input = resp.GetResponseStream())
                using (FileStream output = new FileStream(partPath, existing > 0 ? FileMode.OpenOrCreate : FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (existing > 0)
                    {
                        output.Seek(existing, SeekOrigin.Begin);
                        // 若之前残留超出部分先截断
                        output.SetLength(existing);
                    }
                    else
                    {
                        output.SetLength(0);
                    }

                    byte[] buf = new byte[256 * 1024];
                    long written = existing;
                    DateTime connStart = DateTime.Now;
                    DateTime lastReport = DateTime.MinValue;
                    DateTime lastWin = DateTime.Now;
                    long lastWinBytes = existing;
                    double winSpeedMBps = 0;

                    while (true)
                    {
                        int n = input.Read(buf, 0, buf.Length);
                        if (n <= 0)
                        {
                            if (written < expectedSize)
                                throw new IOException("连接提前关闭（已接收 " + written + " / " + expectedSize + " 字节）");
                            break;
                        }
                        output.Write(buf, 0, n);
                        written += n;

                        double winSec = (DateTime.Now - lastWin).TotalSeconds;
                        if (winSec >= 4.0)
                        {
                            winSpeedMBps = (written - lastWinBytes) / 1048576.0 / winSec;
                            lastWin = DateTime.Now;
                            lastWinBytes = written;

                            // 连接 8 秒后平均速度仍低于 120 KB/s，自动换下一个更快节点（已下载部分保留续传）
                            double totalConnSec = (DateTime.Now - connStart).TotalSeconds;
                            if (totalConnSec >= 8.0 && winSpeedMBps < 0.12)
                                throw new IOException("当前节点速度过慢（" + (winSpeedMBps * 1024).ToString("F0") + " KB/s）");
                        }

                        double sec = (DateTime.Now - lastReport).TotalSeconds;
                        if (sec >= 0.25)
                        {
                            lastReport = DateTime.Now;
                            int pct = totalToWrite > 0 ? (int)Math.Min(100, written * 100 / totalToWrite) : 0;
                            progress(pct);
                            if (winSec >= 1.5)
                            {
                                double dispSpeed = (written - lastWinBytes) / 1048576.0 / winSec;
                                log(string.Format(CultureInfo.InvariantCulture,
                                    "下载中 {0}%：{1:F1} / {2:F1} MB（{3:F1} MB/s）",
                                    pct, written / 1048576.0, totalToWrite / 1048576.0, dispSpeed));
                            }
                        }
                    }
                    output.Flush();
                }
            }
        }

        private static void ExtractEmbedded(string outerPath, long offset, long length, string destPath, string expectedSha256, Action<string> log)
        {
            log("正在从微软官方包内提取独立的 mini_installer 离线安装器…");
            log(string.Format(CultureInfo.InvariantCulture, "提取位置 offset={0}，长度={1} 字节。", offset, length));

            string tmp = destPath + ".tmp";
            TryDelete(tmp);
            using (FileStream src = new FileStream(outerPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                if (src.Length < offset + length)
                    throw new InvalidOperationException("外层官方包大小异常，无法定位内嵌安装器（文件可能损坏）。");
                src.Seek(offset, SeekOrigin.Begin);
                byte[] buf = new byte[1024 * 1024];
                long remaining = length;
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(buf.Length, remaining);
                    int n = src.Read(buf, 0, toRead);
                    if (n <= 0) throw new EndOfStreamException("提取内嵌安装器时提前到达文件末尾。");
                    dst.Write(buf, 0, n);
                    remaining -= n;
                }
                dst.Flush();
            }

            if (new FileInfo(tmp).Length != length) throw new InvalidOperationException("内嵌安装器提取长度不正确。");
            string h = ComputeSha256(tmp);
            if (!string.Equals(h, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(tmp);
                throw new InvalidOperationException("提取出的安装器 SHA256 校验失败（" + h + "），已删除。");
            }
            if (!HasMzHeader(tmp)) { TryDelete(tmp); throw new InvalidOperationException("提取出的内容不是 PE 可执行文件。"); }

            TryDelete(destPath);
            File.Move(tmp, destPath);
            log("提取成功并通过 SHA256 校验：" + destPath);
        }

        private static void CheckSignaturePinned(string path, Action<string> log)
        {
            string sigInfo;
            bool subjectMs = IsMicrosoftSubject(path, out sigInfo);
            long trustRc = WinVerifyTrustFile(path);
            if (trustRc == 0 && subjectMs)
            {
                log("微软 Authenticode 数字签名校验通过（" + sigInfo + "）。");
            }
            else
            {
                // 文件已通过精确字节数 + SHA256 钉扎校验，签名信任失败通常源于系统缺少 SHA-2 根证书补丁
                log("[提示] 数字签名链校验返回 0x" + trustRc.ToString("X8") + "（签名主体：" + sigInfo + "）。");
                log("本文件已通过微软官方包精确字节数 + SHA256 双重核对，文件内容确为微软原版；若系统未安装 KB4474419 / KB4490628，部分 Win7 系统可能提示证书链警告。");
            }
        }

        private static void CheckSignatureForLocalFile(string path, Action<string> log)
        {
            string sigInfo;
            bool subjectMs = IsMicrosoftSubject(path, out sigInfo);
            long trustRc = WinVerifyTrustFile(path);
            if (trustRc == 0 && subjectMs)
            {
                log("本地安装包微软数字签名校验通过（" + sigInfo + "）。");
                return;
            }
            log("[警告] 本地文件签名验证未完全通过（WinVerifyTrust=0x" + trustRc.ToString("X8") + "，签名信息=" + sigInfo + "）。");
            // 本地文件仍允许继续，但提醒用户来源需可信
        }

        private static bool IsMicrosoftSubject(string path, out string info)
        {
            try
            {
                X509Certificate cert = X509Certificate.CreateFromSignedFile(path);
                info = cert != null ? cert.Subject : "(无签名)";
                return info.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception ex)
            {
                info = "(读取签名失败: " + ex.Message + ")";
                return false;
            }
        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static void EnableModernTls(Action<string> log)
        {
            try
            {
                // Tls1.2 = 3072, Tls1.1 = 768
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            }
            catch (Exception ex)
            {
                log("[提示] 启用 TLS 1.2 时遇到提示：" + ex.Message);
            }
            try { ServicePointManager.Expect100Continue = false; } catch { }
            try { ServicePointManager.DefaultConnectionLimit = 4; } catch { }
        }

        private static string ReadInstallerLogTail()
        {
            try
            {
                string p = Path.Combine(Path.GetTempPath(), "msedge_installer.log");
                if (!File.Exists(p)) return "";
                string[] lines = File.ReadAllLines(p, Encoding.Default);
                List<string> errs = new List<string>();
                foreach (string l in lines)
                {
                    if (l.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0)
                        errs.Add(l);
                }
                List<string> src = errs.Count > 0 ? errs : new List<string>(lines);
                StringBuilder sb = new StringBuilder();
                int start = Math.Max(0, src.Count - 4);
                for (int i = start; i < src.Count; i++)
                {
                    string s = src[i];
                    if (s.Length > 240) s = s.Substring(s.Length - 240);
                    sb.AppendLine(s);
                }
                return sb.ToString().Trim();
            }
            catch { return ""; }
        }

        private static string Quote(string s)
        {
            return "\"" + (s ?? "").Replace("\"", "") + "\"";
        }

        private static bool HasMzHeader(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    return fs.Length >= 2 && fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
                }
            }
            catch { return false; }
        }

        private static bool HasOleHeader(string path)
        {
            byte[] want = new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 8) return false;
                    for (int i = 0; i < 8; i++) if (fs.ReadByte() != want[i]) return false;
                    return true;
                }
            }
            catch { return false; }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        #region WinVerifyTrust P/Invoke

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, IntPtr pWVTData);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public int cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public int cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPCallbackData;
            public int dwUIChoice;           // WTD_UI_NONE = 2
            public int fdwRevocationChecks;  // WTD_REVOKE_NONE = 0
            public int dwUnionChoice;        // WTD_CHOICE_FILE = 1
            public IntPtr pFile;
            public int dwStateAction;        // WTD_STATEACTION_IGNORE = 0
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public int dwProvFlags;          // WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000 (避免联网 CRL 卡顿)
            public int dwUIContext;
        }

        private static long WinVerifyTrustFile(string path)
        {
            IntPtr hFileInfo = IntPtr.Zero;
            IntPtr hData = IntPtr.Zero;
            try
            {
                WINTRUST_FILE_INFO fi = new WINTRUST_FILE_INFO();
                fi.cbStruct = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
                fi.pcwszFilePath = path;
                fi.hFile = IntPtr.Zero;
                fi.pgKnownSubject = IntPtr.Zero;
                hFileInfo = Marshal.AllocHGlobal(fi.cbStruct);
                Marshal.StructureToPtr(fi, hFileInfo, false);

                WINTRUST_DATA wd = new WINTRUST_DATA();
                wd.cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA));
                wd.dwUIChoice = 2;
                wd.fdwRevocationChecks = 0;
                wd.dwUnionChoice = 1;
                wd.pFile = hFileInfo;
                wd.dwStateAction = 0;
                wd.dwProvFlags = 0x00001000; // WTD_CACHE_ONLY_URL_RETRIEVAL
                wd.dwUIContext = 0;
                hData = Marshal.AllocHGlobal(wd.cbStruct);
                Marshal.StructureToPtr(wd, hData, false);

                Guid action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
                int rc = WinVerifyTrust(IntPtr.Zero, ref action, hData);
                return (long)rc & 0xFFFFFFFFL;
            }
            catch
            {
                return -1;
            }
            finally
            {
                if (hData != IntPtr.Zero) Marshal.FreeHGlobal(hData);
                if (hFileInfo != IntPtr.Zero) Marshal.FreeHGlobal(hFileInfo);
            }
        }

        #endregion
    }
}
