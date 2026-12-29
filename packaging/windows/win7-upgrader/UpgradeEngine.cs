using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace Agent2ApiUpgrader
{
    public class UpgradeOptions
    {
        public string PackagePath = "";
        public string TargetDir = "";
        public bool KeepData = true;
        public bool AutoStart = true;
        public string OldDataSourceDir = "";
        public string SelfPath = "";
    }

    public class UpgradeResult
    {
        public bool Success;
        public bool NeedsAdmin;
        public string Message = "";
        public string BackupDir = "";
        public string TargetDir = "";
        public int FilesCopied;
        public bool ServiceStarted;
        public bool ProcessStarted;
    }

    public class PackageInfo
    {
        public string SourcePath = "";
        public string ResolvedRoot = "";
        public string RootPrefixInZip = "";
        public bool IsZip;
        public string Arch = "unknown";
        public long ExeSize;
        public int FileCount;
        public string Summary = "";
    }

    internal class ZipExeCandidate
    {
        public string Prefix;
        public string Arch;
        public int Depth;
        public long Size;
    }

    public static class UpgradeEngine
    {
        public class EngineException : Exception
        {
            public EngineException(string message) : base(message) { }
            public EngineException(string message, Exception inner) : base(message, inner) { }
        }

        private const string ExeName = "agent2api-server.exe";
        private const string ShimName = "api-ms-win-core-winrt-error-l1-1-0.dll";
        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private static string QueryProcessImagePath(int pid)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h == IntPtr.Zero) return null;
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref size)) return sb.ToString();
                return null;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (h != IntPtr.Zero) CloseHandle(h);
            }
        }

        /// <summary>
        /// 支持传入：旧程序根目录（内含 data 子目录）、data 目录本身、或上一级目录。
        /// 返回解析出的 data 目录完整路径；找不到返回 ""。
        /// </summary>
        public static string ResolveOldDataDir(string selectedPath)
        {
            if (string.IsNullOrWhiteSpace(selectedPath)) return "";
            try
            {
                string dir = NormalizeDir(selectedPath.Trim().Trim('"'));
                if (!Directory.Exists(dir)) return "";

                if (LooksLikeDataDir(dir)) return dir;
                string childData = Path.Combine(dir, "data");
                if (Directory.Exists(childData) && LooksLikeDataDir(childData)) return childData;

                // 再往下找一层（例如选中了解压目录的外层）
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    try
                    {
                        string subData = Path.Combine(sub, "data");
                        if (Directory.Exists(subData) && LooksLikeDataDir(subData)) return subData;
                        if (LooksLikeDataDir(sub)) return sub;
                    }
                    catch { }
                }
            }
            catch { }
            return "";
        }

        private static bool LooksLikeDataDir(string dir)
        {
            try
            {
                return File.Exists(Path.Combine(dir, "agent2api.db"))
                    || File.Exists(Path.Combine(dir, "account.key"))
                    || Directory.Exists(Path.Combine(dir, "plugins"));
            }
            catch { return false; }
        }

        // ---------- 通用工具 ----------

        public static string NormalizeDir(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            return Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
        }

        public static string GetTargetExePath(string targetDir)
        {
            return Path.Combine(NormalizeDir(targetDir), ExeName);
        }

        public static string GetExeArch(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return "unknown";
                using (FileStream fs = File.OpenRead(exePath))
                    return GetExeArchFromStream(fs);
            }
            catch
            {
                return "unknown";
            }
        }

        public static string GetExeArchFromStream(Stream stream)
        {
            try
            {
                byte[] buf = new byte[65536];
                int total = 0;
                while (total < buf.Length)
                {
                    int n = stream.Read(buf, total, buf.Length - total);
                    if (n <= 0) break;
                    total += n;
                }
                if (total < 0x40 || buf[0] != 'M' || buf[1] != 'Z') return "unknown";
                int peOffset = BitConverter.ToInt32(buf, 0x3C);
                if (peOffset <= 0 || peOffset + 6 > total) return "unknown";
                if (buf[peOffset] != 'P' || buf[peOffset + 1] != 'E') return "unknown";
                ushort machine = BitConverter.ToUInt16(buf, peOffset + 4);
                if (machine == 0x14C) return "x86";
                if (machine == 0x8664) return "x64";
                return "unknown";
            }
            catch
            {
                return "unknown";
            }
        }

        public static string GetSha256(string filePath)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(filePath))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static string AutoDetectTargetDir()
        {
            // 1. 正在运行的 agent2api-server.exe 所在目录
            try
            {
                foreach (KeyValuePair<int, string> p in FindAllAgentProcesses())
                {
                    if (string.IsNullOrEmpty(p.Value)) continue;
                    string dir = Path.GetDirectoryName(p.Value);
                    if (dir != null && File.Exists(Path.Combine(dir, ExeName)))
                        return dir;
                }
            }
            catch { }

            // 2. 桌面常见路径
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string[] guesses = new string[]
            {
                Path.Combine(desk, @"Agent2API-Win7-SP1-x86\agent2api-server-win7-x86"),
                Path.Combine(desk, "agent2api-server-win7-x86"),
                @"C:\Users\admin\Desktop\Agent2API-Win7-SP1-x86\agent2api-server-win7-x86",
                @"C:\Agent2API"
            };
            foreach (string g in guesses)
            {
                if (File.Exists(Path.Combine(g, ExeName))) return g;
            }

            // 3. 当前 exe 所在目录（若里面已有 data）
            try
            {
                string selfDir = Path.GetDirectoryName(typeof(UpgradeEngine).Assembly.Location);
                if (selfDir != null && File.Exists(Path.Combine(selfDir, ExeName))) return selfDir;
            }
            catch { }

            return "";
        }

        // ---------- 包检查 ----------

        public static PackageInfo InspectPackage(string packagePath, string targetDirForHint)
        {
            if (string.IsNullOrWhiteSpace(packagePath))
                throw new EngineException("请先选择升级包（解压后的文件夹或 zip 压缩包）。");

            packagePath = Path.GetFullPath(packagePath.Trim().Trim('"'));
            PackageInfo info = new PackageInfo { SourcePath = packagePath };

            string targetArch = GetExeArch(GetTargetExePath(targetDirForHint ?? ""));
            string preferredArch = targetArch == "unknown" ? "x86" : targetArch;

            if (Directory.Exists(packagePath))
            {
                info.IsZip = false;
                string root = FindPackageRootInDir(packagePath, preferredArch);
                if (root == null)
                    throw new EngineException("所选文件夹里找不到 " + ExeName + "，不是有效的解压后升级包：\n" + packagePath);
                info.ResolvedRoot = root;
                string exePath = Path.Combine(root, ExeName);
                info.ExeSize = new FileInfo(exePath).Length;
                info.Arch = GetExeArch(exePath);
                info.FileCount = CountSourceFiles(root);
                info.Summary = string.Format("文件夹升级包 | 架构: {0} | 主程序: {1:N1} MB | 文件数: {2}\n识别到的包根目录: {3}",
                    info.Arch, info.ExeSize / 1048576.0, info.FileCount, root);
                return info;
            }

            if (File.Exists(packagePath) && packagePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                info.IsZip = true;
                List<ZipExeCandidate> candidates = new List<ZipExeCandidate>();
                using (ZipArchive za = ZipFile.OpenRead(packagePath))
                {
                    foreach (ZipArchiveEntry entry in za.Entries)
                    {
                        string full = entry.FullName.Replace('\\', '/');
                        if (!full.Equals(ExeName, StringComparison.OrdinalIgnoreCase)
                            && !full.EndsWith("/" + ExeName, StringComparison.OrdinalIgnoreCase)) continue;
                        string prefix = full.Substring(0, full.Length - ExeName.Length);
                        ZipExeCandidate c = new ZipExeCandidate
                        {
                            Prefix = prefix,
                            Arch = ReadZipEntryArch(entry),
                            Depth = full.Split('/').Length,
                            Size = entry.Length
                        };
                        candidates.Add(c);
                    }

                    if (candidates.Count == 0)
                        throw new EngineException("ZIP 里没有找到 " + ExeName + "，不是有效的 Agent2API 升级包：\n" + packagePath);

                    ZipExeCandidate best = PickBestZipCandidate(candidates, preferredArch);
                    info.RootPrefixInZip = best.Prefix;
                    info.Arch = best.Arch == "unknown" ? preferredArch : best.Arch;
                    info.ExeSize = best.Size;

                    int fileCount = 0;
                    foreach (ZipArchiveEntry entry in za.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string full = entry.FullName.Replace('\\', '/');
                        if (full.StartsWith(info.RootPrefixInZip, StringComparison.OrdinalIgnoreCase))
                        {
                            string rel = full.Substring(info.RootPrefixInZip.Length);
                            if (rel.StartsWith("data/", StringComparison.OrdinalIgnoreCase)) continue;
                            if (rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                            fileCount++;
                        }
                    }
                    info.FileCount = fileCount;
                    string innerNote = info.RootPrefixInZip.Length > 0
                        ? ("\n包内子目录: " + info.RootPrefixInZip + (candidates.Count > 1 ? "（已从合并包中自动挑选匹配架构）" : ""))
                        : "";
                    info.Summary = string.Format("ZIP 升级包 | 架构: {0} | 主程序: {1:N1} MB | 将写入文件数: {2}{3}",
                        info.Arch, info.ExeSize / 1048576.0, info.FileCount, innerNote);
                }
                return info;
            }

            throw new EngineException("升级包路径不存在，或不是 .zip 压缩包：\n" + packagePath);
        }

        private static string ReadZipEntryArch(ZipArchiveEntry entry)
        {
            try
            {
                using (Stream s = entry.Open())
                    return GetExeArchFromStream(s);
            }
            catch
            {
                return "unknown";
            }
        }

        private static ZipExeCandidate PickBestZipCandidate(List<ZipExeCandidate> list, string preferredArch)
        {
            ZipExeCandidate best = null;
            int bestScore = int.MinValue;
            foreach (ZipExeCandidate c in list)
            {
                int score = 0;
                if (c.Arch == preferredArch) score += 100;
                if (c.Prefix.IndexOf("win7-" + preferredArch, StringComparison.OrdinalIgnoreCase) >= 0) score += 20;
                // 优先选浅层路径、非打包合并层的路径（合并包里 x86/x64 平级，已靠架构分数区分）
                score -= c.Depth;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }
            return best;
        }

        private static string FindPackageRootInDir(string startDir, string preferredArch)
        {
            List<string> found = new List<string>();
            Queue<KeyValuePair<string, int>> q = new Queue<KeyValuePair<string, int>>();
            q.Enqueue(new KeyValuePair<string, int>(startDir, 0));
            int visited = 0;
            while (q.Count > 0)
            {
                KeyValuePair<string, int> item = q.Dequeue();
                string dir = item.Key;
                int depth = item.Value;
                if (++visited > 300) break;
                try
                {
                    if (File.Exists(Path.Combine(dir, ExeName))) found.Add(dir);
                    if (depth >= 3) continue;
                    foreach (string sub in Directory.GetDirectories(dir))
                    {
                        string name = Path.GetFileName(sub);
                        if (name.StartsWith(".", StringComparison.Ordinal) || name.Equals("data", StringComparison.OrdinalIgnoreCase))
                            continue;
                        q.Enqueue(new KeyValuePair<string, int>(sub, depth + 1));
                    }
                }
                catch { }
            }
            if (found.Count == 0) return null;

            string best = null;
            int bestScore = int.MinValue;
            foreach (string d in found)
            {
                int score = 0;
                string arch = GetExeArch(Path.Combine(d, ExeName));
                if (arch == preferredArch) score += 100;
                if (Path.GetFileName(d).IndexOf("win7-" + preferredArch, StringComparison.OrdinalIgnoreCase) >= 0) score += 20;
                score -= d.Length / 10;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = d;
                }
            }
            return best;
        }

        private static int CountSourceFiles(string root)
        {
            int count = 0;
            foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(root.Length).TrimStart('\\', '/');
                string firstSeg = rel.Split('\\', '/')[0];
                if (firstSeg.Equals("data", StringComparison.OrdinalIgnoreCase)) continue;
                if (f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                count++;
            }
            return count;
        }

        // ---------- 主升级流程 ----------

        public static UpgradeResult Run(UpgradeOptions opts, Action<string> log, Action<int> progress)
        {
            if (log == null) log = delegate { };
            if (progress == null) progress = delegate { };

            UpgradeResult result = new UpgradeResult();
            string tempExtractDir = null;

            try
            {
                progress(2);
                string targetDir = NormalizeDir(opts.TargetDir);
                result.TargetDir = targetDir;
                if (string.IsNullOrEmpty(targetDir) || targetDir.Length <= 3)
                    throw new EngineException("目标目录无效：" + targetDir);
                if (!Directory.Exists(targetDir))
                    throw new EngineException("旧程序目录不存在：\n" + targetDir);
                string targetExe = Path.Combine(targetDir, ExeName);
                if (!File.Exists(targetExe))
                    throw new EngineException("目标目录里没有 " + ExeName + "，请选择正确的旧程序目录：\n" + targetDir);

                log("旧程序目录：" + targetDir);

                log("正在检查升级包…");
                PackageInfo info = InspectPackage(opts.PackagePath, targetDir);
                log(info.Summary);
                progress(8);

                // 架构匹配检查
                string targetArch = GetExeArch(targetExe);
                string srcArch = info.Arch == "unknown" ? targetArch : info.Arch;
                if (targetArch != "unknown" && srcArch != "unknown" && targetArch != srcArch)
                {
                    throw new EngineException(string.Format(
                        "架构不匹配！\n旧程序目录是 {0}，而选择的升级包是 {1}。\n请选择与旧程序相同架构的升级包（例如旧目录名含 x86 就选 x86 包），避免升级后无法运行。",
                        targetArch, srcArch));
                }

                // 准备源目录（文件夹直接用；ZIP 解压到临时目录）
                string srcDir;
                if (info.IsZip)
                {
                    tempExtractDir = Path.Combine(Path.GetTempPath(), "Agent2API-Upgrade-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tempExtractDir);
                    log("正在解压 ZIP 升级包到临时目录…");
                    int extracted = ExtractZipSubset(info.SourcePath, info.RootPrefixInZip, tempExtractDir, log, progress, 10, 26);
                    srcDir = tempExtractDir;
                    if (!File.Exists(Path.Combine(srcDir, ExeName)))
                        throw new EngineException("ZIP 解压后未找到主程序文件，解压不完整。");
                    log(string.Format("ZIP 解压完成（共解压 {0} 个文件）", extracted));
                }
                else
                {
                    srcDir = info.ResolvedRoot;
                    // 防止用户把旧目录本身误选为升级源
                    if (string.Equals(NormalizeDir(srcDir), targetDir, StringComparison.OrdinalIgnoreCase))
                        throw new EngineException("升级包来源与要升级的旧目录是同一个文件夹，请重新选择新解压出来的升级包目录。");
                    progress(26);
                }

                // 解析外部旧数据源（如果指定了“从旧程序文件夹读取数据”）
                string importDataDir = "";
                string importRootDir = "";
                if (!string.IsNullOrWhiteSpace(opts.OldDataSourceDir))
                {
                    importDataDir = ResolveOldDataDir(opts.OldDataSourceDir);
                    if (string.IsNullOrEmpty(importDataDir))
                    {
                        throw new EngineException("从旧程序文件夹读取数据失败：在该路径下没有找到有效的 data（需要含 agent2api.db 或 account.key）：\n" + opts.OldDataSourceDir);
                    }
                    string targetDataDirCheck = NormalizeDir(Path.Combine(targetDir, "data"));
                    if (string.Equals(NormalizeDir(importDataDir), targetDataDirCheck, StringComparison.OrdinalIgnoreCase))
                    {
                        log("指定读取数据的旧目录与目标目录相同，按保留原 data 处理。");
                        importDataDir = "";
                        opts.KeepData = true;
                    }
                    else
                    {
                        string oldRoot = Path.GetDirectoryName(importDataDir);
                        importRootDir = oldRoot ?? importDataDir;
                        log("→ 将从指定旧目录读取数据并导入到升级目录：");
                        log("  源 data：" + importDataDir);
                        if (Path.Combine(importDataDir, "agent2api.db") != null && File.Exists(Path.Combine(importDataDir, "agent2api.db")))
                            log("  检测到账号数据库 agent2api.db 和密钥 account.key（" + (File.Exists(Path.Combine(importDataDir, "account.key")) ? "有" : "无") + "）");
                    }
                }

                // 记录升级前数据指纹用于事后校验
                string keyPath = Path.Combine(targetDir, "data", "account.key");
                string dbPath = Path.Combine(targetDir, "data", "agent2api.db");
                string keyHashBefore = File.Exists(keyPath) ? GetSha256(keyPath) : null;
                bool hadDb = File.Exists(dbPath);
                long dbSizeBefore = hadDb ? new FileInfo(dbPath).Length : 0;
                string importKeyHashBefore = "";
                string importDbPathForHash = "";

                // 1. 停止相关进程与服务
                log("→ 正在检查并停止运行中的旧进程 / Windows 服务…");
                List<string> targetServices = FindServicesForTarget(targetDir);
                bool serviceWasRunning = false;
                foreach (string svcName in targetServices)
                {
                    try
                    {
                        using (ServiceController sc = new ServiceController(svcName))
                        {
                            ServiceControllerStatus st = sc.Status;
                            if (st == ServiceControllerStatus.Running || st == ServiceControllerStatus.StartPending)
                            {
                                serviceWasRunning = true;
                                log("  停止服务 " + svcName + "…");
                                sc.Stop();
                                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        log("  停止服务时提示（将继续终止进程）：" + ex.Message);
                    }
                }

                List<KeyValuePair<int, string>> running = FindProcessesUnderDir(targetDir);
                bool anyProcWasRunning = running.Count > 0 || serviceWasRunning;
                foreach (KeyValuePair<int, string> p in running)
                {
                    log(string.Format("  终止进程 PID {0}（{1}）", p.Key, p.Value));
                    KillProcessTree(p.Key);
                }
                Thread.Sleep(1500);

                // 源旧目录只读不写：不改动其任何文件，也不终止源目录下正在运行的进程（避免影响用户仍在使用的旧程序）。
                // 若存在 SQLite 的 -wal / -journal 临时文件，会随 data 一起复制，下次打开数据库时由 SQLite 自动恢复一致性。
                if (importDataDir.Length > 0)
                {
                    // 记录源 account.key 指纹用于复制后校验（源 key 复制前后不应被本工具改动）
                    string ik = Path.Combine(importDataDir, "account.key");
                    string idb = Path.Combine(importDataDir, "agent2api.db");
                    if (File.Exists(ik)) importKeyHashBefore = GetSha256(ik);
                    if (File.Exists(idb)) importDbPathForHash = idb;
                }

                // 确认目标进程已退出
                for (int round = 0; round < 3; round++)
                {
                    running = FindProcessesUnderDir(targetDir);
                    if (running.Count == 0) break;
                    foreach (KeyValuePair<int, string> p in running)
                    {
                        log(string.Format("  进程 PID {0} 仍在运行，再次终止…", p.Key));
                        KillProcessTree(p.Key);
                    }
                    Thread.Sleep(1500);
                }
                running = FindProcessesUnderDir(targetDir);
                if (running.Count > 0)
                {
                    List<string> pids = new List<string>();
                    foreach (KeyValuePair<int, string> p in running) pids.Add(p.Key.ToString());
                    result.NeedsAdmin = true;
                    throw new EngineException("以下旧进程未能终止（PID: " + string.Join(", ", pids.ToArray()) + "）。\n可能是权限不足，请以管理员身份运行本工具后再试。");
                }

                // 预检主程序文件是否仍被独占占用（例如会话 0 / 系统权限进程，普通权限下既查不到路径也杀不掉）。
                // 在备份和覆盖任何文件之前先发现，避免半途写入失败。
                string targetMainExe = Path.Combine(targetDir, ExeName);
                if (File.Exists(targetMainExe) && IsFileLockedExclusive(targetMainExe))
                {
                    result.NeedsAdmin = true;
                    throw new EngineException("目标主程序 agent2api-server.exe 仍被正在运行的进程占用。\n可能是其他桌面会话、Windows 服务或高权限进程在运行，当前普通权限无法自动关闭它们。\n（旧目录尚未做任何修改，请使用管理员权限重新运行升级工具）。");
                }
                log("所有占用目标目录的进程均已停止（主程序文件占用预检通过）。");
                progress(35);

                // 2. 完整备份旧目录（未备份成功绝不改旧文件）
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                string backupDir = CreateBackupDirectory(targetDir, stamp);
                result.BackupDir = backupDir;
                log("→ 正在完整备份旧目录到：");
                log("  " + backupDir);
                int backedUp = CopyDirectoryFull(targetDir, backupDir, progress, 35, 58);
                log(string.Format("  已备份 {0} 个文件。", backedUp));

                if (hadDb)
                {
                    string backupDb = Path.Combine(backupDir, "data", "agent2api.db");
                    if (!File.Exists(backupDb) || new FileInfo(backupDb).Length != dbSizeBefore)
                    {
                        throw new EngineException("备份数据校验未通过（数据库副本大小不一致），已中止升级，旧目录尚未被覆盖。");
                    }
                }

                string infoTxt = "Agent2API 升级前自动备份\r\n"
                    + "备份时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n"
                    + "原目录: " + targetDir + "\r\n"
                    + "升级包: " + opts.PackagePath + "\r\n"
                    + "保留登录与设置: " + (opts.KeepData ? "是" : "否（原 data 已备份到此处后才清空）") + "\r\n"
                    + "恢复方法: 停止程序后，把本目录下的 data、ui、agent2api-server.exe 等复制回原目录即可回滚。\r\n";
                File.WriteAllText(Path.Combine(backupDir, "backup-info.txt"), infoTxt, new UTF8Encoding(true));
                progress(58);

                // 3. 替换程序文件（保留或清空 data）
                log("→ 正在写入新版程序文件…");
                string selfFull = string.IsNullOrEmpty(opts.SelfPath) ? "" : Path.GetFullPath(opts.SelfPath);
                int copied = ReplaceProgramFiles(srcDir, targetDir, selfFull, progress, 58, 82, log);
                result.FilesCopied = copied;

                if (importDataDir.Length > 0)
                {
                    string targetData = Path.Combine(targetDir, "data");
                    log("→ 正在把指定旧目录的数据复制到升级目录…");
                    if (Directory.Exists(targetData)) DeleteDirRobust(targetData);
                    int dataFiles = CopyDataDirectory(importDataDir, targetData, log);
                    log(string.Format("  已导入 {0} 个数据文件（源旧目录未做任何修改）。", dataFiles));

                    // 立即校验导入的数据与源一致
                    if (importDbPathForHash.Length > 0)
                    {
                        string dstDb = Path.Combine(targetData, "agent2api.db");
                        if (!File.Exists(dstDb) || new FileInfo(dstDb).Length != new FileInfo(importDbPathForHash).Length)
                            throw new EngineException("导入的账号数据库文件大小与源不一致，请检查磁盘空间。");
                    }
                    if (importKeyHashBefore.Length > 0)
                    {
                        string dstKey = Path.Combine(targetData, "account.key");
                        if (!File.Exists(dstKey) || !string.Equals(GetSha256(dstKey), importKeyHashBefore, StringComparison.OrdinalIgnoreCase))
                            throw new EngineException("导入的密钥文件 account.key 与源不一致。");
                    }
                    log("  导入数据的 account.key / 数据库完整性校验通过。");
                }
                else if (!opts.KeepData)
                {
                    string targetData = Path.Combine(targetDir, "data");
                    if (Directory.Exists(targetData))
                    {
                        log("→ 未勾选“保留登录与设置”，正在清空旧 data（已完整备份在上面目录）…");
                        DeleteDirRobust(targetData);
                    }
                    log("  旧 data 已清空，下次启动将重新初始化账号与设置。");
                }
                else
                {
                    log("→ 已保留原 data 目录（登录账号、API Key、设置、已装插件不变）。");
                }

                // 4. 完整性校验
                progress(86);
                log("→ 正在校验主程序与数据完整性…");
                string dstHash = GetSha256(Path.Combine(targetDir, ExeName));
                string srcHash = GetSha256(Path.Combine(srcDir, ExeName));
                if (!string.Equals(dstHash, srcHash, StringComparison.OrdinalIgnoreCase))
                    throw new EngineException("主程序替换后校验不一致（SHA256 不同），请检查磁盘空间或权限，必要时从备份目录恢复。");
                log("  主程序 SHA256 校验一致（" + srcHash.Substring(0, 16) + "…）");

                if (importDataDir.Length == 0 && opts.KeepData)
                {
                    if (hadDb && !File.Exists(dbPath))
                        throw new EngineException("升级后未找到原数据库文件，请从备份目录恢复 data。");
                    if (keyHashBefore != null)
                    {
                        if (!File.Exists(keyPath) || !string.Equals(GetSha256(keyPath), keyHashBefore, StringComparison.OrdinalIgnoreCase))
                            throw new EngineException("密钥文件 account.key 发生变化，请检查 data 目录权限。");
                        log("  account.key 与升级前完全一致。");
                    }
                }

                // 5. 重新启动
                progress(93);
                if (opts.AutoStart)
                {
                    log("→ 正在按原方式启动程序…");
                    if (targetServices.Count > 0)
                    {
                        foreach (string svcName in targetServices)
                        {
                            try
                            {
                                using (ServiceController sc = new ServiceController(svcName))
                                {
                                    if (sc.Status != ServiceControllerStatus.Running)
                                    {
                                        sc.Start();
                                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(45));
                                    }
                                }
                                result.ServiceStarted = true;
                                log("  Windows 服务 " + svcName + " 已启动。");
                            }
                            catch (Exception ex)
                            {
                                log("  服务启动未完成（可手动在 services.msc 检查）：" + ex.Message);
                            }
                        }
                    }
                    else
                    {
                        try
                        {
                            string startBat = Path.Combine(targetDir, "START.bat");
                            ProcessStartInfo psi;
                            if (File.Exists(startBat))
                            {
                                psi = new ProcessStartInfo(startBat) { WorkingDirectory = targetDir, UseShellExecute = true };
                            }
                            else
                            {
                                psi = new ProcessStartInfo(Path.Combine(targetDir, ExeName)) { WorkingDirectory = targetDir, UseShellExecute = true };
                            }
                            Process p = Process.Start(psi);
                            result.ProcessStarted = true;
                            log("  已通过 " + (File.Exists(startBat) ? "START.bat" : ExeName) + " 启动（启动器 PID " + (p != null ? p.Id.ToString() : "?") + "）。");
                        }
                        catch (Exception ex)
                        {
                            log("  自动启动未完成，请稍后手动双击 START.bat：" + ex.Message);
                        }
                    }
                }
                else
                {
                    log("→ 按选项未自动启动，稍后可手动运行 START.bat。");
                }

                progress(100);
                string tip = (File.Exists(Path.Combine(targetDir, "START.bat")) ? "管理面板默认地址：http://127.0.0.1:3065/\n" : "")
                    + "如浏览器仍打开着旧页面，请按 Ctrl+F5 强制刷新。";
                string dataResultText = importDataDir.Length > 0
                    ? "已从指定旧文件夹导入登录与设置数据\n"
                    : (opts.KeepData ? "登录与设置：已保留原 data\n" : "登录与设置：已重置（原数据已备份）\n");
                result.Message = "升级成功！\n\n"
                    + "升级目录：" + targetDir + "\n"
                    + "替换文件数：" + result.FilesCopied + "\n"
                    + dataResultText
                    + "旧版完整备份：" + backupDir + "\n\n" + tip;
                result.Success = true;
                log("");
                log("=== 升级完成 ===");
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = ex.Message;
                if (!result.NeedsAdmin)
                {
                    string m = ex.Message.ToLowerInvariant();
                    if (m.Contains("权限") || m.Contains("access") || m.Contains("denied") || m.Contains("占用") || m.Contains("used by another process"))
                        result.NeedsAdmin = true;
                }
                log("");
                log("[失败] " + ex.Message);
                return result;
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempExtractDir) && Directory.Exists(tempExtractDir))
                {
                    try { DeleteDirRobust(tempExtractDir); } catch { }
                }
            }
        }

        // ---------- 文件与目录操作 ----------

        private static string CreateBackupDirectory(string targetDir, string stamp)
        {
            string parent = Directory.GetParent(targetDir).FullName;
            string baseName = "Agent2API-backup-" + stamp;

            string candidate = Path.Combine(parent, baseName);
            for (int i = 2; i <= 20; i++)
            {
                if (!Directory.Exists(candidate)) break;
                candidate = Path.Combine(parent, baseName + "-" + i);
            }
            try
            {
                Directory.CreateDirectory(candidate);
                // 测试写入权限
                string testFile = Path.Combine(candidate, ".write_test");
                File.WriteAllText(testFile, "ok");
                File.Delete(testFile);
                return candidate;
            }
            catch
            {
                string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), baseName);
                Directory.CreateDirectory(fallback);
                return fallback;
            }
        }

        private static int ExtractZipSubset(string zipPath, string prefix, string tempRoot, Action<string> log, Action<int> progress, int pStart, int pEnd)
        {
            string normRoot = Path.GetFullPath(tempRoot).TrimEnd('\\') + "\\";
            int count = 0;
            using (ZipArchive za = ZipFile.OpenRead(zipPath))
            {
                List<ZipArchiveEntry> toExtract = new List<ZipArchiveEntry>();
                foreach (ZipArchiveEntry entry in za.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string full = entry.FullName.Replace('\\', '/');
                    if (prefix.Length > 0 && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string rel = full.Substring(prefix.Length);
                    if (rel.Length == 0) continue;
                    if (rel.StartsWith("data/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                    toExtract.Add(entry);
                }

                for (int i = 0; i < toExtract.Count; i++)
                {
                    ZipArchiveEntry entry = toExtract[i];
                    string full = entry.FullName.Replace('\\', '/');
                    string rel = full.Substring(prefix.Length).Replace('/', '\\');
                    string destPath = Path.GetFullPath(Path.Combine(tempRoot, rel));
                    if (!destPath.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                        throw new EngineException("ZIP 内包含不安全的路径，已拒绝解压：" + full);

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                    using (Stream src = entry.Open())
                    using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[65536];
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0) dst.Write(buf, 0, n);
                    }
                    count++;
                    if (i % 15 == 0 || i == toExtract.Count - 1)
                    {
                        int pct = pStart + (int)((long)(pEnd - pStart) * (i + 1) / Math.Max(1, toExtract.Count));
                        progress(pct);
                    }
                }
            }
            return count;
        }

        private static int ReplaceProgramFiles(string srcDir, string targetDir, string selfPath, Action<int> progress, int pStart, int pEnd, Action<string> log)
        {
            int copied = 0;
            // 先估算文件数用于进度
            int total = CountSourceFiles(srcDir);
            if (total <= 0) throw new EngineException("升级包源目录内没有可写入的程序文件。");

            // 1. ui 目录：优先整体改名替换，避免旧 hash 文件残留
            int doneCount = 0;
            string srcUi = Path.Combine(srcDir, "ui");
            string dstUi = Path.Combine(targetDir, "ui");
            if (Directory.Exists(srcUi))
            {
                bool renamedOld = false;
                string oldUiTemp = dstUi + ".old." + Guid.NewGuid().ToString("N").Substring(0, 8);
                if (Directory.Exists(dstUi))
                {
                    for (int attempt = 1; attempt <= 3; attempt++)
                    {
                        try
                        {
                            Directory.Move(dstUi, oldUiTemp);
                            renamedOld = true;
                            break;
                        }
                        catch
                        {
                            Thread.Sleep(800);
                        }
                    }
                }
                copied += CopyDirMerge(srcUi, dstUi, selfPath, total, ref doneCount, progress, pStart, pEnd);
                if (renamedOld && Directory.Exists(oldUiTemp))
                {
                    try { DeleteDirQuiet(oldUiTemp); } catch { }
                }
                log("  已更新 ui\\ 面板静态资源。");
            }

            // 2. 其他子目录（除 data / ui 外）
            foreach (string subDir in Directory.GetDirectories(srcDir))
            {
                string name = Path.GetFileName(subDir);
                if (name.Equals("data", StringComparison.OrdinalIgnoreCase) || name.Equals("ui", StringComparison.OrdinalIgnoreCase))
                    continue;
                copied += CopyDirMerge(subDir, Path.Combine(targetDir, name), selfPath, total, ref doneCount, progress, pStart, pEnd);
            }

            // 3. 根目录文件
            foreach (string file in Directory.GetFiles(srcDir))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                string dst = Path.Combine(targetDir, name);
                if (selfPath.Length > 0 && string.Equals(dst, selfPath, StringComparison.OrdinalIgnoreCase))
                {
                    log("  跳过正在运行的升级工具自身（不影响升级）。");
                    continue;
                }
                CopyFileRetry(file, dst);
                doneCount++;
                copied++;
                progress(pStart + (int)((long)(pEnd - pStart) * Math.Min(doneCount, total) / total));
            }

            return copied;
        }

        private static int CopyDirMerge(string srcDir, string dstDir, string selfPath, int total, ref int doneCount, Action<int> progress, int pStart, int pEnd)
        {
            int count = 0;
            Directory.CreateDirectory(dstDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                string dst = Path.Combine(dstDir, name);
                if (selfPath.Length > 0 && string.Equals(dst, selfPath, StringComparison.OrdinalIgnoreCase)) continue;
                CopyFileRetry(file, dst);
                count++;
                doneCount++;
                progress(pStart + (int)((long)(pEnd - pStart) * Math.Min(doneCount, total) / total));
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                count += CopyDirMerge(sub, Path.Combine(dstDir, Path.GetFileName(sub)), selfPath, total, ref doneCount, progress, pStart, pEnd);
            }
            return count;
        }

        private static void CopyFileRetry(string src, string dst, int maxAttempts = 5)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            Exception last = null;
            for (int i = 1; i <= maxAttempts; i++)
            {
                try
                {
                    if (File.Exists(dst))
                    {
                        try { File.SetAttributes(dst, FileAttributes.Normal); } catch { }
                    }
                    File.Copy(src, dst, true);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    Thread.Sleep(1000);
                }
            }
            throw new EngineException("文件替换失败（多次重试仍被占用或无权限）：\n" + dst + "\n原因：" + (last != null ? last.Message : ""), last);
        }

        private static int CopyDirectoryFull(string srcDir, string dstDir, Action<int> progress, int pStart, int pEnd)
        {
            // 先统计总文件数
            int total = 0;
            Stack<string> dirs = new Stack<string>();
            dirs.Push(srcDir);
            while (dirs.Count > 0)
            {
                string d = dirs.Pop();
                total += Directory.GetFiles(d).Length;
                foreach (string sub in Directory.GetDirectories(d)) dirs.Push(sub);
            }
            if (total == 0) total = 1;

            int done = 0;
            Stack<KeyValuePair<string, string>> stack = new Stack<KeyValuePair<string, string>>();
            stack.Push(new KeyValuePair<string, string>(srcDir, dstDir));
            while (stack.Count > 0)
            {
                KeyValuePair<string, string> pair = stack.Pop();
                Directory.CreateDirectory(pair.Value);
                foreach (string file in Directory.GetFiles(pair.Key))
                {
                    string dstFile = Path.Combine(pair.Value, Path.GetFileName(file));
                    CopyFileRetry(file, dstFile, 5);
                    done++;
                    if (done % 10 == 0 || done == total)
                        progress(pStart + (int)((long)(pEnd - pStart) * Math.Min(done, total) / total));
                }
                foreach (string sub in Directory.GetDirectories(pair.Key))
                    stack.Push(new KeyValuePair<string, string>(sub, Path.Combine(pair.Value, Path.GetFileName(sub))));
            }
            return done;
        }

        private static void DeleteDirQuiet(string path)
        {
            if (!Directory.Exists(path)) return;
            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } catch { }
            }
            string[] subDirs = Directory.GetDirectories(path, "*", SearchOption.AllDirectories);
            Array.Sort(subDirs, delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            foreach (string dir in subDirs)
            {
                try { Directory.Delete(dir, false); } catch { }
            }
            for (int i = 0; i < 3; i++)
            {
                try { Directory.Delete(path, true); return; } catch { Thread.Sleep(400); }
            }
        }

        public static void DeleteDirRobust(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            Exception last = null;
            for (int i = 1; i <= 5; i++)
            {
                try
                {
                    foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    }
                    Directory.Delete(path, true);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    Thread.Sleep(1000);
                }
            }
            // 兜底使用 rd /s /q
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c rd /s /q \"" + path + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(30000);
                }
                Thread.Sleep(500);
            }
            catch { }

            if (Directory.Exists(path))
            {
                throw new EngineException("目录清理未完成（文件被占用）：\n" + path, last);
            }
        }

        private static bool IsFileLockedExclusive(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void KillProcessTree(int pid)
        {
            // 先用 taskkill /F /T 连同 START.bat 的父 cmd 窗口一起结束，避免残留 pause 窗口与句柄
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("taskkill.exe", "/F /T /PID " + pid)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process kp = Process.Start(psi))
                {
                    kp.StandardOutput.ReadToEnd();
                    kp.WaitForExit(15000);
                }
            }
            catch { }

            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(15000);
                    }
                }
            }
            catch { }
        }

        private static List<KeyValuePair<int, string>> FindAllAgentProcesses()
        {
            List<KeyValuePair<int, string>> list = new List<KeyValuePair<int, string>>();
            Dictionary<int, string> wmiMap = null;
            Process[] procs;
            try
            {
                procs = Process.GetProcessesByName("agent2api-server");
            }
            catch
            {
                return list;
            }

            foreach (Process p in procs)
            {
                string path = null;
                int pid = 0;
                try
                {
                    pid = p.Id;
                }
                catch { }
                try
                {
                    using (p)
                    {
                        try { path = p.MainModule.FileName; } catch { }
                    }
                }
                catch { }

                if (string.IsNullOrEmpty(path) && pid > 0)
                    path = QueryProcessImagePath(pid);

                if (string.IsNullOrEmpty(path) && pid > 0)
                {
                    if (wmiMap == null) wmiMap = BuildAgentProcessWmiMap();
                    string wp;
                    if (wmiMap.TryGetValue(pid, out wp)) path = wp;
                }

                list.Add(new KeyValuePair<int, string>(pid, path ?? ""));
            }
            return list;
        }

        private static Dictionary<int, string> BuildAgentProcessWmiMap()
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name = 'agent2api-server.exe'"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            string ep = mo["ExecutablePath"] as string;
                            if (string.IsNullOrEmpty(ep))
                            {
                                string cl = mo["CommandLine"] as string;
                                ep = ExtractExePathFromCommandLine(cl ?? "");
                            }
                            if (!string.IsNullOrEmpty(ep)) map[pid] = ep.Trim('"');
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return map;
        }

        private static List<KeyValuePair<int, string>> FindProcessesUnderDir(string dir)
        {
            List<KeyValuePair<int, string>> result = new List<KeyValuePair<int, string>>();
            string rootPrefix = NormalizeDir(dir).TrimEnd('\\') + "\\";
            foreach (KeyValuePair<int, string> p in FindAllAgentProcesses())
            {
                if (string.IsNullOrEmpty(p.Value)) continue;
                string normPath;
                try { normPath = Path.GetFullPath(p.Value.Trim('"')); } catch { normPath = p.Value.Trim('"'); }
                if (normPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    result.Add(new KeyValuePair<int, string>(p.Key, normPath));
            }
            return result;
        }

        private static int CopyDataDirectory(string srcDir, string dstDir, Action<string> log)
        {
            Directory.CreateDirectory(dstDir);
            int count = 0;
            foreach (string file in Directory.GetFiles(srcDir))
            {
                CopyFileRetry(file, Path.Combine(dstDir, Path.GetFileName(file)), 6);
                count++;
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                count += CopyDataDirectory(sub, Path.Combine(dstDir, Path.GetFileName(sub)), log);
            }
            return count;
        }

        private static string ExtractExePathFromCommandLine(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return "";
            string s = cmd.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return s.Substring(1, end - 1);
            }
            int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0) return s.Substring(0, exeIdx + 4);
            return s.Split(' ')[0];
        }

        private static List<string> FindServicesForTarget(string targetDir)
        {
            List<string> names = new List<string>();
            string rootPrefix = targetDir.TrimEnd('\\') + "\\";
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, PathName FROM Win32_Service"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            string pathName = mo["PathName"] as string;
                            string name = mo["Name"] as string;
                            if (string.IsNullOrEmpty(pathName) || string.IsNullOrEmpty(name)) continue;
                            string exe = ExtractExePathFromCommandLine(pathName);
                            if (string.IsNullOrEmpty(exe)) continue;
                            string full = Path.GetFullPath(exe);
                            if (full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                                names.Add(name);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return names;
        }
    }
}
