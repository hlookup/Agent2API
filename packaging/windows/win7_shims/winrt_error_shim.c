/*
 * Windows 7 SP1 compatibility shim for api-ms-win-core-winrt-error-l1-1-0.dll.
 *
 * Rust std / windows-result import RoOriginateErrorW (Win8+ WinRT error API)
 * unconditionally on windows-gnu/windows-msvc targets. Windows 7 has no WinRT
 * and therefore no api-ms-win-core-winrt-error-l1-1-0.dll in System32, so the
 * PE loader fails with 0xC0000135 (STATUS_DLL_NOT_FOUND) before main() runs.
 *
 * Placing this tiny DLL next to agent2api-server.exe satisfies the static
 * import. The symbol is only used on WinRT HRESULT diagnostic paths which do
 * not exist on Windows 7, so returning FALSE / ERROR_CALL_NOT_IMPLEMENTED is
 * safe.
 */
#include <windows.h>

__declspec(dllexport) BOOL WINAPI RoOriginateErrorW(
    HRESULT hr,
    UINT cchMsg,
    LPCWSTR pchMsg
) {
    (void)hr;
    (void)cchMsg;
    (void)pchMsg;
    SetLastError(ERROR_CALL_NOT_IMPLEMENTED);
    return FALSE;
}
