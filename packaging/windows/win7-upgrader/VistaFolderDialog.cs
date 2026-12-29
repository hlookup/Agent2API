using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Agent2ApiUpgrader
{
    /// <summary>
    /// Vista+ 新样式文件夹选择对话框（IFileOpenDialog + FOS_PICKFOLDERS）。
    /// 顶部自带面包屑地址栏，可直接粘贴或输入完整路径（如 D:\tools\Agent2API）回车定位。
    /// 仅在现代对话框不可用的极老系统上回退到传统 FolderBrowserDialog。
    /// </summary>
    public static class VistaFolderDialog
    {
        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialogCom { }

        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            int Show(IntPtr parent);
            int SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            int SetFileTypeIndex(uint iFileType);
            int GetFileTypeIndex(out uint piFileType);
            int Advise(IntPtr pfde, out uint pdwCookie);
            int Unadvise(uint dwCookie);
            int SetOptions(uint fos);
            int GetOptions(out uint pfos);
            int SetDefaultFolder(IShellItem psi);
            int SetFolder(IShellItem psi);
            int GetFolder(out IShellItem ppsi);
            int GetCurrentSelection(out IShellItem ppsi);
            int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            int GetFileName(out IntPtr pszName);
            int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            int GetResult(out IShellItem ppsi);
            int AddPlace(IShellItem psi, int fdap);
            int SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            int Close(int hr);
            int SetClientGuid(ref Guid guid);
            int ClearClientData();
            int SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            int GetParent(out IShellItem ppsi);
            int GetDisplayName(int sigdnName, out IntPtr ppszName);
            int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            int Compare(IShellItem psi, int hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc, ref Guid riid, out IShellItem ppv);

        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint FOS_NOCHANGEDIR = 0x00000008;
        private const uint FOS_DONTADDTORECENT = 0x02000000;
        private const int SIGDN_FILESYSPATH = 0x8000;
        private const int ERROR_CANCELLED_HR = unchecked((int)0x800704C7);

        public static DialogResult Show(IWin32Window owner, string title, string initialDir, out string selectedPath)
        {
            selectedPath = null;
            if (Environment.OSVersion.Version.Build >= 6000)
            {
                IFileOpenDialog dlg = null;
                IShellItem folderItem = null;
                IShellItem resultItem = null;
                try
                {
                    dlg = (IFileOpenDialog)new FileOpenDialogCom();
                    uint opts;
                    dlg.GetOptions(out opts);
                    dlg.SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR | FOS_DONTADDTORECENT);
                    if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                    dlg.SetFileNameLabel("文件夹路径：");
                    dlg.SetOkButtonLabel("选择文件夹");

                    if (!string.IsNullOrEmpty(initialDir) && System.IO.Directory.Exists(initialDir))
                    {
                        string fullInit = System.IO.Path.GetFullPath(initialDir);
                        Guid iidShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
                        if (SHCreateItemFromParsingName(fullInit, IntPtr.Zero, ref iidShellItem, out folderItem) == 0 && folderItem != null)
                        {
                            dlg.SetDefaultFolder(folderItem);
                            dlg.SetFolder(folderItem);
                        }
                    }

                    int hr = dlg.Show(owner != null ? owner.Handle : IntPtr.Zero);
                    if (hr == ERROR_CANCELLED_HR) return DialogResult.Cancel;
                    if (hr != 0) throw new COMException("IFileOpenDialog.Show failed", hr);

                    if (dlg.GetResult(out resultItem) != 0 || resultItem == null) return DialogResult.Cancel;
                    IntPtr pStr = IntPtr.Zero;
                    try
                    {
                        int hrName = resultItem.GetDisplayName(SIGDN_FILESYSPATH, out pStr);
                        if (hrName != 0 || pStr == IntPtr.Zero) return DialogResult.Cancel;
                        selectedPath = Marshal.PtrToStringUni(pStr);
                    }
                    finally
                    {
                        if (pStr != IntPtr.Zero) Marshal.FreeCoTaskMem(pStr);
                    }
                    if (string.IsNullOrEmpty(selectedPath)) return DialogResult.Cancel;
                    return DialogResult.OK;
                }
                catch (COMException)
                {
                    // Unexpected COM failure -> fall back to legacy dialog below
                }
                finally
                {
                    if (resultItem != null) { try { Marshal.FinalReleaseComObject(resultItem); } catch { } }
                    if (folderItem != null) { try { Marshal.FinalReleaseComObject(folderItem); } catch { } }
                    if (dlg != null) { try { Marshal.FinalReleaseComObject(dlg); } catch { } }
                }
            }

            using (FolderBrowserDialog fb = new FolderBrowserDialog())
            {
                fb.Description = title;
                if (!string.IsNullOrEmpty(initialDir) && System.IO.Directory.Exists(initialDir))
                    fb.SelectedPath = System.IO.Path.GetFullPath(initialDir);
                DialogResult r = owner != null ? fb.ShowDialog(owner) : fb.ShowDialog();
                if (r == DialogResult.OK) selectedPath = fb.SelectedPath;
                return r;
            }
        }
    }
}
