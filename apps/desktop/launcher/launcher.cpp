// MostaqlK portable-layout launcher.
//
// Sits at the publish root as MostaqlK.exe; the real self-contained payload lives in
// <root>\app\. This shim exists because an unpackaged .NET/WinUI app cannot relocate
// its support files into subdirectories (the apphost, WinRT activation, and .mui
// resolution all probe relative to the exe's own directory), while a single-file
// bundle is deprecated (see docs/postmortems/windows-single-file-temp-eviction-and-native-crash-handling.md).
//
// Behavior: forwards the command line verbatim to app\MostaqlK.exe, waits for it, and
// propagates its exit code. Windowless (SUBSYSTEM:WINDOWS) — it never shows UI itself.

#include <windows.h>

#include <string>

namespace {

std::wstring ExeDirectory() {
    wchar_t buf[MAX_PATH * 4];
    const DWORD len = GetModuleFileNameW(nullptr, buf, static_cast<DWORD>(std::size(buf)));
    if (len == 0 || len >= std::size(buf)) {
        return L".";
    }
    const std::wstring path(buf, len);
    const size_t slash = path.find_last_of(L"\\/");
    return slash == std::wstring::npos ? L"." : path.substr(0, slash);
}

// Returns the command line tail after argv[0] (the launcher's own exe token), preserving
// the original quoting of every remaining argument.
std::wstring ArgsTail() {
    const wchar_t* p = GetCommandLineW();
    if (p == nullptr) {
        return L"";
    }
    if (*p == L'"') {
        const wchar_t* end = wcschr(p + 1, L'"');
        p = (end != nullptr) ? end + 1 : p + 1;
    } else {
        while (*p != L'\0' && *p != L' ' && *p != L'\t') {
            ++p;
        }
    }
    while (*p == L' ' || *p == L'\t') {
        ++p;
    }
    return std::wstring(p);
}

int FailWithMessage(DWORD error, const std::wstring& detail) {
    wchar_t buf[512];
    FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, nullptr, error,
                   MAKELANGID(LANG_NEUTRAL, SUBLANG_DEFAULT), buf, static_cast<DWORD>(std::size(buf)),
                   nullptr);
    const std::wstring msg = L"MostaqlK could not start its payload.\n\n" + detail + L"\n\n" + buf;
    MessageBoxW(nullptr, msg.c_str(), L"MostaqlK", MB_ICONERROR | MB_OK | MB_SETFOREGROUND);
    return 2;
}

}  // namespace

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    const std::wstring dir = ExeDirectory();
    const std::wstring payloadDir = dir + L"\\app";
    const std::wstring child = payloadDir + L"\\MostaqlK.exe";

    if (GetFileAttributesW(child.c_str()) == INVALID_FILE_ATTRIBUTES) {
        return FailWithMessage(GetLastError(), L"Missing file: " + child);
    }

    // Child sees its own exe path as argv[0]; the tail keeps original quoting intact.
    std::wstring cmdLine = L"\"" + child + L"\"";
    const std::wstring tail = ArgsTail();
    if (!tail.empty()) {
        cmdLine += L" " + tail;
    }

    SetCurrentDirectoryW(payloadDir.c_str());

    STARTUPINFOW si{};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};
    if (!CreateProcessW(child.c_str(), &cmdLine[0], nullptr, nullptr, FALSE, 0, nullptr,
                        payloadDir.c_str(), &si, &pi)) {
        return FailWithMessage(GetLastError(), L"CreateProcess failed for: " + child);
    }

    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD exitCode = 0;
    GetExitCodeProcess(pi.hProcess, &exitCode);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return static_cast<int>(exitCode);
}
