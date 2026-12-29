using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace Agent2ApiUpgrader
{
    public sealed class AgentServiceItem
    {
        public string Name = "";
        public string DisplayName = "";
        public string Path = "";
        public string Status = "";
        public bool InTargetDir;
    }

    public sealed class AgentProcessItem
    {
        public int Pid;
        public int ParentPid;
        public string Name = "";
        public string Path = "";
        public bool InTargetDir;
        public string DisplayName = "";
    }

    public sealed class AgentSnapshot
    {
        public List<AgentServiceItem> Services = new List<AgentServiceItem>();
        public List<AgentProcessItem> Processes = new List<AgentProcessItem>();
    }

    public sealed class AgentStopResult
    {
        public bool Success;
        public bool NeedsAdmin;
        public int StoppedServices;
        public int KilledProcesses;
        public string Message = "";
    }

    /// <summary>
    /// 手动停止/启动 Agent2API 服务与进程（供“服务与进程”标签页和 CLI 使用）。
    /// 兼容 .NET 4.5 与 C# 5。
    /// </summary>
    public static class AgentProcessControl
    {
        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static AgentSnapshot GetSnapshot(string targetDir, bool allDirs)
        {
            string normTarget = NormalizeDirSafe(targetDir);
            AgentSnapshot snap = new AgentSnapshot();
            int selfPid = Process.GetCurrentProcess().Id;

            // 1. Windows 服务：扫描一次 Win32_Service
            Dictionary<string, AgentServiceItem> svcMap = new Dictionary<string, AgentServiceItem>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, DisplayName, PathName, State FROM Win32_Service"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            string name = Convert.ToString(mo["Name"]) ?? "";
                            string display = Convert.ToString(mo["DisplayName"]) ?? "";
                            string pathName = Convert.ToString(mo["PathName"]) ?? "";
                            string state = Convert.ToString(mo["State"]) ?? "";
                            string exe = ExtractExePathFromCommandLine(pathName);
                            if (!IsAgentService(name, display, pathName, exe)) continue;

                            bool inTarget = IsPathUnderDir(exe, normTarget);
                            if (!allDirs && !inTarget) continue;

                            AgentServiceItem item = new AgentServiceItem();
                            item.Name = name;
                            item.DisplayName = display;
                            item.Path = string.IsNullOrEmpty(exe) ? pathName : exe;
                            item.Status = state;
                            item.InTargetDir = inTarget;
                            svcMap[name] = item;
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Win32_Service query failed: " + ex.Message);
            }
            // 兜底：默认服务名 Agent2API 若 WMI 查询失败则用 ServiceController 直接查
            if (svcMap.Count == 0)
            {
                try
                {
                    using (ServiceController sc = new ServiceController("Agent2API"))
                    {
                        string pathName = QueryServicePath("Agent2API");
                        string exe = ExtractExePathFromCommandLine(pathName);
                        bool inTarget = IsPathUnderDir(exe, normTarget);
                        if (allDirs || inTarget)
                        {
                            AgentServiceItem item = new AgentServiceItem();
                            item.Name = "Agent2API";
                            item.DisplayName = sc.DisplayName;
                            item.Path = string.IsNullOrEmpty(exe) ? pathName : exe;
                            item.Status = sc.Status.ToString();
                            item.InTargetDir = inTarget;
                            svcMap["Agent2API"] = item;
                        }
                    }
                }
                catch { }
            }
            snap.Services.AddRange(svcMap.Values);
            snap.Services.Sort(delegate(AgentServiceItem a, AgentServiceItem b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });

            // 2. 进程：WMI 建映射（兼容普通权限拿不到路径的会话 0 进程）+ Process API 补充
            Dictionary<int, AgentProcessItem> procMap = new Dictionary<int, AgentProcessItem>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, ParentProcessId, Name, ExecutablePath FROM Win32_Process WHERE Name = 'agent2api-server.exe' OR Name = 'Agent2API.exe'"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            AgentProcessItem p = new AgentProcessItem();
                            p.Pid = Convert.ToInt32(mo["ProcessId"]);
                            p.ParentPid = Convert.ToInt32(mo["ParentProcessId"]);
                            p.Name = Convert.ToString(mo["Name"]) ?? "";
                            p.Path = (Convert.ToString(mo["ExecutablePath"]) ?? "").Trim('"');
                            procMap[p.Pid] = p;
                        }
                        catch { }
                    }
                }
            }
            catch { }

            foreach (string baseName in new string[] { "agent2api-server", "Agent2API" })
            {
                Process[] procs;
                try { procs = Process.GetProcessesByName(baseName); }
                catch { continue; }
                foreach (Process pr in procs)
                {
                    using (pr)
                    {
                        int pid;
                        try { pid = pr.Id; } catch { continue; }
                        if (pid == selfPid || pid == 0) continue;
                        AgentProcessItem item;
                        if (!procMap.TryGetValue(pid, out item))
                        {
                            item = new AgentProcessItem();
                            item.Pid = pid;
                            item.Name = baseName + ".exe";
                            procMap[pid] = item;
                        }
                        if (string.IsNullOrEmpty(item.Path))
                        {
                            try { item.Path = pr.MainModule.FileName; } catch { }
                        }
                        if (string.IsNullOrEmpty(item.Path)) item.Path = QueryProcessImagePath(pid) ?? "";
                    }
                }
            }

            List<int> pids = new List<int>(procMap.Keys);
            pids.Sort();
            foreach (int pid in pids)
            {
                if (pid == selfPid || pid == 0) continue;
                AgentProcessItem p = procMap[pid];
                // 过滤非本工具的同名 Agent2API.exe（只针对桌面启动器，服务端 exe 全收）
                if (p.Name.Equals("Agent2API.exe", StringComparison.OrdinalIgnoreCase) && !IsLikelyLauncher(p.Path))
                    continue;

                bool inTarget = IsPathUnderDir(p.Path, normTarget);
                p.InTargetDir = inTarget;
                bool pathUnknown = string.IsNullOrWhiteSpace(p.Path);
                // 路径读取不到（高权限/其他会话）时也显示出来，避免误导用户“没有进程在跑”
                if (!allDirs && !inTarget && !pathUnknown) continue;

                p.DisplayName = pathUnknown ? (p.Name + "（路径未知，可能需管理员权限）") : p.Name;
                snap.Processes.Add(p);
            }
            return snap;
        }

        public static AgentStopResult StopAll(string targetDir, bool allDirs, Action<string> log)
        {
            if (log == null) log = delegate { };
            AgentStopResult result = new AgentStopResult();
            string normTarget = NormalizeDirSafe(targetDir);
            log("→ 正在结束 Agent2API 服务与进程（范围：" + (allDirs ? "全部目录的所有实例" : "仅目录 " + (normTarget.Length > 0 ? normTarget : "(未指定)")) + "）…");

            // 1. 停止匹配的服务
            AgentSnapshot snap = GetSnapshot(targetDir, allDirs);
            foreach (AgentServiceItem svc in snap.Services)
            {
                try
                {
                    using (ServiceController sc = new ServiceController(svc.Name))
                    {
                        ServiceControllerStatus st = sc.Status;
                        if (st != ServiceControllerStatus.Stopped)
                        {
                            log("  正在停止服务 " + svc.Name + "（当前状态 " + st + "）…");
                            try
                            {
                                if (st == ServiceControllerStatus.Running || st == ServiceControllerStatus.StartPending)
                                    sc.Stop();
                            }
                            catch (Exception ex)
                            {
                                log("    ServiceController 停止异常，改用 sc.exe：" + ex.Message);
                                RunScStop(svc.Name, log);
                            }
                            try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); } catch { }
                            sc.Refresh();
                            if (sc.Status != ServiceControllerStatus.Stopped)
                            {
                                RunScStop(svc.Name, log);
                                try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } catch { }
                            }
                            sc.Refresh();
                            if (sc.Status == ServiceControllerStatus.Stopped)
                            {
                                result.StoppedServices++;
                                log("    服务 " + svc.Name + " 已停止。");
                            }
                            else
                            {
                                log("    警告：服务 " + svc.Name + " 当前状态为 " + sc.Status + "（将继续清理残留进程）");
                            }
                        }
                        else
                        {
                            log("  服务 " + svc.Name + " 已是停止状态。");
                        }
                    }
                }
                catch (Exception ex)
                {
                    log("  处理服务 " + svc.Name + " 时出错：" + ex.Message);
                }
            }

            // 2. 收集 START.bat 宿主 cmd 窗口（避免服务/进程结束后残留 pause 黑窗口）
            HashSet<int> cmdHosts = FindRelatedCmdHosts(normTarget, allDirs);
            snap = GetSnapshot(targetDir, allDirs);
            HashSet<int> toKill = new HashSet<int>();
            Dictionary<int, string> labels = new Dictionary<int, string>();
            int skippedUnknown = 0;
            foreach (AgentProcessItem p in snap.Processes)
            {
                if (!allDirs && !p.InTargetDir)
                {
                    skippedUnknown++;
                    log("  跳过未确认属于该目录的进程 PID " + p.Pid + "（路径读取受限或属于其他目录）。");
                    continue;
                }
                toKill.Add(p.Pid);
                labels[p.Pid] = p.Name + "（" + (string.IsNullOrEmpty(p.Path) ? "路径未知" : p.Path) + "）";
                // 连父进程为 START.bat 的 cmd 一起关闭
                if (p.ParentPid > 0 && (cmdHosts.Contains(p.ParentPid) || IsStartBatParent(p.ParentPid)))
                {
                    toKill.Add(p.ParentPid);
                    if (!labels.ContainsKey(p.ParentPid))
                        labels[p.ParentPid] = "START.bat 命令窗口 cmd.exe";
                }
            }
            if (skippedUnknown > 0)
                log("  提示：以上 " + skippedUnknown + " 个路径未知进程未纳入本次目录范围清理；可勾选“处理全部目录”并点“以管理员身份重启”后一并清理。");

            foreach (int pid in cmdHosts)
            {
                if (IsProcessAlive(pid) && !labels.ContainsKey(pid))
                {
                    toKill.Add(pid);
                    labels[pid] = "START.bat 命令窗口 cmd.exe";
                }
            }

            // 3. 结束进程树（先杀 cmd 宿主树可能连带终止子进程，再杀剩余 server/launcher PID）
            List<int> ordered = new List<int>(toKill);
            ordered.Sort(delegate(int a, int b)
            {
                string la, lb;
                labels.TryGetValue(a, out la);
                labels.TryGetValue(b, out lb);
                bool ca = la != null && la.StartsWith("START.bat");
                bool cb = lb != null && lb.StartsWith("START.bat");
                if (ca != cb) return ca ? -1 : 1;
                return a.CompareTo(b);
            });
            foreach (int pid in ordered)
            {
                if (!IsProcessAlive(pid)) continue;
                log("  终止进程 PID " + pid + "：" + labels[pid]);
                KillProcessTree(pid, log);
            }

            Thread.Sleep(1200);

            // 4. 最多 3 轮复查与补杀
            for (int round = 0; round < 3; round++)
            {
                AgentSnapshot left = GetSnapshot(targetDir, allDirs);
                List<string> aliveList = new List<string>();
                foreach (AgentProcessItem p in left.Processes)
                {
                    if (!allDirs && !p.InTargetDir) continue;
                    if (IsProcessAlive(p.Pid))
                    {
                        aliveList.Add(p.Pid.ToString());
                        KillProcessTree(p.Pid, log);
                    }
                }
                if (aliveList.Count == 0) break;
                log("  第 " + (round + 1) + " 次复查仍有进程未退出（PID: " + string.Join(", ", aliveList.ToArray()) + "），再次结束…");
                Thread.Sleep(1500);
            }

            AgentSnapshot after = GetSnapshot(targetDir, allDirs);
            List<string> remainProcs = new List<string>();
            foreach (AgentProcessItem p in after.Processes)
                if ((allDirs || p.InTargetDir) && IsProcessAlive(p.Pid)) remainProcs.Add(p.Pid + "(" + p.Name + ")");

            List<string> runningSvcs = new List<string>();
            foreach (AgentServiceItem s in after.Services)
            {
                try
                {
                    using (ServiceController sc = new ServiceController(s.Name))
                    {
                        sc.Refresh();
                        if (sc.Status != ServiceControllerStatus.Stopped) runningSvcs.Add(s.Name + "(" + sc.Status + ")");
                    }
                }
                catch { }
            }

            bool targetLocked = normTarget.Length > 0 && IsMainExeLocked(normTarget);
            result.KilledProcesses = Math.Max(0, snap.Processes.Count - remainProcs.Count);

            if (remainProcs.Count == 0 && runningSvcs.Count == 0)
            {
                result.Success = true;
                if (targetLocked)
                {
                    result.Message = "Agent2API 相关服务与进程均已停止。\n\n注意：目标目录中的 agent2api-server.exe 仍被占用（可能被杀毒软件扫描、资源管理器预览或其他程序打开）：\n" + Path.Combine(normTarget, "agent2api-server.exe");
                }
                else
                {
                    result.Message = "已完成：Agent2API 相关服务与进程均已停止。\n\n现在可以手动替换程序文件、覆盖升级，或点击“启动 / 重新运行”重新打开程序。";
                }
                log("√ " + result.Message.Replace("\r", " ").Replace("\n", " | "));
            }
            else
            {
                result.Success = false;
                result.NeedsAdmin = true;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("仍有部分 Agent2API 服务或进程未能完全停止（通常为权限不足或系统服务权限保护）：");
                if (runningSvcs.Count > 0) sb.AppendLine("运行中的服务：" + string.Join(", ", runningSvcs.ToArray()));
                if (remainProcs.Count > 0) sb.AppendLine("仍在运行的进程：" + string.Join(", ", remainProcs.ToArray()));
                sb.AppendLine("请点击“以管理员身份重启”授权后重试。");
                result.Message = sb.ToString();
                log("× " + result.Message.Replace("\r", " ").Replace("\n", " | "));
            }
            return result;
        }

        public static bool StartAgent(string targetDir, Action<string> log)
        {
            if (log == null) log = delegate { };
            string dir = NormalizeDirSafe(targetDir);
            if (dir.Length == 0 || !Directory.Exists(dir))
            {
                log("× 启动失败：目录不存在：" + (targetDir ?? ""));
                return false;
            }

            // 优先启动指向该目录的 Windows 服务
            AgentSnapshot snap = GetSnapshot(dir, false);
            bool anyServiceStarted = false;
            foreach (AgentServiceItem s in snap.Services)
            {
                if (!s.InTargetDir) continue;
                try
                {
                    using (ServiceController sc = new ServiceController(s.Name))
                    {
                        sc.Refresh();
                        if (sc.Status != ServiceControllerStatus.Running)
                        {
                            log("  正在启动 Windows 服务 " + s.Name + "…");
                            sc.Start();
                            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(45));
                        }
                        sc.Refresh();
                        log("  服务 " + s.Name + " 当前状态：" + sc.Status);
                        anyServiceStarted = sc.Status == ServiceControllerStatus.Running;
                    }
                }
                catch (Exception ex)
                {
                    log("  服务启动失败（尝试直接运行程序）：" + ex.Message);
                }
            }
            if (anyServiceStarted)
            {
                log("√ 已通过 Windows 服务启动 Agent2API。");
                return true;
            }

            string startBat = Path.Combine(dir, "START.bat");
            string desktopExe = Path.Combine(dir, "Agent2API.exe");
            string serverExe = Path.Combine(dir, "agent2api-server.exe");
            try
            {
                ProcessStartInfo psi;
                if (File.Exists(startBat))
                {
                    psi = new ProcessStartInfo(startBat) { WorkingDirectory = dir, UseShellExecute = true };
                    log("  正在通过 START.bat 启动…");
                }
                else if (File.Exists(desktopExe))
                {
                    psi = new ProcessStartInfo(desktopExe) { WorkingDirectory = dir, UseShellExecute = true };
                    log("  正在启动桌面窗口启动器 Agent2API.exe…");
                }
                else if (File.Exists(serverExe))
                {
                    psi = new ProcessStartInfo(serverExe) { WorkingDirectory = dir, UseShellExecute = true };
                    log("  正在直接启动 agent2api-server.exe…");
                }
                else
                {
                    log("× 目录内没有找到 START.bat、Agent2API.exe 或 agent2api-server.exe。");
                    return false;
                }
                Process p = Process.Start(psi);
                log("√ 已发起启动（启动器 PID " + (p != null ? p.Id.ToString() : "?") + "）。");
                return true;
            }
            catch (Exception ex)
            {
                log("× 启动程序失败：" + ex.Message);
                return false;
            }
        }

        public static bool IsMainExeLocked(string targetDir)
        {
            string exe = Path.Combine(targetDir, "agent2api-server.exe");
            if (!File.Exists(exe)) return false;
            try
            {
                using (FileStream fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                return false;
            }
            catch { return true; }
        }

        private static bool IsLikelyLauncher(string path)
        {
            if (string.IsNullOrEmpty(path)) return true; // 路径拿不到时交给目录过滤判断
            try
            {
                string dirName = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
                if (dirName.IndexOf("agent2api", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
                string prod = (vi.ProductName ?? "") + " " + (vi.FileDescription ?? "") + " " + (vi.OriginalFilename ?? "");
                return prod.IndexOf("Agent2API", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        private static bool IsAgentService(string name, string display, string pathName, string exe)
        {
            string exeName = "";
            try { exeName = Path.GetFileName(exe); } catch { }
            if (exeName.Equals("agent2api-server.exe", StringComparison.OrdinalIgnoreCase)) return true;
            if ((name ?? "").IndexOf("agent2api", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(pathName) && pathName.IndexOf("agent2api-server.exe", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static HashSet<int> FindRelatedCmdHosts(string normTarget, bool allDirs)
        {
            HashSet<int> set = new HashSet<int>();
            int selfPid = Process.GetCurrentProcess().Id;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'cmd.exe'"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            if (pid == selfPid || pid == 0) continue;
                            string cl = Convert.ToString(mo["CommandLine"]) ?? "";
                            if (cl.IndexOf("start.bat", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            string clNorm = cl.Replace("/", "\\");
                            bool match;
                            if (allDirs)
                            {
                                match = cl.IndexOf("agent2api", StringComparison.OrdinalIgnoreCase) >= 0;
                            }
                            else
                            {
                                match = normTarget.Length > 0 && clNorm.IndexOf(normTarget.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) >= 0;
                            }
                            if (match) set.Add(pid);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return set;
        }

        private static void RunScStop(string svcName, Action<string> log)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("sc.exe", "stop \"" + svcName.Replace("\"", "") + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    log("    sc.exe stop " + svcName + " 返回码 " + p.ExitCode + "：" + output.Trim().Replace("\r", " ").Replace("\n", " "));
                }
            }
            catch (Exception ex)
            {
                log("    sc.exe stop 执行失败：" + ex.Message);
            }
        }

        private static void KillProcessTree(int pid, Action<string> log)
        {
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
                    string so = kp.StandardOutput.ReadToEnd();
                    string se = kp.StandardError.ReadToEnd();
                    kp.WaitForExit(15000);
                    if (kp.ExitCode != 0 && IsProcessAlive(pid))
                        log("    taskkill /T 返回 " + kp.ExitCode + "：" + (string.IsNullOrWhiteSpace(se) ? so.Trim() : se.Trim()));
                }
            }
            catch (Exception ex)
            {
                log("    taskkill 调用异常：" + ex.Message);
            }

            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                        p.WaitForExit(10000);
                    }
                }
            }
            catch { }
        }

        private static bool IsStartBatParent(int pid)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT Name, CommandLine FROM Win32_Process WHERE ProcessId = " + pid))
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementObject mo in c)
                    {
                        string n = Convert.ToString(mo["Name"]) ?? "";
                        string cl = Convert.ToString(mo["CommandLine"]) ?? "";
                        return n.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase) &&
                               cl.IndexOf("start.bat", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool IsProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    try { return !p.HasExited; }
                    catch { return true; } // 无权限读取退出状态说明进程对象仍存在
                }
            }
            catch (ArgumentException) { return false; } // 找不到该 PID：进程已退出
            catch { return true; }
        }

        private static string QueryServicePath(string serviceName)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT PathName FROM Win32_Service WHERE Name = '" + serviceName.Replace("'", "''") + "'"))
                using (ManagementObjectCollection c = s.Get())
                    foreach (ManagementObject mo in c) return Convert.ToString(mo["PathName"]) ?? "";
            }
            catch { }
            return "";
        }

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
            catch { return null; }
            finally { if (h != IntPtr.Zero) CloseHandle(h); }
        }

        public static string NormalizeDirSafe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string s = path.Trim().Trim('"');
            try { return Path.GetFullPath(s).TrimEnd('\\'); }
            catch { return s.TrimEnd('\\'); }
        }

        private static bool IsPathUnderDir(string exePath, string normTarget)
        {
            if (string.IsNullOrEmpty(exePath) || string.IsNullOrEmpty(normTarget)) return false;
            try
            {
                string full = Path.GetFullPath(exePath.Trim('"'));
                return full.StartsWith(normTarget.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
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
            int spaceIdx = s.IndexOf(' ');
            return spaceIdx > 0 ? s.Substring(0, spaceIdx) : s;
        }
    }
}
