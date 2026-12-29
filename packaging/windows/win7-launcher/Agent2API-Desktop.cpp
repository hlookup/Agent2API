// Agent2API.exe - Native Win32 + WebView2 desktop launcher for Windows 7 SP1.
//
// Runtime lookup order (per user requirement):
//   1. Extracted portable (Fixed Version) WebView2 runtime located under the folder
//      containing this exe (e.g. WebView2\109.0.1518.78\x86\msedgewebview2.exe,
//      or directly beside Agent2API.exe, or in any subfolder). The build architecture
//      (x86 vs x64) is verified from the PE header of msedgewebview2.exe.
//   2. System-installed WebView2 runtime (EdgeUpdate registry Clients + Application folders).
//   3. If neither exists: prompt that WebView2 is missing and open Agent2API-Upgrade.exe
//      on the WebView2 / Edge component install tab (/tab:comp). After installation the
//      user can click Retry to continue launching without re-opening this exe.
//
// Backend behavior:
//   - Probes http://127.0.0.1:<port>/health. If an Agent2API instance is already
//     listening there, attaches to it (never kills another user's running server).
//   - Otherwise starts agent2api-server.exe hidden (CREATE_NO_WINDOW) with data/ui paths
//     relative to this exe, waits until /api/health responds, and stops that child process
//     when the WebView2 window is closed.
//
// Command line:
//   /port:<N>          Override backend port (default: AGENT2API_PROXY_PORT or 3065).
//   --check-runtime    Print resolved WebView2 runtime info to console and exit.

#include <winsock2.h>
#include <windows.h>
#include <shlwapi.h>
#include <shlobj.h>
#include <oaidl.h>
#include <ole2.h>
#include <algorithm>
#include <string>
#include <vector>
#include <stdio.h>
#include <stdarg.h>

#include "WebView2.h"

#pragma comment(lib, "shlwapi.lib")

static const wchar_t* WV2_CLIENT_GUID = L"{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
static const wchar_t* WINDOW_CLASS_NAME = L"Agent2APIWin7DesktopWindow";
static const wchar_t* APP_TITLE = L"Agent2API v5.0.0 管理面板";

#ifdef _WIN64
static const WORD TARGET_PE_MACHINE = 0x8664; // AMD64
static const wchar_t* TARGET_ARCH_TAG = L"x64";
#else
static const WORD TARGET_PE_MACHINE = 0x014c; // I386
static const wchar_t* TARGET_ARCH_TAG = L"x86";
#endif

static std::wstring g_exeDir;
static std::wstring g_url;
static std::wstring g_browserFolder; // passed to CreateCoreWebView2EnvironmentWithOptions (empty => system default)
static std::wstring g_runtimeDesc;
static ICoreWebView2Controller* g_controller = NULL;
static ICoreWebView2* g_webview = NULL;

static std::wstring ToHexW(unsigned long v) {
    char buf[32];
    sprintf(buf, "%08lX", v);
    std::wstring r;
    for (const char* p = buf; *p; ++p) r += (wchar_t)(unsigned char)*p;
    return r;
}

static std::wstring ToDecW(long long v) {
    return std::to_wstring(v);
}

static void WriteLogRaw(const std::wstring& msg) {
    wchar_t tmpDir[MAX_PATH];
    DWORD n = GetTempPathW(MAX_PATH, tmpDir);
    std::wstring logPath = (n > 0) ? (std::wstring(tmpDir) + L"Agent2API-Desktop.log") : L"Agent2API-Desktop.log";
    HANDLE h = CreateFileW(logPath.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h != INVALID_HANDLE_VALUE) {
        SYSTEMTIME st;
        GetLocalTime(&st);
        std::wstring line = L"[";
        line += ToDecW(st.wYear) + L"-" + ToDecW(st.wMonth) + L"-" + ToDecW(st.wDay) + L" "
              + ToDecW(st.wHour) + L":" + ToDecW(st.wMinute) + L":" + ToDecW(st.wSecond) + L"] " + msg + L"\r\n";
        int u8len = WideCharToMultiByte(CP_UTF8, 0, line.c_str(), (int)line.size(), NULL, 0, NULL, NULL);
        if (u8len > 0) {
            std::string u8(u8len, '\0');
            WideCharToMultiByte(CP_UTF8, 0, line.c_str(), (int)line.size(), &u8[0], u8len, NULL, NULL);
            DWORD written = 0;
            WriteFile(h, u8.data(), (DWORD)u8.size(), &written, NULL);
        }
        CloseHandle(h);
    }
}

static bool FileExistsW(const std::wstring& p) {
    DWORD attr = GetFileAttributesW(p.c_str());
    return attr != INVALID_FILE_ATTRIBUTES && !(attr & FILE_ATTRIBUTE_DIRECTORY);
}

static bool DirExistsW(const std::wstring& p) {
    DWORD attr = GetFileAttributesW(p.c_str());
    return attr != INVALID_FILE_ATTRIBUTES && (attr & FILE_ATTRIBUTE_DIRECTORY) != 0;
}

// Returns true if file is a valid PE executable matching expected machine (or any machine if expected==0).
static bool PeMachineMatches(const std::wstring& path, WORD expectedMachine, WORD* outMachine) {
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) return false;
    IMAGE_DOS_HEADER dos;
    DWORD readBytes = 0;
    bool ok = ReadFile(h, &dos, sizeof(dos), &readBytes, NULL) && readBytes == sizeof(dos) &&
              dos.e_magic == IMAGE_DOS_SIGNATURE && dos.e_lfanew > 0 && dos.e_lfanew < 16 * 1024 * 1024;
    WORD machine = 0;
    if (ok) {
        if (SetFilePointer(h, dos.e_lfanew, NULL, FILE_BEGIN) != INVALID_SET_FILE_POINTER) {
            struct { DWORD sig; IMAGE_FILE_HEADER hdr; } pe;
            ok = ReadFile(h, &pe, sizeof(pe), &readBytes, NULL) && readBytes == sizeof(pe) &&
                 pe.sig == IMAGE_NT_SIGNATURE;
            if (ok) machine = pe.hdr.Machine;
            else ok = false;
        } else ok = false;
    }
    CloseHandle(h);
    if (outMachine) *outMachine = machine;
    return ok && (expectedMachine == 0 || machine == expectedMachine);
}

static std::wstring GetParentDir(const std::wstring& p) {
    size_t pos = p.find_last_of(L"\\/");
    if (pos == std::wstring::npos || pos == 0) return p;
    return p.substr(0, pos);
}

static std::wstring ToLowerW(const std::wstring& s) {
    std::wstring r = s;
    for (size_t i = 0; i < r.size(); ++i) r[i] = (wchar_t)towlower(r[i]);
    return r;
}

struct RuntimeCandidate {
    std::wstring folder; // directory containing msedgewebview2.exe
    std::wstring fullExe;
    int score;
};

static bool IsSkippedDirName(const std::wstring& nameLower) {
    return nameLower == L"data" || nameLower == L"logs" || nameLower == L".git" ||
           nameLower == L"node_modules" || nameLower == L"target" ||
           nameLower == L"webview2-profile" || nameLower == L"ebwebview" ||
           nameLower.compare(0, 18, L"agent2api-backup-") == 0;
}

// Search for extracted portable WebView2 runtime (msedgewebview2.exe) under exeDir.
static bool FindLocalPortableRuntime(std::wstring& outFolder, std::wstring& outDesc) {
    struct Entry { std::wstring dir; int depth; };
    std::vector<Entry> queue;
    queue.push_back(Entry{g_exeDir, 0});

    // Common folder names get searched first in the queue so deterministic priority is kept.
    const wchar_t* preferred[] = {L"WebView2", L"WebView2Runtime", L"webview2", L"Runtime", L"runtime"};
    for (size_t i = 0; i < sizeof(preferred) / sizeof(preferred[0]); ++i) {
        std::wstring p = g_exeDir + L"\\" + preferred[i];
        if (DirExistsW(p)) queue.insert(queue.begin() + 1, Entry{p, 1});
    }

    std::vector<RuntimeCandidate> found;
    size_t qi = 0;
    while (qi < queue.size() && found.size() < 64) {
        Entry cur = queue[qi++];
        std::wstring candidateExe = cur.dir + L"\\msedgewebview2.exe";
        if (FileExistsW(candidateExe)) {
            WORD machine = 0;
            if (PeMachineMatches(candidateExe, TARGET_PE_MACHINE, &machine)) {
                std::wstring low = ToLowerW(cur.dir);
                std::wstring rootLow = ToLowerW(g_exeDir);
                std::wstring rel = low.size() > rootLow.size() ? low.substr(rootLow.size()) : low;
                int score = 100 - cur.depth * 5;
                if (rel.find(TARGET_ARCH_TAG) != std::wstring::npos) score += 40;
                if (TARGET_PE_MACHINE == 0x014c && (rel.find(L"win32") != std::wstring::npos || rel.find(L"i686") != std::wstring::npos)) score += 30;
                if (rel.find(L"webview2") != std::wstring::npos) score += 10;
                RuntimeCandidate rc = {cur.dir, candidateExe, score};
                found.push_back(rc);
            } else {
                WriteLogRaw(L"Skipping local WebView2 candidate (architecture mismatch): " + candidateExe);
            }
        }

        if (cur.depth >= 4) continue;
        std::wstring pattern = cur.dir + L"\\*";
        WIN32_FIND_DATAW fd;
        HANDLE hf = FindFirstFileW(pattern.c_str(), &fd);
        if (hf == INVALID_HANDLE_VALUE) continue;
        do {
            if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
            if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) continue;
            if (IsSkippedDirName(ToLowerW(fd.cFileName))) continue;
            queue.push_back(Entry{cur.dir + L"\\" + fd.cFileName, cur.depth + 1});
        } while (FindNextFileW(hf, &fd));
        FindClose(hf);
    }

    if (found.empty()) return false;
    std::sort(found.begin(), found.end(), [](const RuntimeCandidate& a, const RuntimeCandidate& b) {
        return a.score > b.score;
    });
    outFolder = found[0].folder;
    outDesc = L"本地免安装 WebView2（程序目录内）: " + outFolder;
    WriteLogRaw(L"Selected local portable WebView2 folder: " + outFolder + L" (candidates=" + ToDecW(found.size()) + L")");
    return true;
}

static bool ReadRegString(HKEY root, const std::wstring& subKey, const wchar_t* valueName,
                          REGSAM extraFlags, std::wstring& outVal) {
    HKEY hk = NULL;
    if (RegOpenKeyExW(root, subKey.c_str(), 0, KEY_READ | extraFlags, &hk) != ERROR_SUCCESS) return false;
    wchar_t buf[512];
    DWORD cb = sizeof(buf), type = 0;
    bool ok = false;
    if (RegQueryValueExW(hk, valueName, NULL, &type, (LPBYTE)buf, &cb) == ERROR_SUCCESS &&
        (type == REG_SZ || type == REG_EXPAND_SZ) && cb >= sizeof(wchar_t)) {
        buf[511] = 0;
        outVal = buf;
        ok = !outVal.empty();
    }
    RegCloseKey(hk);
    return ok;
}

static void CollectSystemAppRoots(std::vector<std::wstring>& roots) {
    const wchar_t* envNames[] = {L"ProgramFiles", L"ProgramFiles(x86)", L"ProgramW6432"};
    for (size_t i = 0; i < 3; ++i) {
        wchar_t val[MAX_PATH];
        DWORD n = GetEnvironmentVariableW(envNames[i], val, MAX_PATH);
        if (n > 0 && n < MAX_PATH) {
            std::wstring base(val);
            std::wstring appRoot = base + L"\\Microsoft\\EdgeWebView\\Application";
            bool dup = false;
            for (size_t j = 0; j < roots.size(); ++j) if (_wcsicmp(roots[j].c_str(), appRoot.c_str()) == 0) dup = true;
            if (!dup) roots.push_back(appRoot);
        }
    }
}

// Search installed (system Evergreen) WebView2 runtime.
static bool FindSystemRuntime(std::wstring& outFolder, std::wstring& outVersion, std::wstring& outDesc) {
    const REGSAM views[] = {0, KEY_WOW64_32KEY, KEY_WOW64_64KEY};
    std::wstring pv;
    for (size_t i = 0; i < sizeof(views) / sizeof(views[0]) && pv.empty(); ++i) {
        std::wstring sub1 = std::wstring(L"SOFTWARE\\Microsoft\\EdgeUpdate\\Clients\\") + WV2_CLIENT_GUID;
        std::wstring sub2 = std::wstring(L"SOFTWARE\\WOW6432Node\\Microsoft\\EdgeUpdate\\Clients\\") + WV2_CLIENT_GUID;
        if (ReadRegString(HKEY_LOCAL_MACHINE, sub1, L"pv", views[i], pv)) break;
        if (ReadRegString(HKEY_LOCAL_MACHINE, sub2, L"pv", views[i], pv)) break;
        if (ReadRegString(HKEY_CURRENT_USER, sub1, L"pv", views[i], pv)) break;
        if (ReadRegString(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Microsoft EdgeWebView", L"DisplayVersion", views[i], pv)) break;
    }

    std::vector<std::wstring> roots;
    CollectSystemAppRoots(roots);
    for (size_t r = 0; r < roots.size(); ++r) {
        if (!pv.empty()) {
            std::wstring cand = roots[r] + L"\\" + pv;
            if (FileExistsW(cand + L"\\msedgewebview2.exe")) {
                outFolder = cand;
                outVersion = pv;
                outDesc = L"系统已安装 WebView2: 版本 " + pv + L" (" + cand + L")";
                WriteLogRaw(L"Selected system WebView2 via registry pv: " + cand);
                return true;
            }
        }
        // Fallback: scan version subfolders under the Application directory
        WIN32_FIND_DATAW fd;
        HANDLE hf = FindFirstFileW((roots[r] + L"\\*").c_str(), &fd);
        if (hf == INVALID_HANDLE_VALUE) continue;
        do {
            if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
            if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) continue;
            if (!(fd.cFileName[0] >= L'0' && fd.cFileName[0] <= L'9')) continue;
            std::wstring cand = roots[r] + L"\\" + fd.cFileName;
            if (FileExistsW(cand + L"\\msedgewebview2.exe")) {
                outFolder = cand;
                outVersion = fd.cFileName;
                outDesc = L"系统已安装 WebView2: 版本 " + outVersion + L" (" + cand + L")";
                WriteLogRaw(L"Selected system WebView2 via folder scan: " + cand);
                FindClose(hf);
                return true;
            }
        } while (FindNextFileW(hf, &fd));
        FindClose(hf);
    }
    return false;
}

// Result: 0 = found, 1 = not found, 2 = user cancelled missing-runtime prompt
static int ResolveRuntimeWithRetry(std::wstring& browserFolder, std::wstring& desc) {
    for (;;) {
        std::wstring localFolder, descText, sysFolder, sysVer;
        if (FindLocalPortableRuntime(localFolder, descText)) {
            browserFolder = localFolder; // Fixed Version folder path -> explicit runtime dir
            desc = descText;
            WriteLogRaw(L"Runtime resolved (local): " + desc);
            return 0;
        }
        if (FindSystemRuntime(sysFolder, sysVer, descText)) {
            browserFolder.clear(); // Evergreen: pass NULL browserExecutableFolder so loader uses registered system runtime
            desc = descText + L" [运行时加载目录: " + sysFolder + L"]";
            WriteLogRaw(L"Runtime resolved (system): " + desc);
            return 0;
        }

        WriteLogRaw(L"WebView2 runtime NOT found locally or in system.");
        std::wstring upgrader = g_exeDir + L"\\Agent2API-Upgrade.exe";
        bool hasUpgrader = FileExistsW(upgrader);
        std::wstring msg =
            L"未找到 WebView2 运行库！\n\n"
            L"已检查：\n"
            L"1. 程序所在目录下的免安装（已解压）WebView2 运行库（" + std::wstring(TARGET_ARCH_TAG) + L" 架构）——未找到\n"
            L"2. 系统中已安装的 WebView2 运行库——未找到\n\n";
        if (hasUpgrader) {
            msg += L"点击“确定”将立即打开 Agent2API-Upgrade.exe（WebView2 / Edge 安装页）进行下载安装。";
        } else {
            msg += L"未在程序目录找到 Agent2API-Upgrade.exe，请手动安装 WebView2 运行库后重试。";
        }
        MessageBoxW(NULL, msg.c_str(), L"Agent2API - 缺少 WebView2 运行库", MB_OK | MB_ICONWARNING | MB_TOPMOST);

        if (hasUpgrader) {
            SHELLEXECUTEINFOW sei;
            ZeroMemory(&sei, sizeof(sei));
            sei.cbSize = sizeof(sei);
            sei.lpVerb = L"open";
            sei.lpFile = upgrader.c_str();
            sei.lpParameters = L"/tab:comp";
            sei.lpDirectory = g_exeDir.c_str();
            sei.nShow = SW_SHOWNORMAL;
            if (!ShellExecuteExW(&sei)) {
                WriteLogRaw(L"Failed to launch Agent2API-Upgrade.exe, error=" + ToDecW(GetLastError()));
            } else {
                WriteLogRaw(L"Launched Agent2API-Upgrade.exe /tab:comp");
            }
        }

        int rc = MessageBoxW(NULL,
            L"安装完成后点击“重试”立即继续启动 Agent2API。\n"
            L"（若刚安装的是系统级 WebView2，点击重试即可识别；无需重新双击本程序）\n\n"
            L"点击“取消”退出启动。",
            L"Agent2API - 等待 WebView2 运行库",
            MB_RETRYCANCEL | MB_ICONINFORMATION | MB_TOPMOST);
        if (rc != IDRETRY) {
            WriteLogRaw(L"User cancelled WebView2 runtime retry.");
            return 2;
        }
        WriteLogRaw(L"User clicked Retry; re-checking WebView2 runtime...");
    }
}

// ---------------- Minimal HTTP health probe via Winsock ----------------

static bool HttpProbeHealth(int port, std::string* outBody) {
    WSADATA wsa;
    static bool wsaInit = false;
    if (!wsaInit) {
        if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return false;
        wsaInit = true;
    }
    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (s == INVALID_SOCKET) return false;
    DWORD tv = 1200;
    setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, (const char*)&tv, sizeof(tv));
    setsockopt(s, SOL_SOCKET, SO_SNDTIMEO, (const char*)&tv, sizeof(tv));

    sockaddr_in addr;
    ZeroMemory(&addr, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons((u_short)port);
    addr.sin_addr.s_addr = htonl(0x7F000001); // 127.0.0.1
    bool ok = false;
    if (connect(s, (sockaddr*)&addr, sizeof(addr)) == 0) {
        const char* req = "GET /health HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n";
        if (send(s, req, (int)strlen(req), 0) > 0) {
            std::string resp;
            char buf[2048];
            int n;
            while (resp.size() < 16384 && (n = recv(s, buf, sizeof(buf), 0)) > 0) {
                resp.append(buf, n);
            }
            if (resp.find("HTTP/1.") == 0 && resp.find(" 200") != std::string::npos && (resp.find("\"status\":\"ok\"") != std::string::npos || resp.find("\"status\"") != std::string::npos)) {
                ok = true;
                if (outBody) *outBody = resp;
            } else {
                // Port open, check if at least TCP connected but not Agent2API health
                ok = false;
            }
        }
    }
    closesocket(s);
    return ok;
}

static bool IsPortTcpOpen(int port) {
    WSADATA wsa;
    static bool wsaInit = false;
    if (!wsaInit) { WSAStartup(MAKEWORD(2, 2), &wsa); wsaInit = true; }
    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (s == INVALID_SOCKET) return false;
    sockaddr_in addr;
    ZeroMemory(&addr, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_port = htons((u_short)port);
    addr.sin_addr.s_addr = htonl(0x7F000001);
    bool ok = connect(s, (sockaddr*)&addr, sizeof(addr)) == 0;
    closesocket(s);
    return ok;
}

// ---------------- WebView2 COM handlers ----------------

typedef HRESULT (STDMETHODCALLTYPE *PFN_CreateCoreWebView2EnvironmentWithOptions)(
    LPCWSTR browserExecutableFolder,
    LPCWSTR userDataFolder,
    ICoreWebView2EnvironmentOptions* environmentOptions,
    ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler* environment_created_handler);

static HINSTANCE g_webView2LoaderModule = NULL;

static void UpdateWebViewBounds(HWND hwnd) {
    if (!g_controller) return;
    RECT rc;
    GetClientRect(hwnd, &rc);
    g_controller->put_Bounds(rc);
}

static LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    switch (msg) {
    case WM_SIZE:
        UpdateWebViewBounds(hwnd);
        return 0;
    case WM_KEYDOWN:
        if (wParam == VK_F5 && g_webview) g_webview->Reload();
        return 0;
    case WM_CLOSE:
        DestroyWindow(hwnd);
        return 0;
    case WM_DESTROY:
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

class EnvCompletedHandler : public ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler {
    LONG m_ref;
    HWND m_hwnd;
public:
    EnvCompletedHandler(HWND hwnd) : m_ref(1), m_hwnd(hwnd) {}
    ULONG STDMETHODCALLTYPE AddRef() { return InterlockedIncrement(&m_ref); }
    ULONG STDMETHODCALLTYPE Release() {
        ULONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) {
        if (riid == IID_IUnknown || riid == IID_ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler) {
            *ppv = this; AddRef(); return S_OK;
        }
        *ppv = NULL; return E_NOINTERFACE;
    }
    HRESULT STDMETHODCALLTYPE Invoke(HRESULT result, ICoreWebView2Environment* env) {
        WriteLogRaw(L"WebView2 environment Invoke hr=0x" + ToHexW(result));
        if (FAILED(result) || !env) {
            std::wstring m = L"初始化 WebView2 环境失败 (HRESULT=0x" + ToHexW(result) + L")。\n请尝试安装/重装 WebView2 运行库。";
            MessageBoxW(m_hwnd, m.c_str(), L"Agent2API - WebView2 初始化失败", MB_OK | MB_ICONERROR);
            DestroyWindow(m_hwnd);
            return result;
        }
        // CreateCoreWebView2Controller call here
        extern ICoreWebView2CreateCoreWebView2ControllerCompletedHandler* MakeControllerHandler(HWND hwnd);
        HRESULT hr = env->CreateCoreWebView2Controller(m_hwnd, MakeControllerHandler(m_hwnd));
        WriteLogRaw(L"CreateCoreWebView2Controller returned 0x" + ToHexW(hr));
        return S_OK;
    }
};

class ControllerCompletedHandler : public ICoreWebView2CreateCoreWebView2ControllerCompletedHandler {
    LONG m_ref;
    HWND m_hwnd;
public:
    ControllerCompletedHandler(HWND hwnd) : m_ref(1), m_hwnd(hwnd) {}
    ULONG STDMETHODCALLTYPE AddRef() { return InterlockedIncrement(&m_ref); }
    ULONG STDMETHODCALLTYPE Release() {
        ULONG r = InterlockedDecrement(&m_ref);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) {
        if (riid == IID_IUnknown || riid == IID_ICoreWebView2CreateCoreWebView2ControllerCompletedHandler) {
            *ppv = this; AddRef(); return S_OK;
        }
        *ppv = NULL; return E_NOINTERFACE;
    }
    HRESULT STDMETHODCALLTYPE Invoke(HRESULT result, ICoreWebView2Controller* controller) {
        WriteLogRaw(L"WebView2 controller Invoke hr=0x" + ToHexW(result));
        if (FAILED(result) || !controller) {
            MessageBoxW(m_hwnd, L"创建 WebView2 窗口控制器失败。请确认运行库完整且架构匹配。",
                        L"Agent2API - WebView2 初始化失败", MB_OK | MB_ICONERROR);
            DestroyWindow(m_hwnd);
            return result;
        }
        g_controller = controller;
        g_controller->AddRef();
        controller->get_CoreWebView2(&g_webview);
        UpdateWebViewBounds(m_hwnd);
        controller->put_IsVisible(TRUE);
        if (g_webview) {
            g_webview->Navigate(g_url.c_str());
            WriteLogRaw(L"Navigating to " + g_url);
        }
        return S_OK;
    }
};

static ICoreWebView2CreateCoreWebView2ControllerCompletedHandler* MakeControllerHandlerImpl(HWND hwnd) {
    return new ControllerCompletedHandler(hwnd);
}
ICoreWebView2CreateCoreWebView2ControllerCompletedHandler* MakeControllerHandler(HWND hwnd) {
    return MakeControllerHandlerImpl(hwnd);
}

static int RunDesktopWindow(int port, const std::wstring& browserFolder) {
    CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);

    std::wstring loaderPath = g_exeDir + L"\\WebView2Loader.dll";
    HMODULE hLoader = NULL;
    if (FileExistsW(loaderPath)) {
        hLoader = LoadLibraryExW(loaderPath.c_str(), NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
    }
    if (!hLoader) hLoader = LoadLibraryW(L"WebView2Loader.dll");
    if (!hLoader) {
        MessageBoxW(NULL, L"找不到 WebView2Loader.dll（应与 Agent2API.exe 放在同一目录）。",
                    L"Agent2API", MB_OK | MB_ICONERROR);
        return 4;
    }
    PFN_CreateCoreWebView2EnvironmentWithOptions pfnCreate =
        (PFN_CreateCoreWebView2EnvironmentWithOptions)GetProcAddress(hLoader, "CreateCoreWebView2EnvironmentWithOptions");
    if (!pfnCreate) {
        MessageBoxW(NULL, L"WebView2Loader.dll 缺少 CreateCoreWebView2EnvironmentWithOptions 导出。",
                    L"Agent2API", MB_OK | MB_ICONERROR);
        return 5;
    }

    // Win7 virtual GPUs often render WebView2 poorly without --disable-gpu; respect user override.
    if (GetEnvironmentVariableW(L"WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", NULL, 0) == 0) {
        SetEnvironmentVariableW(L"WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", L"--disable-gpu");
    }

    std::wstring userDataDir = g_exeDir + L"\\data\\webview2-profile";
    SHCreateDirectoryExW(NULL, userDataDir.c_str(), NULL);

    HINSTANCE hInst = GetModuleHandleW(NULL);
    WNDCLASSEXW wc;
    ZeroMemory(&wc, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.lpszClassName = WINDOW_CLASS_NAME;
    wc.hCursor = LoadCursor(NULL, IDC_ARROW);
    wc.hbrBackground = (HBRUSH)(COLOR_WINDOW + 1);
    wc.hIcon = (HICON)LoadImageW(hInst, MAKEINTRESOURCEW(1), IMAGE_ICON, 32, 32, 0);
    wc.hIconSm = (HICON)LoadImageW(hInst, MAKEINTRESOURCEW(1), IMAGE_ICON, 16, 16, 0);
    if (!RegisterClassExW(&wc)) {
        MessageBoxW(NULL, L"注册窗口类失败。", L"Agent2API", MB_OK | MB_ICONERROR);
        return 6;
    }

    DWORD style = WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN | WS_VSCROLL;
    int w = 1280, h = 860;
    int sx = GetSystemMetrics(SM_CXSCREEN), sy = GetSystemMetrics(SM_CYSCREEN);
    int x = (sx > w) ? (sx - w) / 2 : 0;
    int y = (sy > h) ? (sy - h) / 2 : 0;
    HWND hwnd = CreateWindowExW(0, WINDOW_CLASS_NAME, APP_TITLE, style,
                                x, y, w, h, NULL, NULL, hInst, NULL);
    if (!hwnd) {
        MessageBoxW(NULL, L"创建主窗口失败。", L"Agent2API", MB_OK | MB_ICONERROR);
        return 7;
    }
    if (wc.hIcon) SendMessageW(hwnd, WM_SETICON, ICON_BIG, (LPARAM)wc.hIcon);
    if (wc.hIconSm) SendMessageW(hwnd, WM_SETICON, ICON_SMALL, (LPARAM)wc.hIconSm);
    ShowWindow(hwnd, SW_SHOW);
    UpdateWindow(hwnd);

    g_url = L"http://127.0.0.1:" + std::to_wstring(port) + L"/";
    HRESULT hr = pfnCreate(browserFolder.empty() ? NULL : browserFolder.c_str(),
                           userDataDir.c_str(), NULL, new EnvCompletedHandler(hwnd));
WriteLogRaw(L"CreateCoreWebView2EnvironmentWithOptions initial hr=0x" + ToHexW(hr) + L", browserFolder=" + (browserFolder.empty() ? std::wstring(L"(system default)") : browserFolder));
    if (FAILED(hr)) {
        std::wstring m = L"调用 WebView2 环境创建接口失败 (HRESULT=0x" + ToHexW(hr) + L")。";
        MessageBoxW(hwnd, m.c_str(), L"Agent2API", MB_OK | MB_ICONERROR);
        DestroyWindow(hwnd);
    }

    MSG msg;
    while (GetMessage(&msg, NULL, 0, 0) > 0) {
        TranslateMessage(&msg);
        DispatchMessage(&msg);
    }

    if (g_webview) { g_webview->Release(); g_webview = NULL; }
    if (g_controller) { g_controller->Release(); g_controller = NULL; }
    CoUninitialize();
    return (int)msg.wParam;
}

static int ParsePort(int argc, wchar_t** argv) {
    int port = 3065;
    wchar_t envBuf[32];
    if (GetEnvironmentVariableW(L"AGENT2API_PROXY_PORT", envBuf, 32) > 0) {
        int p = _wtoi(envBuf);
        if (p > 0 && p < 65536) port = p;
    }
    for (int i = 1; i < argc; ++i) {
        if (wcsncmp(argv[i], L"/port:", 6) == 0) {
            int p = _wtoi(argv[i] + 6);
            if (p > 0 && p < 65536) port = p;
        } else if (wcsicmp(argv[i], L"--check-runtime") == 0) {
            return -port; // negative signals check-runtime mode
        }
    }
    return port;
}

static int RunDesktop(int port) {
    // 1. Resolve WebView2 runtime FIRST (local portable -> system -> prompt + open upgrader).
    std::wstring browserFolder, runtimeDesc;
    int rres = ResolveRuntimeWithRetry(browserFolder, runtimeDesc);
    if (rres != 0) return 1;
    WriteLogRaw(L"Using runtime: " + runtimeDesc);

    // 2. Start or attach backend server on 127.0.0.1:port.
    bool weStartedServer = false;
    PROCESS_INFORMATION pi;
    ZeroMemory(&pi, sizeof(pi));

    std::string healthBody;
    if (HttpProbeHealth(port, &healthBody)) {
        WriteLogRaw(L"Reusing existing Agent2API server on port " + ToDecW(port));
    } else {
        if (IsPortTcpOpen(port)) {
            std::wstring m = L"端口 " + ToDecW(port) + L" 已被其他非 Agent2API 程序占用，无法启动服务。\n请通过 /port:端口号 指定其他端口，或先关闭占用程序。";
            MessageBoxW(NULL, m.c_str(), L"Agent2API - 端口占用", MB_OK | MB_ICONERROR);
            return 3;
        }

        std::wstring serverExe = g_exeDir + L"\\agent2api-server.exe";
        if (!FileExistsW(serverExe)) {
            std::wstring m = L"找不到服务端程序：\n" + serverExe + L"\n\n请确认 Agent2API.exe 与 agent2api-server.exe 位于同一目录。";
            MessageBoxW(NULL, m.c_str(), L"Agent2API - 文件缺失", MB_OK | MB_ICONERROR);
            return 2;
        }

        // Child inherits these environment variables.
        SetEnvironmentVariableW(L"AGENT2API_PROXY_PORT", std::to_wstring(port).c_str());
        std::wstring dataDir = g_exeDir + L"\\data";
        std::wstring uiDir = g_exeDir + L"\\ui";
        SetEnvironmentVariableW(L"AGENT2API_PROXY_HOME", dataDir.c_str());
        if (GetEnvironmentVariableW(L"AGENT2API_UI_DIR", NULL, 0) == 0) {
            SetEnvironmentVariableW(L"AGENT2API_UI_DIR", uiDir.c_str());
        }

        STARTUPINFOW si;
        ZeroMemory(&si, sizeof(si));
        si.cb = sizeof(si);
        si.dwFlags = STARTF_USESHOWWINDOW;
        si.wShowWindow = SW_HIDE;
        std::wstring cmdLine = L"\"" + serverExe + L"\"";

        if (!CreateProcessW(serverExe.c_str(), &cmdLine[0], NULL, NULL, FALSE,
                            CREATE_NO_WINDOW, NULL, g_exeDir.c_str(), &si, &pi)) {
            std::wstring m = L"启动 agent2api-server.exe 失败，错误码：" + ToDecW(GetLastError());
            MessageBoxW(NULL, m.c_str(), L"Agent2API", MB_OK | MB_ICONERROR);
            return 4;
        }
        weStartedServer = true;
        WriteLogRaw(L"Spawned agent2api-server.exe PID=" + ToDecW(pi.dwProcessId) + L" on port " + ToDecW(port));

        bool ready = false;
        for (int i = 0; i < 120; ++i) { // up to 60s
            if (HttpProbeHealth(port, &healthBody)) { ready = true; break; }
            if (WaitForSingleObject(pi.hProcess, 0) == WAIT_OBJECT_0) {
                DWORD code = 0;
                GetExitCodeProcess(pi.hProcess, &code);
                std::wstring m = L"agent2api-server.exe 提前退出（退出码 " + ToDecW(code) + L"）。\n请查看 data 目录日志或端口是否被占用。";
                MessageBoxW(NULL, m.c_str(), L"Agent2API - 服务启动失败", MB_OK | MB_ICONERROR);
                CloseHandle(pi.hProcess);
                CloseHandle(pi.hThread);
                return 5;
            }
            Sleep(500);
        }
        if (!ready) {
            MessageBoxW(NULL, L"等待 agent2api-server.exe 就绪超时（60 秒）。", L"Agent2API", MB_OK | MB_ICONERROR);
            TerminateProcess(pi.hProcess, 1);
            CloseHandle(pi.hProcess);
            CloseHandle(pi.hThread);
            return 6;
        }
        WriteLogRaw(L"Backend server is ready on port " + ToDecW(port));
    }

    // 3. Show WebView2 desktop window.
    int exitCode = RunDesktopWindow(port, browserFolder);

    // 4. Stop only the backend child WE spawned; never touch pre-existing processes.
    if (weStartedServer && pi.hProcess) {
        if (WaitForSingleObject(pi.hProcess, 0) != WAIT_OBJECT_0) {
            WriteLogRaw(L"Stopping backend child process PID=" + ToDecW(pi.dwProcessId) + L" spawned by desktop launcher");
            TerminateProcess(pi.hProcess, 0);
            WaitForSingleObject(pi.hProcess, 5000);
        }
        CloseHandle(pi.hProcess);
        CloseHandle(pi.hThread);
    }
    return exitCode;
}

int WINAPI WinMain(HINSTANCE hInst, HINSTANCE hPrevInst, LPSTR lpCmdLine, int nShowCmd) {
    (void)hInst; (void)hPrevInst; (void)lpCmdLine; (void)nShowCmd;
    SetProcessDPIAware();

    wchar_t pathBuf[MAX_PATH];
    DWORD n = GetModuleFileNameW(NULL, pathBuf, MAX_PATH);
    if (n > 0) {
        pathBuf[n < MAX_PATH ? n : MAX_PATH - 1] = 0;
        g_exeDir = GetParentDir(pathBuf);
    }

    int argc = 0;
    wchar_t** argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    int port = ParsePort(argc, argv);
    bool checkOnly = false;
    if (port < 0) { checkOnly = true; port = -port; }
    if (argv) LocalFree(argv);

    if (checkOnly) {
        HANDLE hStdOut = GetStdHandle(STD_OUTPUT_HANDLE);
        DWORD ft = hStdOut ? GetFileType(hStdOut) : (DWORD)-1;
        if (!hStdOut || ft == FILE_TYPE_UNKNOWN) {
            if (AttachConsole(ATTACH_PARENT_PROCESS)) {
                hStdOut = CreateFileW(L"CONOUT$", GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING, 0, NULL);
            }
        }
        auto emitUtf8 = [&](const std::wstring& w) {
            if (!hStdOut || hStdOut == INVALID_HANDLE_VALUE) return;
            int n8 = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), NULL, 0, NULL, NULL);
            std::string u8(n8, '\0');
            WideCharToMultiByte(CP_UTF8, 0, w.c_str(), (int)w.size(), &u8[0], n8, NULL, NULL);
            DWORD wr = 0;
            WriteFile(hStdOut, u8.data(), (DWORD)u8.size(), &wr, NULL);
        };
        std::wstring localFolder, localDesc, sysFolder, sysVer, sysDesc;
        emitUtf8(L"[Agent2API v5.0.0] Checking WebView2 runtime in: " + g_exeDir + L"\n");
        if (FindLocalPortableRuntime(localFolder, localDesc)) {
            emitUtf8(L"RESULT=LOCAL\nFOLDER=" + localFolder + L"\nDESC=" + localDesc + L"\n");
            return 0;
        }
        if (FindSystemRuntime(sysFolder, sysVer, sysDesc)) {
            emitUtf8(L"RESULT=SYSTEM\nFOLDER=" + sysFolder + L"\nVERSION=" + sysVer + L"\nDESC=" + sysDesc + L"\n");
            return 0;
        }
        emitUtf8(L"RESULT=MISSING\n");
        return 10;
    }

    int rc = RunDesktop(port);
    WriteLogRaw(L"Launcher exiting with code " + ToDecW(rc));
    return rc;
}
