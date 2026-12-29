using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Agent2ApiUpgrader
{
    internal static class Program
    {
        private const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        private static int Main(string[] args)
        {
            bool cliMode = false;
            foreach (string a in args)
            {
                if (string.Equals(a, "/auto", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "--auto", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "-auto", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "/s", StringComparison.OrdinalIgnoreCase))
                {
                    cliMode = true;
                    break;
                }
            }

            Dictionary<string, string> map = ParseArgs(args);

            if (map.ContainsKey("stopagent") || map.ContainsKey("startagent"))
            {
                return RunAgentControlCli(map, map.ContainsKey("startagent"));
            }

            if (map.ContainsKey("installcomp") || map.ContainsKey("comp"))
            {
                return RunComponentCli(map);
            }

            if (cliMode)
            {
                return RunCli(map);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(map));
            return 0;
        }

        public static Dictionary<string, string> ParseArgs(string[] args)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string key;
                string val;
                if (a.StartsWith("/") || a.StartsWith("-"))
                {
                    int colon = a.IndexOf(':');
                    int eq = a.IndexOf('=');
                    int sep = colon >= 0 ? colon : eq;
                    if (sep > 0)
                    {
                        key = a.Substring(1, sep - 1);
                        val = a.Substring(sep + 1).Trim('"');
                    }
                    else
                    {
                        key = a.Substring(1);
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("/") && !args[i + 1].StartsWith("-"))
                        {
                            val = args[++i].Trim('"');
                        }
                        else val = "true";
                    }
                    map[key] = val;
                }
            }
            return map;
        }

        public static string GetVal(Dictionary<string, string> map, string key, string defVal)
        {
            string v;
            return map.TryGetValue(key, out v) ? v : defVal;
        }

        public static bool GetBoolVal(Dictionary<string, string> map, string key, bool defVal)
        {
            string v;
            if (!map.TryGetValue(key, out v)) return defVal;
            if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) || v == "0" || string.Equals(v, "no", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1" || string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase))
                return true;
            return defVal;
        }

        private static int RunCli(Dictionary<string, string> map)
        {
            try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }

            string pkg = GetVal(map, "package", "");
            string target = GetVal(map, "target", GetVal(map, "targetdir", ""));
            string oldData = GetVal(map, "olddata", "");
            string logPath = GetVal(map, "log", "");
            string resultPath = GetVal(map, "result", "");

            bool keepData = GetBoolVal(map, "keepdata", true);
            if (map.ContainsKey("nokeepdata")) keepData = false;

            bool autoStart = !map.ContainsKey("norestart");
            if (map.ContainsKey("norestart") && GetVal(map, "norestart", "true") == "false") autoStart = true;
            autoStart = GetBoolVal(map, "autostart", autoStart);

            List<string> lines = new List<string>();
            Action<string> log = delegate(string m)
            {
                lines.Add(m);
                try { Console.WriteLine(m); } catch { }
            };

            log("Agent2API Upgrader (GUI + CLI), built for .NET Framework 4.5");
            log("Package : " + pkg);
            log("Target  : " + target);
            log("KeepData: " + keepData + ", OldDataSource: " + (string.IsNullOrEmpty(oldData) ? "(none)" : oldData));

            string defaultOutDir = string.IsNullOrEmpty(target) ? Path.GetTempPath() : target;

            if (string.IsNullOrEmpty(pkg) || string.IsNullOrEmpty(target))
            {
                string msg = "缺少参数：/auto /package \"升级包路径\" /target \"旧程序目录\"（可选 /olddata \"数据来源旧目录\"）";
                log(msg);
                SaveTextSafe(string.IsNullOrEmpty(logPath) ? Path.Combine(defaultOutDir, "upgrade-cli.log") : logPath, string.Join("\r\n", lines.ToArray()));
                SaveTextSafe(resultPath, "FAIL\r\n" + msg);
                return 2;
            }

            UpgradeOptions opts = new UpgradeOptions
            {
                PackagePath = pkg,
                TargetDir = target,
                KeepData = keepData,
                AutoStart = autoStart,
                OldDataSourceDir = oldData,
                SelfPath = Application.ExecutablePath
            };

            UpgradeResult r = UpgradeEngine.Run(opts, log, delegate(int p) { });

            SaveTextSafe(string.IsNullOrEmpty(logPath) ? Path.Combine(r.TargetDir.Length > 0 ? r.TargetDir : defaultOutDir, "upgrade-cli.log") : logPath,
                string.Join("\r\n", lines.ToArray()));
            SaveTextSafe(resultPath, (r.Success ? "OK\r\n" : "FAIL\r\n") + r.Message + "\r\nBackupDir=" + r.BackupDir + "\r\nNeedsAdmin=" + r.NeedsAdmin);
            return r.Success ? 0 : 1;
        }

        private static int RunComponentCli(Dictionary<string, string> map)
        {
            try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }

            string comp = GetVal(map, "installcomp", GetVal(map, "comp", "wv2")).Trim().ToLowerInvariant();
            if (comp == "true") comp = "wv2";
            string arch = GetVal(map, "arch", "auto").Trim().ToLowerInvariant();
            string localFile = GetVal(map, "localfile", "").Trim();
            string cacheDir = GetVal(map, "cachedir", "").Trim();
            string logPath = GetVal(map, "log", "");
            string resultPath = GetVal(map, "result", "");
            bool force = GetBoolVal(map, "force", false);
            bool quiet = GetBoolVal(map, "quiet", true);
            string wv2Args = GetVal(map, "wv2args", "--msedgewebview --system-level");

            string defaultLogDir = string.IsNullOrEmpty(cacheDir) ? WebViewEdgeInstaller.DefaultCacheDir() : cacheDir;
            string effectiveLogPath = string.IsNullOrEmpty(logPath) ? Path.Combine(defaultLogDir, "component-install.log") : logPath;

            List<string> lines = new List<string>();
            Action<string> log = delegate(string m)
            {
                lines.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + m);
                try { Console.WriteLine(m); } catch { }
                SaveTextSafe(effectiveLogPath, string.Join("\r\n", lines.ToArray()));
            };

            List<string> kinds = new List<string>();
            if (comp == "both" || comp == "all") { kinds.Add("wv2"); kinds.Add("edge"); }
            else if (comp == "edge") kinds.Add("edge");
            else kinds.Add("wv2");

            bool allOk = true;
            List<string> summaries = new List<string>();

            foreach (string k in kinds)
            {
                log("====================================================");
                log("组件安装任务: " + k + "  架构: " + arch + "  本地包: " + (localFile.Length > 0 ? localFile : "(官方自动下载)"));

                ComponentInstallOptions opts = new ComponentInstallOptions
                {
                    Kind = k,
                    Arch = arch,
                    LocalFile = localFile,
                    Wv2LocalArgs = wv2Args,
                    CacheDir = cacheDir,
                    Force = force,
                    Quiet = quiet
                };

                ComponentInstallResult r = WebViewEdgeInstaller.Run(opts, log, delegate(int p) { }, null);
                log("结果: Success=" + r.Success + ", Skipped=" + r.Skipped + ", Version=" + r.VersionAfter + ", Message=" + r.Message.Replace("\r", " ").Replace("\n", " | "));
                if (!r.Success) allOk = false;
                summaries.Add(k + ": Success=" + r.Success + ", Version=" + r.VersionAfter + ", Message=" + r.Message);

                string defaultDir = string.IsNullOrEmpty(cacheDir) ? WebViewEdgeInstaller.DefaultCacheDir() : cacheDir;
                SaveTextSafe(string.IsNullOrEmpty(logPath) ? Path.Combine(defaultDir, "component-install.log") : logPath,
                    string.Join("\r\n", lines.ToArray()));
            }

            SaveTextSafe(resultPath, (allOk ? "OK\r\n" : "FAIL\r\n") + string.Join("\r\n", summaries.ToArray()));
            return allOk ? 0 : 1;
        }

        private static int RunAgentControlCli(Dictionary<string, string> map, bool start)
        {
            try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }

            string target = GetVal(map, "target", GetVal(map, "targetdir", "")).Trim();
            bool all = GetBoolVal(map, "all", string.IsNullOrWhiteSpace(target));
            string logPath = GetVal(map, "log", "");
            string resultPath = GetVal(map, "result", "");

            List<string> lines = new List<string>();
            Action<string> log = delegate(string m)
            {
                lines.Add(m);
                try { Console.WriteLine(m); } catch { }
            };

            bool ok;
            string message;
            log(start ? "Agent2API Upgrader - 手动启动（.NET 4.5）" : "Agent2API Upgrader - 手动结束服务与进程（.NET 4.5）");
            log("Target : " + (string.IsNullOrEmpty(target) ? "(none)" : target) + ", AllDirs=" + all);
            try
            {
                if (start)
                {
                    ok = AgentProcessControl.StartAgent(target, log);
                    message = ok ? "已发起启动" : "启动未完成";
                }
                else
                {
                    AgentStopResult r = AgentProcessControl.StopAll(target, all, log);
                    ok = r.Success;
                    message = r.Message;
                }
            }
            catch (Exception ex)
            {
                ok = false;
                message = "执行异常：" + ex.ToString();
                log(message);
            }

            string saveLog = string.IsNullOrEmpty(logPath)
                ? Path.Combine(Path.GetTempPath(), "Agent2API-Setup", "agent-control.log")
                : logPath;
            // 即使过程中发生意外也尽量把已收集的日志与结果落盘
            SaveTextSafe(saveLog, string.Join("\r\n", lines.ToArray()));
            SaveTextSafe(resultPath, (ok ? "OK\r\n" : "FAIL\r\n") + message);
            return ok ? 0 : 1;
        }

        private static void SaveTextSafe(string path, string content)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, content, new UTF8Encoding(true));
            }
            catch { }
        }
    }
}
