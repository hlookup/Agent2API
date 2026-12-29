using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Agent2ApiUpgrader
{
    public class MainForm : Form
    {
        private TextBox txtPackage;
        private TextBox txtTarget;
        private TextBox txtOldDir;
        private TextBox txtLog;
        private Button btnPkgFolder;
        private Button btnPkgZip;
        private Button btnBrowseTarget;
        private Button btnAutoTarget;
        private Button btnBrowseOld;
        private Button btnUpgrade;
        private Button btnAdmin;
        private Button btnClose;
        private CheckBox chkKeepData;
        private CheckBox chkFromOldDir;
        private CheckBox chkAutoStart;
        private Label lblPkgInfo;
        private Label lblTargetInfo;
        private Label lblOldDirInfo;
        private Label lblStatus;
        private ProgressBar progressBar;

        private TabControl tabMain;
        private TabPage tabUpgrade;
        private TabPage tabComp;
        private TabPage tabProc;

        private TextBox txtProcTarget;
        private Button btnBrowseProcTarget;
        private Button btnAutoProcTarget;
        private CheckBox chkProcAll;
        private Button btnStopProc;
        private Button btnStartProc;
        private Button btnRefreshProc;
        private Button btnOpenProcDir;
        private Button btnQuickStop;
        private Label lblProcSummary;
        private ListView lstProc;
        private bool _autoStopOnStart;

        private Label lblWv2Ver;
        private Button btnWv2Auto;
        private Button btnWv2Local;
        private Button btnWv2Refresh;
        private ComboBox cboWv2Arch;
        private ComboBox cboWv2Args;
        private ProgressBar prgWv2;
        private Label lblWv2Prog;
        private Label lblWv2LocalPath;

        private Label lblEdgeVer;
        private Button btnEdgeAuto;
        private Button btnEdgeLocal;
        private Button btnEdgeRefresh;
        private ComboBox cboEdgeArch;
        private ProgressBar prgEdge;
        private Label lblEdgeProg;
        private Label lblEdgeLocalPath;

        private string _wv2LocalFile = "";
        private string _edgeLocalFile = "";
        private System.IO.MemoryStream _iconStream;
        private bool _running = false;

        public MainForm(Dictionary<string, string> map)
        {
            if (map == null) map = new Dictionary<string, string>();
            BuildUi();

            string preTab = Program.GetVal(map, "tab", "");
            if (string.Equals(preTab, "comp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(preTab, "components", StringComparison.OrdinalIgnoreCase))
                tabMain.SelectedTab = tabComp;
            else if (string.Equals(preTab, "proc", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(preTab, "service", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(preTab, "services", StringComparison.OrdinalIgnoreCase))
                tabMain.SelectedTab = tabProc;

            RefreshComponentStatus();

            string autoTarget = Program.GetVal(map, "target", Program.GetVal(map, "targetdir", ""));
            if (string.IsNullOrWhiteSpace(autoTarget)) autoTarget = UpgradeEngine.AutoDetectTargetDir();
            txtTarget.Text = autoTarget;
            txtProcTarget.Text = autoTarget;

            if (string.Equals(Program.GetVal(map, "autostop", "false"), "true", StringComparison.OrdinalIgnoreCase))
            {
                _autoStopOnStart = true;
                this.Shown += delegate
                {
                    if (!_autoStopOnStart) return;
                    _autoStopOnStart = false;
                    ConfirmAndStopProcesses();
                };
            }

            txtPackage.Text = Program.GetVal(map, "package", "");
            chkKeepData.Checked = Program.GetBoolVal(map, "keepdata", true);
            chkAutoStart.Checked = Program.GetBoolVal(map, "autostart", !map.ContainsKey("norestart"));

            string preOld = Program.GetVal(map, "olddata", "");
            bool fromOld = Program.GetBoolVal(map, "fromold", !string.IsNullOrWhiteSpace(preOld));
            chkFromOldDir.Checked = fromOld;
            txtOldDir.Text = preOld;
            UpdateOldControlsState();

            RefreshTargetInfo();
            if (!string.IsNullOrWhiteSpace(txtPackage.Text))
                RefreshPackageInfo();
            if (chkFromOldDir.Checked && txtOldDir.Text.Trim().Length > 0)
                RefreshOldDirInfo();

            if (tabMain.SelectedTab == tabProc) RefreshProcList();

            if (txtLog.TextLength == 0)
            {
                AppendLog("已就绪。升级程序请用第 1 个标签页；下载安装 WebView2 或 Edge 请用第 2 个标签页；手动结束 Agent2API 服务与进程、重新运行请用第 3 个“服务与进程”标签页。");
            }
        }

        private Font MakeFont(string family, float size, FontStyle style)
        {
            try { return new Font(family, size, style); }
            catch { return new Font(FontFamily.GenericSansSerif, size, style); }
        }

        private void BuildUi()
        {
            this.Text = "Agent2API 一键升级与组件安装工具（Win7 / .NET 4.5 版）";
            this.ClientSize = new Size(816, 704);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = MakeFont("Microsoft YaHei", 9F, FontStyle.Regular);
            this.AllowDrop = true;
            this.BackColor = Color.FromArgb(248, 249, 251);

            try
            {
                using (System.IO.Stream res = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
                {
                    if (res != null)
                    {
                        _iconStream = new System.IO.MemoryStream();
                        res.CopyTo(_iconStream);
                        _iconStream.Position = 0;
                        this.Icon = new Icon(_iconStream);
                        this.ShowIcon = true;
                    }
                }
            }
            catch { }

            Label lblTitle = new Label();
            lblTitle.Text = "Agent2API 保留账号一键升级与运行环境安装";
            lblTitle.Font = MakeFont("Microsoft YaHei", 13F, FontStyle.Bold);
            lblTitle.Location = new Point(14, 8);
            lblTitle.Size = new Size(780, 26);
            this.Controls.Add(lblTitle);

            tabMain = new TabControl();
            tabMain.Location = new Point(8, 40);
            tabMain.Size = new Size(800, 486);
            this.Controls.Add(tabMain);

            tabUpgrade = new TabPage();
            tabUpgrade.Text = "一键升级程序";
            tabUpgrade.BackColor = Color.FromArgb(248, 249, 251);
            tabUpgrade.UseVisualStyleBackColor = false;
            tabMain.Controls.Add(tabUpgrade);

            tabComp = new TabPage();
            tabComp.Text = "WebView2 / Edge 下载安装";
            tabComp.BackColor = Color.FromArgb(248, 249, 251);
            tabComp.UseVisualStyleBackColor = false;
            tabMain.Controls.Add(tabComp);

            tabProc = new TabPage();
            tabProc.Text = "服务与进程";
            tabProc.BackColor = Color.FromArgb(248, 249, 251);
            tabProc.UseVisualStyleBackColor = false;
            tabMain.Controls.Add(tabProc);

            // 1. 升级包来源
            GroupBox grpPkg = new GroupBox();
            grpPkg.Text = "1. 选择升级包（解压后的文件夹，或未解压的 zip）";
            grpPkg.Location = new Point(6, 4);
            grpPkg.Size = new Size(772, 114);

            txtPackage = new TextBox();
            txtPackage.Location = new Point(12, 24);
            txtPackage.Size = new Size(536, 25);
            txtPackage.ReadOnly = true;
            txtPackage.AllowDrop = true;
            grpPkg.Controls.Add(txtPackage);

            btnPkgFolder = new Button();
            btnPkgFolder.Text = "选文件夹…";
            btnPkgFolder.Location = new Point(552, 22);
            btnPkgFolder.Size = new Size(102, 28);
            btnPkgFolder.Click += delegate { BrowsePackageFolder(); };
            grpPkg.Controls.Add(btnPkgFolder);

            btnPkgZip = new Button();
            btnPkgZip.Text = "选 ZIP…";
            btnPkgZip.Location = new Point(660, 22);
            btnPkgZip.Size = new Size(100, 28);
            btnPkgZip.Click += delegate { BrowsePackageZip(); };
            grpPkg.Controls.Add(btnPkgZip);

            Label lblDragHint = new Label();
            lblDragHint.Text = "也可以直接把文件夹或 .zip 文件拖到上面的框里";
            lblDragHint.ForeColor = Color.DimGray;
            lblDragHint.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblDragHint.Location = new Point(12, 51);
            lblDragHint.Size = new Size(748, 20);
            grpPkg.Controls.Add(lblDragHint);

            lblPkgInfo = new Label();
            lblPkgInfo.Location = new Point(12, 71);
            lblPkgInfo.Size = new Size(748, 40);
            lblPkgInfo.ForeColor = Color.DimGray;
            lblPkgInfo.Text = "尚未选择升级包";
            grpPkg.Controls.Add(lblPkgInfo);

            tabUpgrade.Controls.Add(grpPkg);

            // 2. 旧目录
            GroupBox grpTarget = new GroupBox();
            grpTarget.Text = "2. 旧程序所在目录（本次要升级的目标文件夹）";
            grpTarget.Location = new Point(6, 122);
            grpTarget.Size = new Size(772, 108);

            txtTarget = new TextBox();
            txtTarget.Location = new Point(12, 24);
            txtTarget.Size = new Size(536, 25);
            txtTarget.Leave += delegate { RefreshTargetInfo(); txtProcTarget.Text = txtTarget.Text; };
            grpTarget.Controls.Add(txtTarget);

            btnBrowseTarget = new Button();
            btnBrowseTarget.Text = "选择目录…";
            btnBrowseTarget.Location = new Point(552, 22);
            btnBrowseTarget.Size = new Size(102, 28);
            btnBrowseTarget.Click += delegate { BrowseTargetDir(); };
            grpTarget.Controls.Add(btnBrowseTarget);

            btnAutoTarget = new Button();
            btnAutoTarget.Text = "自动检测";
            btnAutoTarget.Location = new Point(660, 22);
            btnAutoTarget.Size = new Size(100, 28);
            btnAutoTarget.Click += delegate
            {
                string auto = UpgradeEngine.AutoDetectTargetDir();
                if (auto.Length > 0)
                {
                    txtTarget.Text = auto;
                    RefreshTargetInfo();
                }
                else
                {
                    MessageBox.Show("没有自动找到旧程序目录，请手动点“选择目录…”指定。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            grpTarget.Controls.Add(btnAutoTarget);

            lblTargetInfo = new Label();
            lblTargetInfo.Location = new Point(12, 52);
            lblTargetInfo.Size = new Size(748, 52);
            lblTargetInfo.ForeColor = Color.DimGray;
            grpTarget.Controls.Add(lblTargetInfo);

            tabUpgrade.Controls.Add(grpTarget);

            // 3. 数据来源与选项
            GroupBox grpOpt = new GroupBox();
            grpOpt.Text = "3. 登录与设置数据来源（三选一）";
            grpOpt.Location = new Point(6, 236);
            grpOpt.Size = new Size(772, 164);

            chkKeepData = new CheckBox();
            chkKeepData.Text = "保留目标目录原有的 data（原地升级保留原账号、设置和插件）【默认】";
            chkKeepData.Checked = true;
            chkKeepData.Location = new Point(12, 20);
            chkKeepData.Size = new Size(748, 22);
            chkKeepData.CheckedChanged += delegate
            {
                if (_running) return;
                if (chkKeepData.Checked) chkFromOldDir.Checked = false;
                UpdateOldControlsState();
            };
            grpOpt.Controls.Add(chkKeepData);

            chkFromOldDir = new CheckBox();
            chkFromOldDir.Text = "从指定的旧程序文件夹读取数据（把它的 data 导入到上面第 2 步的目标目录）";
            chkFromOldDir.Checked = false;
            chkFromOldDir.Location = new Point(12, 44);
            chkFromOldDir.Size = new Size(748, 22);
            chkFromOldDir.CheckedChanged += delegate
            {
                if (_running) return;
                if (chkFromOldDir.Checked)
                {
                    chkKeepData.Checked = false;
                    if (txtOldDir.Text.Trim().Length == 0)
                    {
                        // 方便用户：默认预填桌面常见旧目录（若存在）
                        string guess = UpgradeEngine.AutoDetectTargetDir();
                        if (guess.Length > 0 && !guess.Equals(txtTarget.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                            txtOldDir.Text = guess;
                    }
                }
                UpdateOldControlsState();
                RefreshOldDirInfo();
            };
            grpOpt.Controls.Add(chkFromOldDir);

            txtOldDir = new TextBox();
            txtOldDir.Location = new Point(26, 70);
            txtOldDir.Size = new Size(600, 25);
            txtOldDir.Leave += delegate { RefreshOldDirInfo(); };
            grpOpt.Controls.Add(txtOldDir);

            btnBrowseOld = new Button();
            btnBrowseOld.Text = "选旧文件夹…";
            btnBrowseOld.Location = new Point(632, 68);
            btnBrowseOld.Size = new Size(126, 28);
            btnBrowseOld.Click += delegate { BrowseOldDataDir(); };
            grpOpt.Controls.Add(btnBrowseOld);

            lblOldDirInfo = new Label();
            lblOldDirInfo.Location = new Point(26, 98);
            lblOldDirInfo.Size = new Size(734, 62);
            lblOldDirInfo.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblOldDirInfo.ForeColor = Color.DimGray;
            lblOldDirInfo.Text = "选择后源旧文件夹只读不写；可选旧程序目录、它的 data 子目录或备份目录。";
            grpOpt.Controls.Add(lblOldDirInfo);

            tabUpgrade.Controls.Add(grpOpt);

            // 3.5 其他选项（启动方式 + 备份提示）
            chkAutoStart = new CheckBox();
            chkAutoStart.Checked = true;
            chkAutoStart.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            chkAutoStart.Text = "升级完成后自动启动程序（有 Agent2API 服务则启动服务，否则运行 START.bat）";
            chkAutoStart.Location = new Point(10, 403);
            chkAutoStart.Size = new Size(756, 20);
            tabUpgrade.Controls.Add(chkAutoStart);

            // 按钮行
            btnUpgrade = new Button();
            btnUpgrade.Text = "确认升级";
            btnUpgrade.Font = MakeFont("Microsoft YaHei", 10.5F, FontStyle.Bold);
            btnUpgrade.BackColor = Color.FromArgb(225, 238, 255);
            btnUpgrade.Location = new Point(6, 426);
            btnUpgrade.Size = new Size(220, 32);
            btnUpgrade.Click += delegate { ConfirmAndStartUpgrade(); };
            tabUpgrade.Controls.Add(btnUpgrade);

            Label lblSafeNote = new Label();
            lblSafeNote.Text = "升级前会自动完整备份到 Agent2API-backup- 日期时间文件夹。\n手动覆盖升级前，可先点右侧按钮结束旧服务。";
            lblSafeNote.ForeColor = Color.DimGray;
            lblSafeNote.Font = MakeFont("Microsoft YaHei", 8F, FontStyle.Regular);
            lblSafeNote.Location = new Point(234, 426);
            lblSafeNote.Size = new Size(384, 34);
            tabUpgrade.Controls.Add(lblSafeNote);

            btnQuickStop = new Button();
            btnQuickStop.Text = "结束服务/进程…";
            btnQuickStop.Font = MakeFont("Microsoft YaHei", 9F, FontStyle.Bold);
            btnQuickStop.BackColor = Color.FromArgb(255, 236, 232);
            btnQuickStop.Location = new Point(624, 426);
            btnQuickStop.Size = new Size(148, 32);
            btnQuickStop.Click += delegate
            {
                if (_running) return;
                txtProcTarget.Text = txtTarget.Text;
                tabMain.SelectedTab = tabProc;
                RefreshProcList();
            };
            tabUpgrade.Controls.Add(btnQuickStop);

            // ===== 第 2 个标签页：WebView2 / Edge 组件下载安装 =====
            GroupBox grpWv2 = new GroupBox();
            grpWv2.Text = "WebView2 运行库（内嵌网页界面 / 桌面组件依赖）";
            grpWv2.Location = new Point(8, 6);
            grpWv2.Size = new Size(768, 218);
            tabComp.Controls.Add(grpWv2);

            lblWv2Ver = new Label();
            lblWv2Ver.Location = new Point(12, 22);
            lblWv2Ver.Size = new Size(740, 22);
            lblWv2Ver.Font = MakeFont("Microsoft YaHei", 9.5F, FontStyle.Bold);
            grpWv2.Controls.Add(lblWv2Ver);

            Label lblWv2Info = new Label();
            lblWv2Info.Text = "自动模式使用微软官方更新目录 109.0.1518.140 离线包（Win7 最高支持版本），提取内嵌安装器执行 --msedgewebview --system-level；也可直接选本地已有的安装器。";
            lblWv2Info.Location = new Point(12, 46);
            lblWv2Info.Size = new Size(744, 38);
            lblWv2Info.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblWv2Info.ForeColor = Color.DimGray;
            grpWv2.Controls.Add(lblWv2Info);

            Label lblWv2ArchCap = new Label();
            lblWv2ArchCap.Text = "架构：";
            lblWv2ArchCap.Location = new Point(12, 89);
            lblWv2ArchCap.Size = new Size(46, 20);
            lblWv2ArchCap.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            grpWv2.Controls.Add(lblWv2ArchCap);

            cboWv2Arch = new ComboBox();
            cboWv2Arch.Location = new Point(56, 85);
            cboWv2Arch.Size = new Size(166, 24);
            cboWv2Arch.DropDownStyle = ComboBoxStyle.DropDownList;
            cboWv2Arch.Items.AddRange(new object[] { "自动（跟随系统架构）", "x86 (32 位)", "x64 (64 位)" });
            cboWv2Arch.SelectedIndex = 0;
            grpWv2.Controls.Add(cboWv2Arch);

            Label lblWv2ArgsCap = new Label();
            lblWv2ArgsCap.Text = "参数：";
            lblWv2ArgsCap.Location = new Point(232, 89);
            lblWv2ArgsCap.Size = new Size(44, 20);
            lblWv2ArgsCap.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            grpWv2.Controls.Add(lblWv2ArgsCap);

            cboWv2Args = new ComboBox();
            cboWv2Args.Location = new Point(278, 85);
            cboWv2Args.Size = new Size(282, 24);
            cboWv2Args.DropDownStyle = ComboBoxStyle.DropDownList;
            cboWv2Args.Items.AddRange(new object[] { "--msedgewebview --system-level", "/silent /install" });
            cboWv2Args.SelectedIndex = 0;
            grpWv2.Controls.Add(cboWv2Args);

            btnWv2Auto = new Button();
            btnWv2Auto.Text = "下载并安装 WebView2（109）";
            btnWv2Auto.Font = MakeFont("Microsoft YaHei", 9.5F, FontStyle.Bold);
            btnWv2Auto.BackColor = Color.FromArgb(225, 238, 255);
            btnWv2Auto.Location = new Point(12, 118);
            btnWv2Auto.Size = new Size(260, 36);
            btnWv2Auto.Click += delegate { StartWv2Install(false); };
            grpWv2.Controls.Add(btnWv2Auto);

            btnWv2Local = new Button();
            btnWv2Local.Text = "选本地安装包安装…";
            btnWv2Local.Location = new Point(282, 118);
            btnWv2Local.Size = new Size(212, 36);
            btnWv2Local.Click += delegate { StartWv2Install(true); };
            grpWv2.Controls.Add(btnWv2Local);

            btnWv2Refresh = new Button();
            btnWv2Refresh.Text = "刷新状态";
            btnWv2Refresh.Location = new Point(504, 118);
            btnWv2Refresh.Size = new Size(110, 36);
            btnWv2Refresh.Click += delegate { RefreshComponentStatus(); };
            grpWv2.Controls.Add(btnWv2Refresh);

            prgWv2 = new ProgressBar();
            prgWv2.Location = new Point(12, 162);
            prgWv2.Size = new Size(744, 13);
            grpWv2.Controls.Add(prgWv2);

            lblWv2Prog = new Label();
            lblWv2Prog.Text = "未开始";
            lblWv2Prog.Location = new Point(12, 179);
            lblWv2Prog.Size = new Size(744, 18);
            lblWv2Prog.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblWv2Prog.ForeColor = Color.DimGray;
            grpWv2.Controls.Add(lblWv2Prog);

            lblWv2LocalPath = new Label();
            lblWv2LocalPath.Text = "本地包默认使用参数：--msedgewebview --system-level（即 mini_installer 官方离线直装参数）";
            lblWv2LocalPath.Location = new Point(12, 197);
            lblWv2LocalPath.Size = new Size(744, 18);
            lblWv2LocalPath.Font = MakeFont("Microsoft YaHei", 8F, FontStyle.Regular);
            lblWv2LocalPath.ForeColor = Color.DimGray;
            grpWv2.Controls.Add(lblWv2LocalPath);

            GroupBox grpEdge = new GroupBox();
            grpEdge.Text = "Edge 浏览器（Win7 最高支持 109.0.1518.140）";
            grpEdge.Location = new Point(8, 232);
            grpEdge.Size = new Size(768, 218);
            tabComp.Controls.Add(grpEdge);

            lblEdgeVer = new Label();
            lblEdgeVer.Location = new Point(12, 22);
            lblEdgeVer.Size = new Size(740, 22);
            lblEdgeVer.Font = MakeFont("Microsoft YaHei", 9.5F, FontStyle.Bold);
            grpEdge.Controls.Add(lblEdgeVer);

            Label lblEdgeInfo = new Label();
            lblEdgeInfo.Text = "自动模式下载微软官方企业版离线 CAB（109.0.1518.140），用系统 expand.exe 解出 MSI 后通过 msiexec 安装；也支持选择本地 .msi / .cab / .exe 安装包。";
            lblEdgeInfo.Location = new Point(12, 46);
            lblEdgeInfo.Size = new Size(744, 38);
            lblEdgeInfo.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblEdgeInfo.ForeColor = Color.DimGray;
            grpEdge.Controls.Add(lblEdgeInfo);

            Label lblEdgeArchCap = new Label();
            lblEdgeArchCap.Text = "架构：";
            lblEdgeArchCap.Location = new Point(12, 89);
            lblEdgeArchCap.Size = new Size(46, 20);
            lblEdgeArchCap.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            grpEdge.Controls.Add(lblEdgeArchCap);

            cboEdgeArch = new ComboBox();
            cboEdgeArch.Location = new Point(56, 85);
            cboEdgeArch.Size = new Size(166, 24);
            cboEdgeArch.DropDownStyle = ComboBoxStyle.DropDownList;
            cboEdgeArch.Items.AddRange(new object[] { "自动（跟随系统架构）", "x86 (32 位)", "x64 (64 位)" });
            cboEdgeArch.SelectedIndex = 0;
            grpEdge.Controls.Add(cboEdgeArch);

            Label lblEdgeShaNote = new Label();
            lblEdgeShaNote.Text = "若提示证书/签名错误，请先安装 KB4474419 与 KB4490628 补丁。";
            lblEdgeShaNote.Location = new Point(234, 89);
            lblEdgeShaNote.Size = new Size(526, 20);
            lblEdgeShaNote.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblEdgeShaNote.ForeColor = Color.DimGray;
            grpEdge.Controls.Add(lblEdgeShaNote);

            btnEdgeAuto = new Button();
            btnEdgeAuto.Text = "下载并安装 Edge（109）";
            btnEdgeAuto.Font = MakeFont("Microsoft YaHei", 9.5F, FontStyle.Bold);
            btnEdgeAuto.BackColor = Color.FromArgb(225, 238, 255);
            btnEdgeAuto.Location = new Point(12, 118);
            btnEdgeAuto.Size = new Size(260, 36);
            btnEdgeAuto.Click += delegate { StartEdgeInstall(false); };
            grpEdge.Controls.Add(btnEdgeAuto);

            btnEdgeLocal = new Button();
            btnEdgeLocal.Text = "选本地安装包安装…";
            btnEdgeLocal.Location = new Point(282, 118);
            btnEdgeLocal.Size = new Size(212, 36);
            btnEdgeLocal.Click += delegate { StartEdgeInstall(true); };
            grpEdge.Controls.Add(btnEdgeLocal);

            btnEdgeRefresh = new Button();
            btnEdgeRefresh.Text = "刷新状态";
            btnEdgeRefresh.Location = new Point(504, 118);
            btnEdgeRefresh.Size = new Size(110, 36);
            btnEdgeRefresh.Click += delegate { RefreshComponentStatus(); };
            grpEdge.Controls.Add(btnEdgeRefresh);

            prgEdge = new ProgressBar();
            prgEdge.Location = new Point(12, 162);
            prgEdge.Size = new Size(744, 13);
            grpEdge.Controls.Add(prgEdge);

            lblEdgeProg = new Label();
            lblEdgeProg.Text = "未开始";
            lblEdgeProg.Location = new Point(12, 179);
            lblEdgeProg.Size = new Size(744, 18);
            lblEdgeProg.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblEdgeProg.ForeColor = Color.DimGray;
            grpEdge.Controls.Add(lblEdgeProg);

            lblEdgeLocalPath = new Label();
            lblEdgeLocalPath.Text = "支持本地 .msi（Windows 安装包）、.cab（官方 CAB 包）与 .exe（离线安装器）格式";
            lblEdgeLocalPath.Location = new Point(12, 197);
            lblEdgeLocalPath.Size = new Size(744, 18);
            lblEdgeLocalPath.Font = MakeFont("Microsoft YaHei", 8F, FontStyle.Regular);
            lblEdgeLocalPath.ForeColor = Color.DimGray;
            grpEdge.Controls.Add(lblEdgeLocalPath);

            // ===== 第 3 个标签页：结束 Agent2API 服务与进程 / 重新运行 =====
            GroupBox grpProcScope = new GroupBox();
            grpProcScope.Text = "1. 选择 Agent2API 程序所在目录（与第 1 页的升级目标目录同步）";
            grpProcScope.Location = new Point(6, 6);
            grpProcScope.Size = new Size(772, 104);

            txtProcTarget = new TextBox();
            txtProcTarget.Location = new Point(12, 22);
            txtProcTarget.Size = new Size(532, 25);
            txtProcTarget.Leave += delegate
            {
                if (txtTarget.Text.Trim() != txtProcTarget.Text.Trim())
                {
                    txtTarget.Text = txtProcTarget.Text.Trim();
                    RefreshTargetInfo();
                }
            };
            grpProcScope.Controls.Add(txtProcTarget);

            btnBrowseProcTarget = new Button();
            btnBrowseProcTarget.Text = "选择目录…";
            btnBrowseProcTarget.Location = new Point(550, 20);
            btnBrowseProcTarget.Size = new Size(102, 28);
            btnBrowseProcTarget.Click += delegate
            {
                if (_running) return;
                string path;
                if (VistaFolderDialog.Show(this, "选择 Agent2API 程序所在目录（顶部地址栏可粘贴完整路径）", txtProcTarget.Text, out path) == DialogResult.OK)
                {
                    txtProcTarget.Text = path;
                    txtTarget.Text = path;
                    RefreshTargetInfo();
                    RefreshProcList();
                }
            };
            grpProcScope.Controls.Add(btnBrowseProcTarget);

            btnAutoProcTarget = new Button();
            btnAutoProcTarget.Text = "自动检测";
            btnAutoProcTarget.Location = new Point(658, 20);
            btnAutoProcTarget.Size = new Size(100, 28);
            btnAutoProcTarget.Click += delegate
            {
                string auto = UpgradeEngine.AutoDetectTargetDir();
                if (auto.Length > 0)
                {
                    txtProcTarget.Text = auto;
                    txtTarget.Text = auto;
                    RefreshTargetInfo();
                    RefreshProcList();
                }
                else
                {
                    MessageBox.Show("没有自动找到 Agent2API 程序目录，请手动点“选择目录…”指定。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            grpProcScope.Controls.Add(btnAutoProcTarget);

            chkProcAll = new CheckBox();
            chkProcAll.Text = "处理全部目录下的 Agent2API 服务与进程（不勾选则只处理上面目录中的实例）【手动清理推荐勾选】";
            chkProcAll.Checked = true;
            chkProcAll.Location = new Point(12, 58);
            chkProcAll.Size = new Size(748, 22);
            chkProcAll.CheckedChanged += delegate { if (!_running) RefreshProcList(); };
            grpProcScope.Controls.Add(chkProcAll);

            Label lblProcScopeHint = new Label();
            lblProcScopeHint.Text = "会停止名称指向 Agent2API 的 Windows 服务，并结束 agent2api-server.exe、Agent2API.exe 桌面窗口及残留的 START.bat 窗口。";
            lblProcScopeHint.ForeColor = Color.DimGray;
            lblProcScopeHint.Font = MakeFont("Microsoft YaHei", 8F, FontStyle.Regular);
            lblProcScopeHint.Location = new Point(12, 81);
            lblProcScopeHint.Size = new Size(748, 20);
            grpProcScope.Controls.Add(lblProcScopeHint);
            tabProc.Controls.Add(grpProcScope);

            GroupBox grpProcAction = new GroupBox();
            grpProcAction.Text = "2. 结束旧服务/进程，或重新启动运行";
            grpProcAction.Location = new Point(6, 114);
            grpProcAction.Size = new Size(772, 100);

            btnStopProc = new Button();
            btnStopProc.Text = "结束 Agent2API 服务与进程";
            btnStopProc.Font = MakeFont("Microsoft YaHei", 10F, FontStyle.Bold);
            btnStopProc.BackColor = Color.FromArgb(255, 228, 224);
            btnStopProc.Location = new Point(12, 22);
            btnStopProc.Size = new Size(232, 36);
            btnStopProc.Click += delegate { ConfirmAndStopProcesses(); };
            grpProcAction.Controls.Add(btnStopProc);

            btnStartProc = new Button();
            btnStartProc.Text = "启动 / 重新运行";
            btnStartProc.Font = MakeFont("Microsoft YaHei", 9.5F, FontStyle.Bold);
            btnStartProc.BackColor = Color.FromArgb(224, 244, 228);
            btnStartProc.Location = new Point(250, 22);
            btnStartProc.Size = new Size(146, 36);
            btnStartProc.Click += delegate { ConfirmAndStartAgent(); };
            grpProcAction.Controls.Add(btnStartProc);

            btnRefreshProc = new Button();
            btnRefreshProc.Text = "刷新状态";
            btnRefreshProc.Location = new Point(404, 22);
            btnRefreshProc.Size = new Size(96, 36);
            btnRefreshProc.Click += delegate { if (!_running) RefreshProcList(); };
            grpProcAction.Controls.Add(btnRefreshProc);

            btnOpenProcDir = new Button();
            btnOpenProcDir.Text = "打开所在目录";
            btnOpenProcDir.Location = new Point(508, 22);
            btnOpenProcDir.Size = new Size(118, 36);
            btnOpenProcDir.Click += delegate
            {
                string dir = txtProcTarget.Text.Trim().Trim('"');
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Process.Start("explorer.exe", QuoteArg(dir));
                else
                    MessageBox.Show("该目录不存在，请先选择有效的程序目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            grpProcAction.Controls.Add(btnOpenProcDir);

            Button btnAdminProc = new Button();
            btnAdminProc.Text = "管理员重开本工具";
            btnAdminProc.Location = new Point(634, 22);
            btnAdminProc.Size = new Size(128, 36);
            btnAdminProc.Click += delegate { if (!_running) RelaunchAsAdmin(false); };
            grpProcAction.Controls.Add(btnAdminProc);

            lblProcSummary = new Label();
            lblProcSummary.Location = new Point(12, 68);
            lblProcSummary.Size = new Size(748, 24);
            lblProcSummary.Font = MakeFont("Microsoft YaHei", 8.5F, FontStyle.Regular);
            lblProcSummary.ForeColor = Color.DimGray;
            lblProcSummary.Text = "尚未刷新状态";
            grpProcAction.Controls.Add(lblProcSummary);
            tabProc.Controls.Add(grpProcAction);

            lstProc = new ListView();
            lstProc.Location = new Point(6, 220);
            lstProc.Size = new Size(772, 232);
            lstProc.View = View.Details;
            lstProc.FullRowSelect = true;
            lstProc.GridLines = true;
            lstProc.Columns.Add("类型", 56);
            lstProc.Columns.Add("名称 / PID", 210);
            lstProc.Columns.Add("状态", 78);
            lstProc.Columns.Add("程序路径", 408);
            lstProc.DoubleClick += delegate { if (!_running) RefreshProcList(); };
            tabProc.Controls.Add(lstProc);

            tabMain.SelectedIndexChanged += delegate
            {
                if (_running) return;
                if (tabMain.SelectedTab == tabProc)
                {
                    if (string.IsNullOrWhiteSpace(txtProcTarget.Text) && !string.IsNullOrWhiteSpace(txtTarget.Text))
                        txtProcTarget.Text = txtTarget.Text;
                    RefreshProcList();
                }
            };

            // 底部公共状态栏（三个标签页共用）
            btnAdmin = new Button();
            btnAdmin.Text = "以管理员身份重启";
            btnAdmin.Location = new Point(10, 530);
            btnAdmin.Size = new Size(168, 28);
            btnAdmin.Click += delegate { RelaunchAsAdmin(); };
            this.Controls.Add(btnAdmin);

            Label lblCacheHint = new Label();
            lblCacheHint.Text = "安装包缓存于 %TEMP%\\Agent2API-Setup\\，已校验一致的缓存文件不会重复下载";
            lblCacheHint.Location = new Point(188, 535);
            lblCacheHint.Size = new Size(484, 20);
            lblCacheHint.Font = MakeFont("Microsoft YaHei", 8F, FontStyle.Regular);
            lblCacheHint.ForeColor = Color.DimGray;
            this.Controls.Add(lblCacheHint);

            btnClose = new Button();
            btnClose.Text = "退出";
            btnClose.Location = new Point(680, 530);
            btnClose.Size = new Size(124, 28);
            btnClose.Click += delegate { if (!_running) this.Close(); };
            this.Controls.Add(btnClose);

            progressBar = new ProgressBar();
            progressBar.Location = new Point(12, 564);
            progressBar.Size = new Size(792, 13);
            this.Controls.Add(progressBar);

            lblStatus = new Label();
            lblStatus.Text = "就绪";
            lblStatus.Location = new Point(12, 581);
            lblStatus.Size = new Size(792, 20);
            lblStatus.ForeColor = Color.DimGray;
            this.Controls.Add(lblStatus);

            txtLog = new TextBox();
            txtLog.Location = new Point(12, 604);
            txtLog.Size = new Size(792, 92);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.White;
            txtLog.Font = MakeFont("Consolas", 8.5F, FontStyle.Regular);
            this.Controls.Add(txtLog);

            this.DragEnter += OnDragEnter;
            this.DragDrop += OnDragDrop;
            txtPackage.DragEnter += OnDragEnter;
            txtPackage.DragDrop += OnDragDrop;
            txtTarget.DragEnter += OnTargetDragEnter;
            txtTarget.DragDrop += OnTargetDragDrop;
            txtOldDir.DragEnter += OnTargetDragEnter;
            txtOldDir.DragDrop += OnOldDirDragDrop;
        }

        private void UpdateOldControlsState()
        {
            bool fromOld = chkFromOldDir.Checked;
            txtOldDir.Enabled = fromOld;
            btnBrowseOld.Enabled = fromOld && !_running;
            if (!fromOld)
            {
                lblOldDirInfo.Text = "可选“保留目标目录原有的 data”原地升级，或勾选上方“从指定的旧程序文件夹读取数据”并指定来源文件夹。";
                lblOldDirInfo.ForeColor = Color.DimGray;
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            else e.Effect = DragDropEffects.None;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            if (_running) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null && paths.Length > 0) SetPackagePath(paths[0]);
        }

        private void OnTargetDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            else e.Effect = DragDropEffects.None;
        }

        private void OnTargetDragDrop(object sender, DragEventArgs e)
        {
            if (_running) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            if (Directory.Exists(paths[0]))
            {
                txtTarget.Text = paths[0];
                RefreshTargetInfo();
            }
        }

        private void OnOldDirDragDrop(object sender, DragEventArgs e)
        {
            if (_running) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            if (Directory.Exists(paths[0]))
            {
                if (!chkFromOldDir.Checked) chkFromOldDir.Checked = true;
                txtOldDir.Text = paths[0];
                UpdateOldControlsState();
                RefreshOldDirInfo();
            }
        }

        private void BrowsePackageFolder()
        {
            if (_running) return;
            string path;
            if (VistaFolderDialog.Show(this, "选择解压后的升级包文件夹（也可在顶部地址栏粘贴完整路径）", txtPackage.Text, out path) == DialogResult.OK)
            {
                SetPackagePath(path);
            }
        }

        private void BrowsePackageZip()
        {
            if (_running) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.AutoUpgradeEnabled = true;
                dlg.Title = "请选择 Agent2API 升级 ZIP 压缩包";
                dlg.Filter = "ZIP 压缩包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK) SetPackagePath(dlg.FileName);
            }
        }

        private void BrowseTargetDir()
        {
            if (_running) return;
            string path;
            if (VistaFolderDialog.Show(this, "选择本次要升级的目标目录（也可在顶部地址栏粘贴完整路径）", txtTarget.Text, out path) == DialogResult.OK)
            {
                txtTarget.Text = path;
                RefreshTargetInfo();
            }
        }

        private void BrowseOldDataDir()
        {
            if (_running) return;
            string path;
            if (VistaFolderDialog.Show(this, "选择旧程序文件夹（也可选 data 目录；支持顶部地址栏粘贴完整路径）", txtOldDir.Text, out path) == DialogResult.OK)
            {
                txtOldDir.Text = path;
                RefreshOldDirInfo();
            }
        }

        private void SetPackagePath(string path)
        {
            txtPackage.Text = path;
            RefreshTargetInfo();
            RefreshPackageInfo();
        }

        private void RefreshPackageInfo()
        {
            try
            {
                PackageInfo info = UpgradeEngine.InspectPackage(txtPackage.Text.Trim(), txtTarget.Text.Trim());
                lblPkgInfo.Text = info.Summary;
                lblPkgInfo.ForeColor = Color.FromArgb(0, 110, 40);

                string targetArch = UpgradeEngine.GetExeArch(UpgradeEngine.GetTargetExePath(txtTarget.Text));
                if (targetArch != "unknown" && info.Arch != "unknown" && targetArch != info.Arch)
                {
                    lblPkgInfo.ForeColor = Color.Firebrick;
                    lblPkgInfo.Text = "架构不匹配：旧程序是 " + targetArch + "，升级包是 " + info.Arch + "。请换对应架构的包。\n" + info.Summary;
                }
            }
            catch (Exception ex)
            {
                lblPkgInfo.Text = "检查未通过：" + ex.Message.Replace("\n", " ");
                lblPkgInfo.ForeColor = Color.Firebrick;
            }
        }

        private void RefreshTargetInfo()
        {
            string dir = txtTarget.Text.Trim().Trim('"');
            if (dir.Length == 0)
            {
                lblTargetInfo.Text = "请指定旧程序目录";
                lblTargetInfo.ForeColor = Color.DimGray;
                return;
            }
            string exe = Path.Combine(dir, "agent2api-server.exe");
            if (File.Exists(exe))
            {
                string arch = UpgradeEngine.GetExeArch(exe);
                FileInfo fi = new FileInfo(exe);
                bool hasDb = File.Exists(Path.Combine(dir, "data", "agent2api.db"));
                lblTargetInfo.Text = string.Format("找到旧主程序（架构 {0}，{1:N1} MB，修改时间 {2:yyyy-MM-dd HH:mm}）\n{3}",
                    arch, fi.Length / 1048576.0, fi.LastWriteTime,
                    hasDb ? "目标目录当前已有 data 数据库" : "目标目录当前没有 data\\agent2api.db");
                lblTargetInfo.ForeColor = Color.FromArgb(0, 110, 40);

                if (!string.IsNullOrWhiteSpace(txtPackage.Text) && txtPackage.Text.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        PackageInfo pi = UpgradeEngine.InspectPackage(txtPackage.Text.Trim(), dir);
                        if (pi.Arch != "unknown" && arch != "unknown" && pi.Arch != arch)
                        {
                            lblPkgInfo.ForeColor = Color.Firebrick;
                            lblPkgInfo.Text = "架构不匹配：旧程序是 " + arch + "，升级包是 " + pi.Arch + "。请换对应架构的包。";
                        }
                    }
                    catch { }
                }
            }
            else
            {
                lblTargetInfo.Text = "该目录下没有找到 agent2api-server.exe，请确认是否选对旧程序文件夹。";
                lblTargetInfo.ForeColor = Color.Firebrick;
            }
        }

        private void RefreshOldDirInfo()
        {
            if (!chkFromOldDir.Checked) return;
            string raw = txtOldDir.Text.Trim().Trim('"');
            if (raw.Length == 0)
            {
                lblOldDirInfo.Text = "请点击右侧“选旧文件夹…”选择旧程序目录（源文件夹只读不写）。";
                lblOldDirInfo.ForeColor = Color.DimGray;
                return;
            }
            string resolved = UpgradeEngine.ResolveOldDataDir(raw);
            if (resolved.Length == 0)
            {
                lblOldDirInfo.Text = "未在该路径下找到有效的 data（需包含 agent2api.db 或 account.key）：" + raw;
                lblOldDirInfo.ForeColor = Color.Firebrick;
                return;
            }
            bool hasDb = File.Exists(Path.Combine(resolved, "agent2api.db"));
            bool hasKey = File.Exists(Path.Combine(resolved, "account.key"));
            bool hasPlugins = Directory.Exists(Path.Combine(resolved, "plugins"));
            lblOldDirInfo.Text = "识别到的源 data 目录：" + resolved + "\n包含："
                + (hasDb ? "账号数据库 " : "") + (hasKey ? "密钥 account.key " : "") + (hasPlugins ? "已装插件 " : "")
                + "（导入后源文件夹保持不变；目标原 data 会先备份）";
            lblOldDirInfo.ForeColor = (hasDb || hasKey) ? Color.FromArgb(0, 110, 40) : Color.Firebrick;
        }

        private void AppendLog(string line)
        {
            if (txtLog.InvokeRequired)
            {
                txtLog.BeginInvoke(new Action<string>(AppendLog), line);
                return;
            }
            if (txtLog.TextLength > 40000) txtLog.Text = txtLog.Text.Substring(20000);
            txtLog.AppendText(line + Environment.NewLine);
        }

        private void SetInputsEnabled(bool enabled)
        {
            tabMain.Enabled = enabled;
            txtPackage.Enabled = enabled;
            txtTarget.Enabled = enabled;
            btnPkgFolder.Enabled = enabled;
            btnPkgZip.Enabled = enabled;
            btnBrowseTarget.Enabled = enabled;
            btnAutoTarget.Enabled = enabled;
            chkKeepData.Enabled = enabled;
            chkFromOldDir.Enabled = enabled;
            chkAutoStart.Enabled = enabled;
            btnUpgrade.Enabled = enabled;
            btnAdmin.Enabled = enabled;
            btnClose.Text = enabled ? "退出" : "运行中…";
            btnClose.Enabled = enabled;
            UpdateOldControlsState();
            if (enabled) txtOldDir.Enabled = chkFromOldDir.Checked;
            UseWaitCursor = !enabled;
        }

        private void ConfirmAndStartUpgrade()
        {
            if (_running) return;

            string pkg = txtPackage.Text.Trim().Trim('"');
            string target = txtTarget.Text.Trim().Trim('"');

            try
            {
                PackageInfo pi = UpgradeEngine.InspectPackage(pkg, target);
                lblPkgInfo.Text = pi.Summary;
                lblPkgInfo.ForeColor = Color.FromArgb(0, 110, 40);
            }
            catch (Exception ex)
            {
                MessageBox.Show("升级包检查未通过：\n\n" + ex.Message, "请检查升级包", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string exeCheck = Path.Combine(target, "agent2api-server.exe");
            if (!File.Exists(exeCheck))
            {
                MessageBox.Show("旧程序目录下没有找到 agent2api-server.exe，请确认目录：\n" + target, "请检查旧目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool fromOld = chkFromOldDir.Checked;
            bool keepData = chkKeepData.Checked;
            bool autoStart = chkAutoStart.Checked;
            string oldDir = txtOldDir.Text.Trim().Trim('"');

            if (fromOld)
            {
                string resolved = UpgradeEngine.ResolveOldDataDir(oldDir);
                if (resolved.Length == 0)
                {
                    MessageBox.Show("指定的旧数据文件夹里没有找到有效的 data，请重新选择来源文件夹：\n" + oldDir, "请检查数据来源", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("请确认以下升级信息：");
            sb.AppendLine();
            sb.AppendLine("【升级包】" + pkg);
            sb.AppendLine("【升级目标目录】" + target);
            if (fromOld)
            {
                sb.AppendLine("【数据来源】从指定的旧程序文件夹导入 data：");
                sb.AppendLine("   " + UpgradeEngine.ResolveOldDataDir(oldDir));
                sb.AppendLine("   （源旧文件夹只读不改；目标目录原 data 会被替换，但会先备份）");
            }
            else if (keepData)
            {
                sb.AppendLine("【数据来源】保留目标目录原有 data（原地升级，账号与设置不变）");
            }
            else
            {
                sb.AppendLine("【数据来源】不保留（清空目标 data，需重新登录配置；原数据会先备份）");
            }
            sb.AppendLine("【完成后自动启动】" + (autoStart ? "是" : "否"));
            sb.AppendLine();
            sb.AppendLine("程序会自动终止相关旧进程，并先把目标目录完整备份到旁边的 Agent2API-backup- 文件夹。");
            sb.AppendLine();
            sb.Append("是否立即开始升级？");

            DialogResult dr = MessageBox.Show(this, sb.ToString(), "确认升级",
                MessageBoxButtons.YesNo, (fromOld || !keepData) ? MessageBoxIcon.Warning : MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            _running = true;
            SetInputsEnabled(false);
            progressBar.Value = 0;
            lblStatus.Text = "正在升级，请勿关闭窗口…";

            BackgroundWorker bw = new BackgroundWorker();
            bw.WorkerReportsProgress = true;
            bw.WorkerSupportsCancellation = false;

            UpgradeOptions opts = new UpgradeOptions
            {
                PackagePath = pkg,
                TargetDir = target,
                KeepData = keepData,
                AutoStart = autoStart,
                OldDataSourceDir = fromOld ? oldDir : "",
                SelfPath = Application.ExecutablePath
            };

            bw.DoWork += delegate(object s, DoWorkEventArgs e)
            {
                BackgroundWorker worker = (BackgroundWorker)s;
                e.Result = UpgradeEngine.Run(
                    opts,
                    delegate(string m) { worker.ReportProgress(-1, m); },
                    delegate(int p) { worker.ReportProgress(p); });
            };

            bw.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                if (e.UserState is string)
                {
                    string msg = (string)e.UserState;
                    AppendLog(msg);
                    lblStatus.Text = msg.Length > 90 ? msg.Substring(0, 90) + "…" : msg;
                }
                else if (e.ProgressPercentage >= 0)
                {
                    progressBar.Value = Math.Min(100, Math.Max(0, e.ProgressPercentage));
                }
            };

            bw.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                _running = false;
                SetInputsEnabled(true);
                if (e.Error != null)
                {
                    progressBar.Value = 0;
                    lblStatus.Text = "升级异常中断";
                    AppendLog("[异常] " + e.Error.Message);
                    MessageBox.Show("升级过程中出现异常：\n\n" + e.Error.Message, "升级失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                UpgradeResult r = e.Result as UpgradeResult;
                if (r != null && r.Success)
                {
                    progressBar.Value = 100;
                    lblStatus.Text = "升级完成（成功）";
                    MessageBox.Show(r.Message, "升级完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    RefreshTargetInfo();
                }
                else
                {
                    lblStatus.Text = "升级未完成";
                    if (r != null && r.NeedsAdmin)
                    {
                        DialogResult elev = MessageBox.Show(
                            "升级因权限不足或文件被其他程序占用而中断：\n\n" + (r != null ? r.Message : "") + "\n\n是否立即以管理员身份重新打开升级工具？（已填写的路径和选项全部保留）",
                            "需要管理员权限", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                        if (elev == DialogResult.Yes)
                        {
                            if (RelaunchAsAdmin())
                            {
                                this.Close();
                                return;
                            }
                        }
                    }
                    else
                    {
                        MessageBox.Show(r != null ? r.Message : "未知错误", "升级未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            };

            AppendLog("====================================================");
            AppendLog("开始升级  时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            bw.RunWorkerAsync();
        }

        private void RefreshProcList()
        {
            try
            {
                string target = txtProcTarget.Text.Trim().Trim('"');
                bool all = chkProcAll.Checked;
                AgentSnapshot snap = AgentProcessControl.GetSnapshot(target, all);
                lstProc.Items.Clear();
                foreach (AgentServiceItem s in snap.Services)
                {
                    string statusCn = s.Status == "Running" ? "运行中" : (s.Status == "Stopped" ? "已停止" : s.Status);
                    ListViewItem it = new ListViewItem("服务");
                    it.SubItems.Add(s.Name);
                    it.SubItems.Add(statusCn);
                    it.SubItems.Add(s.Path);
                    if (statusCn == "运行中") it.ForeColor = Color.FromArgb(0, 110, 40);
                    lstProc.Items.Add(it);
                }
                foreach (AgentProcessItem p in snap.Processes)
                {
                    ListViewItem it = new ListViewItem("进程");
                    it.SubItems.Add(p.Name + " (PID " + p.Pid + ")");
                    it.SubItems.Add(string.IsNullOrEmpty(p.Path) ? "运行中(路径未知)" : "运行中");
                    it.SubItems.Add(string.IsNullOrEmpty(p.Path) ? "(路径未知：高权限或其他会话进程，建议管理员模式处理)" : p.Path);
                    lstProc.Items.Add(it);
                }
                int runningSvc = 0;
                foreach (AgentServiceItem s in snap.Services)
                    if (s.Status == "Running" || s.Status == "StartPending") runningSvc++;
                lblProcSummary.Text = string.Format("当前匹配：{0} 个相关服务（运行中 {1} 个），{2} 个运行中的进程  [范围：{3}]",
                    snap.Services.Count, runningSvc, snap.Processes.Count, all ? "全部目录" : target);
                lblProcSummary.ForeColor = (runningSvc > 0 || snap.Processes.Count > 0) ? Color.FromArgb(150, 60, 0) : Color.FromArgb(0, 110, 40);
            }
            catch (Exception ex)
            {
                lblProcSummary.Text = "刷新状态失败：" + ex.Message;
                lblProcSummary.ForeColor = Color.Firebrick;
            }
        }

        private void ConfirmAndStopProcesses()
        {
            if (_running) return;
            string target = txtProcTarget.Text.Trim().Trim('"');
            bool all = chkProcAll.Checked;
            if (!all && (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target)))
            {
                MessageBox.Show("未勾选“处理全部目录”时，请先选择一个存在的程序目录。", "请检查目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            AgentSnapshot snap = AgentProcessControl.GetSnapshot(target, all);
            int runningSvc = 0;
            foreach (AgentServiceItem s in snap.Services)
                if (s.Status != "Stopped") runningSvc++;

            int targetProcCount = 0;
            int unknownPathCount = 0;
            foreach (AgentProcessItem p in snap.Processes)
            {
                if (all || p.InTargetDir) targetProcCount++;
                else unknownPathCount++;
            }

            if (runningSvc == 0 && targetProcCount == 0)
            {
                RefreshProcList();
                lblStatus.Text = "当前目录未发现正在运行的 Agent2API 进程";
                string extraTip = unknownPathCount > 0
                    ? "\n\n注意：检测到 " + unknownPathCount + " 个路径未知的 agent2api-server.exe 进程（可能以高权限/服务身份在其他目录运行）。如需一并结束，请勾选“处理全部目录”并点“以管理员身份重启”。"
                    : "\n（如需处理其他目录，可勾选“处理全部目录”或点“以管理员身份重启”）";
                MessageBox.Show("当前范围内没有发现正在运行的 Agent2API 服务或进程。" + extraTip,
                    "无需停止", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("确定要结束以下 Agent2API 服务与进程吗？");
            sb.AppendLine();
            sb.AppendLine("【范围】" + (all ? "全部目录下的所有 Agent2API 实例" : "目录 " + target));
            sb.AppendLine("【将停止的服务】" + runningSvc + " 个（未停止状态）");
            sb.AppendLine("【将结束的进程】" + targetProcCount + " 个（另会清理关联的残留 START.bat 窗口）");
            if (unknownPathCount > 0)
                sb.AppendLine("【暂不处理的路径未知进程】" + unknownPathCount + " 个（需勾选全部目录并以管理员身份运行才能确认清理）");
            sb.AppendLine();
            int shown = 0;
            foreach (AgentServiceItem s in snap.Services)
            {
                if (shown++ >= 8) break;
                sb.AppendLine("  服务：" + s.Name + "（" + s.Status + "）");
            }
            foreach (AgentProcessItem p in snap.Processes)
            {
                if (shown++ >= 12) break;
                sb.AppendLine("  进程：PID " + p.Pid + "  " + p.Path);
            }
            sb.AppendLine();
            sb.Append("结束后即可手动覆盖文件；替换完成后可再点“启动 / 重新运行”。是否继续？");

            if (MessageBox.Show(this, sb.ToString(), "确认结束 Agent2API 服务与进程",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            _running = true;
            SetInputsEnabled(false);
            progressBar.Value = 5;
            lblStatus.Text = "正在结束 Agent2API 服务与进程…";

            BackgroundWorker bw = new BackgroundWorker();
            bw.WorkerReportsProgress = true;
            bw.DoWork += delegate(object s, DoWorkEventArgs e)
            {
                BackgroundWorker worker = (BackgroundWorker)s;
                e.Result = AgentProcessControl.StopAll(target, all, delegate(string m) { worker.ReportProgress(-1, m); });
            };
            bw.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                if (e.UserState is string)
                {
                    string m = (string)e.UserState;
                    AppendLog(m);
                    lblStatus.Text = m.Length > 90 ? m.Substring(0, 90) + "…" : m;
                    if (progressBar.Value < 90) progressBar.Value = Math.Min(90, progressBar.Value + 8);
                }
            };
            bw.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                _running = false;
                SetInputsEnabled(true);
                RefreshProcList();
                if (e.Error != null)
                {
                    progressBar.Value = 0;
                    lblStatus.Text = "结束进程时发生异常";
                    MessageBox.Show("操作出现异常：\n" + e.Error.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                AgentStopResult r = e.Result as AgentStopResult;
                if (r != null && r.Success)
                {
                    progressBar.Value = 100;
                    lblStatus.Text = "Agent2API 服务与进程已全部结束";
                    MessageBox.Show(r.Message, "已完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    lblStatus.Text = "部分服务或进程未停止";
                    string msg = r != null ? r.Message : "未知错误";
                    if (r != null && r.NeedsAdmin)
                    {
                        if (MessageBox.Show(this, msg + "\n\n是否立即以管理员身份重新打开并自动执行结束操作？", "需要管理员权限",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        {
                            if (RelaunchAsAdmin(true)) this.Close();
                        }
                    }
                    else
                    {
                        MessageBox.Show(msg, "未完全停止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            };
            AppendLog("====================================================");
            AppendLog("手动结束服务与进程  时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            bw.RunWorkerAsync();
        }

        private void ConfirmAndStartAgent()
        {
            if (_running) return;
            string target = txtProcTarget.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
            {
                MessageBox.Show("请先选择一个存在的 Agent2API 程序目录。", "请检查目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _running = true;
            SetInputsEnabled(false);
            progressBar.Value = 10;
            lblStatus.Text = "正在启动 Agent2API…";

            BackgroundWorker bw = new BackgroundWorker();
            bw.WorkerReportsProgress = true;
            bw.DoWork += delegate(object s, DoWorkEventArgs e)
            {
                BackgroundWorker worker = (BackgroundWorker)s;
                bool ok = AgentProcessControl.StartAgent(target, delegate(string m) { worker.ReportProgress(-1, m); });
                e.Result = ok;
            };
            bw.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                if (e.UserState is string)
                {
                    AppendLog((string)e.UserState);
                    lblStatus.Text = (string)e.UserState;
                }
            };
            bw.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                _running = false;
                SetInputsEnabled(true);
                progressBar.Value = e.Error == null && (e.Result is bool && (bool)e.Result) ? 100 : 0;
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 1800;
                t.Tick += delegate
                {
                    t.Stop();
                    t.Dispose();
                    RefreshProcList();
                };
                t.Start();
                if (e.Error != null)
                {
                    lblStatus.Text = "启动异常";
                    MessageBox.Show("启动时发生异常：\n" + e.Error.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else if (e.Result is bool && (bool)e.Result)
                {
                    lblStatus.Text = "已发起启动（稍后可点“刷新状态”查看）";
                }
                else
                {
                    lblStatus.Text = "启动未完成";
                    MessageBox.Show("未能启动 Agent2API，请查看下方日志确认原因，或检查目录内文件是否完整。", "启动未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            AppendLog("====================================================");
            AppendLog("手动启动 Agent2API  时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            bw.RunWorkerAsync();
        }

        private static string GetArchChoice(ComboBox cbo)
        {
            if (cbo.SelectedIndex == 1) return "x86";
            if (cbo.SelectedIndex == 2) return "x64";
            return "auto";
        }

        private void RefreshComponentStatus()
        {
            try
            {
                string wv = WebViewEdgeInstaller.GetInstalledVersion("wv2");
                if (wv.Length > 0)
                {
                    lblWv2Ver.Text = "当前已安装 WebView2 版本：" + wv;
                    lblWv2Ver.ForeColor = Color.FromArgb(0, 120, 50);
                }
                else
                {
                    lblWv2Ver.Text = "当前未安装 WebView2 运行库";
                    lblWv2Ver.ForeColor = Color.DarkOrange;
                }

                string ev = WebViewEdgeInstaller.GetInstalledVersion("edge");
                if (ev.Length > 0)
                {
                    lblEdgeVer.Text = "当前已安装 Edge 版本：" + ev;
                    lblEdgeVer.ForeColor = Color.FromArgb(0, 120, 50);
                }
                else
                {
                    lblEdgeVer.Text = "当前未安装 Edge 浏览器";
                    lblEdgeVer.ForeColor = Color.DarkOrange;
                }
            }
            catch { }
        }

        private void StartWv2Install(bool useLocal)
        {
            if (_running) return;
            ComponentInstallOptions opts = new ComponentInstallOptions();
            opts.Kind = "wv2";
            opts.Arch = GetArchChoice(cboWv2Arch);
            opts.CacheDir = WebViewEdgeInstaller.DefaultCacheDir();
            opts.Quiet = false;

            StringBuilder sb = new StringBuilder();
            if (useLocal)
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.AutoUpgradeEnabled = true;
                    dlg.Title = "请选择本地 WebView2 安装包（如 MicrosoftEdgeWebView2RuntimeInstaller...exe）";
                    dlg.Filter = "WebView2 安装程序 (*.exe)|*.exe|所有文件 (*.*)|*.*";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    _wv2LocalFile = dlg.FileName;
                }
                opts.LocalFile = _wv2LocalFile;
                opts.Wv2LocalArgs = cboWv2Args.SelectedIndex == 1 ? "/silent /install" : "--msedgewebview --system-level";
                lblWv2LocalPath.Text = "已选本地安装包：" + _wv2LocalFile;

                sb.AppendLine("即将使用本地安装包安装 WebView2：");
                sb.AppendLine(_wv2LocalFile);
                sb.AppendLine();
                sb.AppendLine("【执行命令】\"" + Path.GetFileName(_wv2LocalFile) + "\" " + opts.Wv2LocalArgs);
                sb.AppendLine("（将以管理员权限启动安装器，UAC 弹窗请点击“是”；源文件不会被修改）");
            }
            else
            {
                opts.Wv2LocalArgs = "--msedgewebview --system-level";
                string archShow = WebViewEdgeInstaller.ResolveArch(opts.Arch);
                sb.AppendLine("即将自动下载并离线安装 WebView2 运行库：");
                sb.AppendLine();
                sb.AppendLine("【版本】109.0.1518.140（Win7 最终支持版本）");
                sb.AppendLine("【架构】" + archShow);
                sb.AppendLine("【下载源】微软官方更新目录（Update Catalog）直链");
                sb.AppendLine("【安装方式】自动提取包内 mini_installer 并执行：");
                sb.AppendLine("   --msedgewebview --system-level");
                sb.AppendLine("【缓存目录】" + opts.CacheDir + "（校验一致的缓存不重复下载）");
                sb.AppendLine();
                sb.AppendLine("安装时若弹出 UAC 管理员授权窗口，请点击“是”。");
            }
            sb.AppendLine();
            sb.Append("是否立即开始？");

            if (MessageBox.Show(this, sb.ToString(), "确认安装 WebView2", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            RunComponentTask(opts, 1, "WebView2");
        }

        private void StartEdgeInstall(bool useLocal)
        {
            if (_running) return;
            ComponentInstallOptions opts = new ComponentInstallOptions();
            opts.Kind = "edge";
            opts.Arch = GetArchChoice(cboEdgeArch);
            opts.CacheDir = WebViewEdgeInstaller.DefaultCacheDir();
            opts.Quiet = false;

            StringBuilder sb = new StringBuilder();
            if (useLocal)
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.AutoUpgradeEnabled = true;
                    dlg.Title = "请选择本地 Edge 安装包（.msi / .cab / .exe）";
                    dlg.Filter = "Edge 安装包 (*.msi;*.cab;*.exe)|*.msi;*.cab;*.exe|所有文件 (*.*)|*.*";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    _edgeLocalFile = dlg.FileName;
                }
                opts.LocalFile = _edgeLocalFile;
                lblEdgeLocalPath.Text = "已选本地安装包：" + _edgeLocalFile;

                sb.AppendLine("即将使用本地安装包安装 Edge：");
                sb.AppendLine(_edgeLocalFile);
                sb.AppendLine();
                sb.AppendLine("（.msi 将调用 msiexec 安装；.cab 先解包再安装；.exe 使用 /silent /install。将以管理员权限运行，UAC 请点击“是”）");
            }
            else
            {
                string archShow = WebViewEdgeInstaller.ResolveArch(opts.Arch);
                sb.AppendLine("即将自动下载并离线安装 Edge 浏览器：");
                sb.AppendLine();
                sb.AppendLine("【版本】109.0.1518.140 企业离线版（Win7 最终支持版本）");
                sb.AppendLine("【架构】" + archShow);
                sb.AppendLine("【下载源】微软官方更新目录（Update Catalog）直链");
                sb.AppendLine("【安装方式】下载 CAB -> 系统 expand.exe 解出 MSI -> msiexec /passive /norestart");
                sb.AppendLine("【缓存目录】" + opts.CacheDir + "（校验一致的缓存不重复下载）");
                sb.AppendLine();
                sb.AppendLine("安装时若弹出 UAC 管理员授权窗口，请点击“是”。");
            }
            sb.AppendLine();
            sb.Append("是否立即开始？");

            if (MessageBox.Show(this, sb.ToString(), "确认安装 Edge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            RunComponentTask(opts, 2, "Edge");
        }

        private void RunComponentTask(ComponentInstallOptions opts, int whichBar, string titleLabel)
        {
            _running = true;
            SetInputsEnabled(false);
            progressBar.Value = 0;
            if (whichBar == 1) { prgWv2.Value = 0; lblWv2Prog.Text = "准备中…"; }
            else { prgEdge.Value = 0; lblEdgeProg.Text = "准备中…"; }
            lblStatus.Text = "正在安装 " + titleLabel + "，请勿关闭窗口…";

            BackgroundWorker bw = new BackgroundWorker();
            bw.WorkerReportsProgress = true;

            bw.DoWork += delegate(object s, DoWorkEventArgs e)
            {
                BackgroundWorker worker = (BackgroundWorker)s;
                e.Result = WebViewEdgeInstaller.Run(
                    opts,
                    delegate(string m) { worker.ReportProgress(-1, m); },
                    delegate(int p) { worker.ReportProgress(-2, new int[] { whichBar, p }); },
                    delegate(string askMsg)
                    {
                        if (this.IsDisposed || !this.IsHandleCreated) return true;
                        bool ans = true;
                        this.Invoke((MethodInvoker)delegate
                        {
                            ans = MessageBox.Show(this, askMsg, "已安装检测", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                        });
                        return ans;
                    });
            };

            bw.ProgressChanged += delegate(object s, ProgressChangedEventArgs e)
            {
                int[] pair = e.UserState as int[];
                if (pair != null && pair.Length >= 2)
                {
                    int val = Math.Max(0, Math.Min(100, pair[1]));
                    if (pair[0] == 1) prgWv2.Value = val;
                    else prgEdge.Value = val;
                    progressBar.Value = val;
                    return;
                }
                if (e.UserState is string)
                {
                    string msg = (string)e.UserState;
                    AppendLog(msg);
                    lblStatus.Text = msg.Length > 90 ? msg.Substring(0, 90) + "…" : msg;
                    string shortMsg = msg.Length > 105 ? msg.Substring(0, 105) + "…" : msg;
                    if (whichBar == 1) lblWv2Prog.Text = shortMsg;
                    else lblEdgeProg.Text = shortMsg;
                }
            };

            bw.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
            {
                _running = false;
                SetInputsEnabled(true);
                RefreshComponentStatus();

                if (e.Error != null)
                {
                    lblStatus.Text = titleLabel + " 安装异常中断";
                    AppendLog("[异常] " + e.Error.ToString());
                    MessageBox.Show(titleLabel + " 安装过程中出现异常：\n\n" + e.Error.Message, "组件安装未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                ComponentInstallResult r = e.Result as ComponentInstallResult;
                if (r != null && r.Success)
                {
                    if (!r.Skipped)
                    {
                        progressBar.Value = 100;
                        if (whichBar == 1) { prgWv2.Value = 100; lblWv2Prog.Text = "已完成（版本 " + r.VersionAfter + "）"; }
                        else { prgEdge.Value = 100; lblEdgeProg.Text = "已完成（版本 " + r.VersionAfter + "）"; }
                    }
                    else
                    {
                        if (whichBar == 1) lblWv2Prog.Text = "已跳过（保留现有版本 " + r.VersionAfter + "）";
                        else lblEdgeProg.Text = "已跳过（保留现有版本 " + r.VersionAfter + "）";
                    }
                    lblStatus.Text = r.Message.Replace("\r", " ").Replace("\n", " ");
                    MessageBox.Show(r.Message, "组件安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    string msg = r != null ? r.Message : "未知错误";
                    lblStatus.Text = titleLabel + " 安装未完成";
                    AppendLog("[失败] " + msg);
                    MessageBox.Show(msg, "组件安装未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            AppendLog("====================================================");
            AppendLog("开始安装 " + titleLabel + "  时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            bw.RunWorkerAsync();
        }

        private string QuoteArg(string s)
        {
            return "\"" + (s ?? "").Replace("\"", "\\\"") + "\"";
        }

        private bool RelaunchAsAdmin()
        {
            return RelaunchAsAdmin(false);
        }

        private bool RelaunchAsAdmin(bool autoStopAfter)
        {
            try
            {
                string activeTarget = tabMain.SelectedTab == tabProc ? txtProcTarget.Text.Trim() : txtTarget.Text.Trim();
                StringBuilder args = new StringBuilder();
                args.Append("/package ").Append(QuoteArg(txtPackage.Text.Trim()));
                args.Append(" /target ").Append(QuoteArg(activeTarget));
                args.Append(" /keepdata:").Append(chkKeepData.Checked ? "true" : "false");
                args.Append(" /autostart:").Append(chkAutoStart.Checked ? "true" : "false");
                args.Append(" /fromold:").Append(chkFromOldDir.Checked ? "true" : "false");
                if (chkFromOldDir.Checked) args.Append(" /olddata ").Append(QuoteArg(txtOldDir.Text.Trim()));
                if (tabMain.SelectedTab == tabComp) args.Append(" /tab:comp");
                if (tabMain.SelectedTab == tabProc) args.Append(" /tab:proc");
                if (autoStopAfter) args.Append(" /autostop:true");

                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.Arguments = args.ToString();
                Process.Start(psi);
                return true;
            }
            catch (Win32Exception wex)
            {
                if (wex.NativeErrorCode == 1223)
                    MessageBox.Show("已取消管理员授权。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    MessageBox.Show("无法以管理员身份启动：" + wex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法以管理员身份启动：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
    }
}
