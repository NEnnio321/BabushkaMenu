// Babushka Menu Setup — installs MelonLoader 0.7.3 + BabushkaMenu.dll into Red Life.
// Native Win32 + GDI+, liquid-glass look on top of the Windows acrylic backdrop.
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <windowsx.h>
#include <objidl.h>
#include <gdiplus.h>
#include <dwmapi.h>
#include <uxtheme.h>
#include <wininet.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <tlhelp32.h>
#include <mmsystem.h>
#include <string>
#include <vector>
#include <thread>
#include <mutex>
#include <atomic>
#include <cmath>
#include <algorithm>
#include <map>
#include "resource.h"

using namespace Gdiplus;
using std::wstring;

static const wchar_t* ML_VERSION = L"v0.7.3";
static const wchar_t* TRAINER_VERSION = L"2.7";
static const wchar_t* GAME_EXE = L"Red Life.exe";
static const wchar_t* LEGACY_DLL = L"Mods\\RedLifeTrainer.dll";   // the mod's name before it became Babushka Menu

// ============================================================ state
static HINSTANCE gInst;
static HWND gWnd;
static float gScale = 1.f;
static const float W = 560.f, H = 640.f;          // window size in DIPs

static wstring gGameDir;             // folder with Red Life.exe
static wstring gGameSource;          // "Found via Steam" etc.
static wstring gZipOverride;         // user-chosen MelonLoader zip
static bool optML = true, optTrainer = true;

enum class St { Missing, Installed, Update, Disabled };
static St stML = St::Missing, stTrainer = St::Missing;
static bool dotnet6 = false;

static std::mutex gMx;
static std::atomic<bool> gBusy{false};
static float gProgress = 0.f, gProgressShown = 0.f;
static wstring gStatus = L"Ready.";
static int gStatusKind = 0;          // 0 normal, 1 ok, 2 error
static DWORD uninstallArmedAt = 0;

// ============================================================ helpers
// Leftovers from a wrong-platform (macOS/Linux) MelonLoader that a Windows game can't use.
static const wchar_t* STRAY[] = { L"melonloader-launch.sh", L"MelonLoader.Bootstrap.dylib", L"MelonLoader.Bootstrap.dylib.dSYM", L"libversion.so", L"MelonLoader.Bootstrap.so" };
static bool FileExists(const wstring& p) { DWORD a = GetFileAttributesW(p.c_str()); return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY); }
static bool DirExists(const wstring& p) { DWORD a = GetFileAttributesW(p.c_str()); return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY); }
static wstring Join(const wstring& a, const wstring& b) { if (a.empty()) return b; return (a.back() == L'\\' || a.back() == L'/') ? a + b : a + L"\\" + b; }

static void SetStatus(const wstring& s, int kind = 0, float progress = -1.f)
{
    { std::lock_guard<std::mutex> l(gMx); gStatus = s; gStatusKind = kind; if (progress >= 0) gProgress = progress; }
    PostMessageW(gWnd, WM_APP + 1, 0, 0);
}

static void PlayRes(int id) { PlaySoundW(MAKEINTRESOURCEW(id), gInst, SND_RESOURCE | SND_ASYNC | SND_NODEFAULT); }

static bool ReadRes(int id, const void** data, DWORD* size)
{
    HRSRC r = FindResourceW(gInst, MAKEINTRESOURCEW(id), RT_RCDATA);
    if (!r) return false;
    HGLOBAL g = LoadResource(gInst, r);
    if (!g) return false;
    *data = LockResource(g); *size = SizeofResource(gInst, r);
    return *data && *size;
}

static std::string ReadFileAll(const wstring& p)
{
    std::string s; HANDLE h = CreateFileW(p.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
    if (h == INVALID_HANDLE_VALUE) return s;
    LARGE_INTEGER sz; GetFileSizeEx(h, &sz);
    if (sz.QuadPart > 0 && sz.QuadPart < (1LL << 31)) { s.resize((size_t)sz.QuadPart); DWORD rd = 0; ReadFile(h, &s[0], (DWORD)s.size(), &rd, 0); s.resize(rd); }
    CloseHandle(h); return s;
}

static bool WriteFileAll(const wstring& p, const void* d, DWORD n)
{
    HANDLE h = CreateFileW(p.c_str(), GENERIC_WRITE, 0, 0, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, 0);
    if (h == INVALID_HANDLE_VALUE) return false;
    DWORD wr = 0; BOOL ok = WriteFile(h, d, n, &wr, 0); CloseHandle(h);
    return ok && wr == n;
}

static wstring Utf8ToW(const std::string& s)
{
    if (s.empty()) return L"";
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), 0, 0);
    wstring w(n, 0); MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), &w[0], n); return w;
}

static bool GameRunning()
{
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return false;
    PROCESSENTRY32W pe{}; pe.dwSize = sizeof(pe); bool found = false;
    if (Process32FirstW(snap, &pe)) do { if (_wcsicmp(pe.szExeFile, GAME_EXE) == 0) { found = true; break; } } while (Process32NextW(snap, &pe));
    CloseHandle(snap); return found;
}

// ============================================================ Steam detection
static wstring RegStr(HKEY root, const wchar_t* key, const wchar_t* val)
{
    wchar_t buf[1024]; DWORD sz = sizeof(buf);
    if (RegGetValueW(root, key, val, RRF_RT_REG_SZ, 0, buf, &sz) == ERROR_SUCCESS) { wstring s = buf; for (auto& c : s) if (c == L'/') c = L'\\'; return s; }
    return L"";
}

static std::vector<wstring> SteamLibraries()
{
    std::vector<wstring> libs;
    wstring steam = RegStr(HKEY_CURRENT_USER, L"Software\\Valve\\Steam", L"SteamPath");
    if (steam.empty()) steam = RegStr(HKEY_LOCAL_MACHINE, L"SOFTWARE\\WOW6432Node\\Valve\\Steam", L"InstallPath");
    if (steam.empty()) steam = L"C:\\Program Files (x86)\\Steam";
    libs.push_back(steam);
    std::string vdf = ReadFileAll(Join(steam, L"steamapps\\libraryfolders.vdf"));
    size_t pos = 0;
    while ((pos = vdf.find("\"path\"", pos)) != std::string::npos)
    {
        size_t q1 = vdf.find('"', pos + 6); if (q1 == std::string::npos) break;
        size_t q2 = q1 + 1; std::string p;
        while (q2 < vdf.size() && vdf[q2] != '"') { if (vdf[q2] == '\\' && q2 + 1 < vdf.size()) { p += vdf[q2 + 1]; q2 += 2; } else p += vdf[q2++]; }
        wstring w = Utf8ToW(p);
        bool dup = false; for (auto& l : libs) if (_wcsicmp(l.c_str(), w.c_str()) == 0) dup = true;
        if (!dup && !w.empty()) libs.push_back(w);
        pos = q2 + 1;
    }
    return libs;
}

static void FindGame()
{
    for (auto& lib : SteamLibraries())
    {
        wstring dir = Join(lib, L"steamapps\\common\\Red Life");
        if (FileExists(Join(dir, GAME_EXE))) { gGameDir = dir; gGameSource = L"Found through Steam"; return; }
    }
    gGameDir.clear(); gGameSource = L"Not found, pick the folder with Red Life.exe";
}

static wstring FindAppId()
{
    for (auto& lib : SteamLibraries())
    {
        WIN32_FIND_DATAW fd; HANDLE h = FindFirstFileW(Join(lib, L"steamapps\\appmanifest_*.acf").c_str(), &fd);
        if (h == INVALID_HANDLE_VALUE) continue;
        do {
            std::string s = ReadFileAll(Join(Join(lib, L"steamapps"), fd.cFileName));
            if (s.find("\"installdir\"") != std::string::npos && s.find("\"Red Life\"") != std::string::npos)
            {
                wstring n = fd.cFileName;                           // appmanifest_<id>.acf
                FindClose(h);
                return n.substr(12, n.size() - 12 - 4);
            }
        } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    return L"";
}

// ============================================================ status checks
static void Refresh()
{
    dotnet6 = false;
    wchar_t pf[MAX_PATH]; GetEnvironmentVariableW(L"ProgramFiles", pf, MAX_PATH);
    WIN32_FIND_DATAW fd; HANDLE h = FindFirstFileW(Join(pf, L"dotnet\\shared\\Microsoft.NETCore.App\\6.*").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE) { dotnet6 = true; FindClose(h); }

    if (gGameDir.empty()) { stML = St::Missing; stTrainer = St::Missing; return; }
    bool mlDir = DirExists(Join(gGameDir, L"MelonLoader"));
    bool stray = false; for (auto f : STRAY) if (FileExists(Join(gGameDir, f)) || DirExists(Join(gGameDir, f))) stray = true;
    if (mlDir && FileExists(Join(gGameDir, L"version.dll")) && !stray) stML = St::Installed;
    else if (mlDir && FileExists(Join(gGameDir, L"version.dll.off"))) stML = St::Disabled;
    else stML = St::Missing;

    wstring dll = Join(gGameDir, L"Mods\\BabushkaMenu.dll");
    bool legacy = FileExists(Join(gGameDir, LEGACY_DLL));                 // old name of this mod
    if (!FileExists(dll)) stTrainer = legacy ? St::Update : St::Missing;
    else if (legacy) stTrainer = St::Update;
    else
    {
        const void* d; DWORD n;
        std::string have = ReadFileAll(dll);
        if (ReadRes(IDR_TRAINER, &d, &n) && have.size() == n && memcmp(have.data(), d, n) == 0) stTrainer = St::Installed;
        else stTrainer = St::Update;
    }
    optML = stML == St::Missing;
    optTrainer = stTrainer != St::Installed;
}

// ============================================================ download + extract
static bool HttpGet(const wstring& url, std::string* toMemory, const wstring& toFile, float p0, float p1, wstring& err)
{
    HINTERNET net = InternetOpenW(L"BabushkaMenuSetup/2.7", INTERNET_OPEN_TYPE_PRECONFIG, 0, 0, 0);
    if (!net) { err = L"No internet access."; return false; }
    const wchar_t* hdr = L"User-Agent: BabushkaMenuSetup\r\nAccept: */*\r\n";
    HINTERNET h = InternetOpenUrlW(net, url.c_str(), hdr, (DWORD)-1, INTERNET_FLAG_RELOAD | INTERNET_FLAG_NO_CACHE_WRITE | INTERNET_FLAG_SECURE | INTERNET_FLAG_NO_UI, 0);
    if (!h) { InternetCloseHandle(net); err = L"Couldn't reach GitHub."; return false; }
    DWORD code = 0, len = sizeof(code);
    HttpQueryInfoW(h, HTTP_QUERY_STATUS_CODE | HTTP_QUERY_FLAG_NUMBER, &code, &len, 0);
    if (code != 200) { InternetCloseHandle(h); InternetCloseHandle(net); err = L"GitHub answered " + std::to_wstring(code) + L"."; return false; }
    DWORD total = 0; len = sizeof(total);
    HttpQueryInfoW(h, HTTP_QUERY_CONTENT_LENGTH | HTTP_QUERY_FLAG_NUMBER, &total, &len, 0);
    HANDLE f = INVALID_HANDLE_VALUE;
    if (!toFile.empty()) { f = CreateFileW(toFile.c_str(), GENERIC_WRITE, 0, 0, CREATE_ALWAYS, 0, 0); if (f == INVALID_HANDLE_VALUE) { err = L"Can't write the temp file."; InternetCloseHandle(h); InternetCloseHandle(net); return false; } }
    char buf[64 * 1024]; DWORD rd = 0; unsigned long long got = 0; bool ok = true;
    while (InternetReadFile(h, buf, sizeof(buf), &rd) && rd > 0)
    {
        if (toMemory) toMemory->append(buf, rd);
        if (f != INVALID_HANDLE_VALUE) { DWORD wr; if (!WriteFile(f, buf, rd, &wr, 0)) { ok = false; err = L"Disk write failed."; break; } }
        got += rd;
        if (total > 0) { std::lock_guard<std::mutex> l(gMx); gProgress = p0 + (p1 - p0) * (float)got / (float)total; }
        static DWORD last = 0; if (GetTickCount() - last > 50) { last = GetTickCount(); PostMessageW(gWnd, WM_APP + 1, 0, 0); }
    }
    if (f != INVALID_HANDLE_VALUE) CloseHandle(f);
    InternetCloseHandle(h); InternetCloseHandle(net);
    if (ok && got == 0) { ok = false; err = L"Download was empty."; }
    return ok;
}

static wstring FindMelonZipUrl(wstring& err)
{
    std::string json;
    wstring api = wstring(L"https://api.github.com/repos/LavaGang/MelonLoader/releases/tags/") + ML_VERSION;
    if (HttpGet(api, &json, L"", 0.02f, 0.05f, err))
    {
        // Release assets include Windows, macOS, Linux and Android builds that can all say "x64".
        // Take exactly MelonLoader.x64.zip first; only fall back to a clearly-Windows x64 zip.
        std::string exact, fallback;
        size_t pos = 0;
        while ((pos = json.find("\"browser_download_url\"", pos)) != std::string::npos)
        {
            size_t q1 = json.find('"', pos + 22);              // opening quote of the value
            if (q1 == std::string::npos) break;
            size_t q2 = json.find('"', q1 + 1);                // closing quote
            if (q2 == std::string::npos) break;
            std::string u = json.substr(q1 + 1, q2 - q1 - 1);
            std::string low = u; for (auto& c : low) c = (char)tolower(c);
            std::string file = low.substr(low.find_last_of('/') + 1);
            if (file == "melonloader.x64.zip") exact = u;
            else if (fallback.empty() && file.find("x64") != std::string::npos && file.size() > 4 && file.substr(file.size() - 4) == ".zip")
            {
                const char* bad[] = { "mac", "osx", "darwin", "linux", "android", "arm", "x86", "installer", "debug" };
                bool ok = true; for (auto b : bad) if (file.find(b) != std::string::npos) ok = false;
                if (ok) fallback = u;
            }
            pos = q2;
        }
        if (!exact.empty()) return Utf8ToW(exact);
        if (!fallback.empty()) return Utf8ToW(fallback);
    }
    return wstring(L"https://github.com/LavaGang/MelonLoader/releases/download/") + ML_VERSION + L"/MelonLoader.x64.zip";
}

// Reads the zip's central directory and checks that it has version.dll at the root.
static bool ZipHasWindowsLoader(const std::string& z)
{
    if (z.size() < 22) return false;
    size_t eocd = std::string::npos;
    for (size_t i = z.size() - 22; ; i--) { if (*(const uint32_t*)&z[i] == 0x06054b50) { eocd = i; break; } if (i == 0 || z.size() - i > 70000) break; }
    if (eocd == std::string::npos) return false;
    uint16_t count = *(const uint16_t*)&z[eocd + 10];
    uint32_t off = *(const uint32_t*)&z[eocd + 16];
    for (uint16_t n = 0; n < count && off + 46 <= z.size(); n++)
    {
        if (*(const uint32_t*)&z[off] != 0x02014b50) return false;
        uint16_t nl = *(const uint16_t*)&z[off + 28], el = *(const uint16_t*)&z[off + 30], cl = *(const uint16_t*)&z[off + 32];
        if (off + 46 + nl > z.size()) return false;
        std::string name = z.substr(off + 46, nl); for (auto& c : name) c = (char)tolower(c);
        if (name == "version.dll") return true;
        off += 46 + nl + el + cl;
    }
    return false;
}


static DWORD RunHidden(wstring cmd)
{
    STARTUPINFOW si{}; si.cb = sizeof(si); PROCESS_INFORMATION pi{};
    if (!CreateProcessW(0, &cmd[0], 0, 0, FALSE, CREATE_NO_WINDOW, 0, 0, &si, &pi)) return (DWORD)-1;
    WaitForSingleObject(pi.hProcess, 180000);
    DWORD code = 1; GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hThread); CloseHandle(pi.hProcess); return code;
}

static bool ExtractZip(const wstring& zip, const wstring& dest)
{
    wchar_t sys[MAX_PATH]; GetSystemDirectoryW(sys, MAX_PATH);
    wstring tar = Join(sys, L"tar.exe");
    if (FileExists(tar) && RunHidden(L"\"" + tar + L"\" -xf \"" + zip + L"\" -C \"" + dest + L"\"") == 0) return true;
    wstring ps = Join(sys, L"WindowsPowerShell\\v1.0\\powershell.exe");
    wstring z = zip, d = dest;
    auto esc = [](wstring s) { wstring o; for (auto c : s) { if (c == L'\'') o += L"''"; else o += c; } return o; };
    return RunHidden(L"\"" + ps + L"\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Expand-Archive -LiteralPath '" + esc(z) + L"' -DestinationPath '" + esc(d) + L"' -Force\"") == 0;
}

static bool Recycle(const wstring& path)
{
    if (!FileExists(path) && !DirExists(path)) return true;
    wstring from = path; from.push_back(L'\0'); from.push_back(L'\0');
    SHFILEOPSTRUCTW op{}; op.wFunc = FO_DELETE; op.pFrom = from.c_str();
    op.fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI;
    return SHFileOperationW(&op) == 0;
}

// ============================================================ actions (worker thread)
static void DoInstall()
{
    wstring err;
    if (gGameDir.empty() || !FileExists(Join(gGameDir, GAME_EXE))) { SetStatus(L"Pick the Red Life folder first.", 2, 0); return; }
    if (GameRunning()) { SetStatus(L"Close Red Life first, then try again.", 2, 0); return; }
    if (!optML && !optTrainer) { SetStatus(L"Nothing selected to install.", 2, 0); return; }

    if (optML)
    {
        wstring zip = gZipOverride;
        if (zip.empty())
        {
            SetStatus(L"Asking GitHub for MelonLoader " + wstring(ML_VERSION) + L"…", 0, 0.02f);
            wstring url = FindMelonZipUrl(err);
            wchar_t tmp[MAX_PATH]; GetTempPathW(MAX_PATH, tmp);
            wstring dir = Join(tmp, L"BabushkaMenuSetup"); CreateDirectoryW(dir.c_str(), 0);
            zip = Join(dir, L"MelonLoader.x64.zip");
            SetStatus(L"Downloading MelonLoader " + wstring(ML_VERSION) + L"…", 0, 0.05f);
            err.clear();
            if (!HttpGet(url, nullptr, zip, 0.05f, 0.70f, err)) { SetStatus(L"Download failed: " + err + L" Use \u201CUse a zip I downloaded\u201D instead.", 2, 0); return; }
        }
        std::string zdata = ReadFileAll(zip);
        if (zdata.size() < 4 || zdata.compare(0, 2, "PK") != 0) { SetStatus(L"That MelonLoader file isn't a zip.", 2, 0); return; }
        if (!ZipHasWindowsLoader(zdata)) { SetStatus(L"That zip isn't the Windows x64 MelonLoader (no version.dll inside). Nothing was changed.", 2, 0); return; }
        zdata.clear(); zdata.shrink_to_fit();
        SetStatus(L"Installing MelonLoader…", 0, 0.75f);
        // start clean: old/mismatched loader files go to the Recycle Bin (MelonLoader rebuilds its cache on first start)
        Recycle(Join(gGameDir, L"MelonLoader"));
        for (auto f : STRAY) Recycle(Join(gGameDir, f));
        Recycle(Join(gGameDir, L"version.dll"));
        Recycle(Join(gGameDir, L"version.dll.off"));
        if (!ExtractZip(zip, gGameDir)) { SetStatus(L"Couldn't unpack MelonLoader. Try running the installer as admin.", 2, 0); return; }
        if (!FileExists(Join(gGameDir, L"version.dll")) || !DirExists(Join(gGameDir, L"MelonLoader"))) { SetStatus(L"MelonLoader files missing after unpacking.", 2, 0); return; }
    }

    if (optTrainer)
    {
        SetStatus(L"Installing Babushka Menu…", 0, 0.88f);
        CreateDirectoryW(Join(gGameDir, L"Mods").c_str(), 0);
        const void* d; DWORD n;
        if (!ReadRes(IDR_TRAINER, &d, &n) || !WriteFileAll(Join(gGameDir, L"Mods\\BabushkaMenu.dll"), d, n))
        { SetStatus(L"Couldn't write into the Mods folder. Try running as admin.", 2, 0); return; }
        Recycle(Join(gGameDir, LEGACY_DLL));                                // remove the old-named copy so it doesn't load twice
    }

    Refresh();
    SetStatus(optML ? L"Done! First start takes a few minutes while MelonLoader sets up the game." : L"Done! Start the game and press F1.", 1, 1.0f);
    optML = false; optTrainer = false;
}

static void DoUninstall()
{
    if (gGameDir.empty()) { SetStatus(L"Pick the Red Life folder first.", 2, 0); return; }
    if (GameRunning()) { SetStatus(L"Close Red Life first, then try again.", 2, 0); return; }
    SetStatus(L"Removing…", 0, 0.3f);
    bool ok = Recycle(Join(gGameDir, L"Mods\\BabushkaMenu.dll"));
    ok &= Recycle(Join(gGameDir, LEGACY_DLL));
    ok &= Recycle(Join(gGameDir, L"version.dll"));
    ok &= Recycle(Join(gGameDir, L"version.dll.off"));
    ok &= Recycle(Join(gGameDir, L"dobby.dll"));
    ok &= Recycle(Join(gGameDir, L"MelonLoader"));
    for (auto f : STRAY) Recycle(Join(gGameDir, f));
    Refresh();
    SetStatus(ok ? L"Removed (moved to the Recycle Bin). Your other Mods and settings were kept." : L"Some files couldn't be removed. Try running as admin.", ok ? 1 : 2, ok ? 1.f : 0.f);
}

static void RunAsync(void (*fn)())
{
    if (gBusy.exchange(true)) return;
    std::thread([fn] { fn(); gBusy = false; PostMessageW(gWnd, WM_APP + 1, 0, 0); }).detach();
}

static void ToggleCoop()
{
    if (gGameDir.empty()) return;
    if (GameRunning()) { SetStatus(L"Close Red Life first.", 2); return; }
    wstring on = Join(gGameDir, L"version.dll"), off = Join(gGameDir, L"version.dll.off");
    if (stML == St::Installed) { if (MoveFileExW(on.c_str(), off.c_str(), MOVEFILE_REPLACE_EXISTING)) SetStatus(L"Mods off. Safe to play co-op.", 1); }
    else if (stML == St::Disabled) { if (MoveFileExW(off.c_str(), on.c_str(), MOVEFILE_REPLACE_EXISTING)) SetStatus(L"Mods on. Solo play only while they're on.", 1); }
    Refresh();
}

// The installer runs as admin; opening things through Explorer starts them as the normal user instead.
static void OpenAsUser(const wstring& target)
{
    wchar_t win[MAX_PATH]; GetWindowsDirectoryW(win, MAX_PATH);
    ShellExecuteW(0, L"open", Join(win, L"explorer.exe").c_str(), (L"\"" + target + L"\"").c_str(), 0, SW_SHOWNORMAL);
}

static void LaunchGame()
{
    wstring id = FindAppId();
    if (!id.empty()) OpenAsUser(L"steam://rungameid/" + id);
    else if (!gGameDir.empty()) OpenAsUser(Join(gGameDir, GAME_EXE));
    SetStatus(L"Starting Red Life… press F1 in game.", 1);
}

static wstring PickPath(bool folder)
{
    wstring out; IFileOpenDialog* dlg = nullptr;
    if (SUCCEEDED(CoCreateInstance(CLSID_FileOpenDialog, 0, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dlg))))
    {
        DWORD o; dlg->GetOptions(&o);
        if (folder) { dlg->SetOptions(o | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM); dlg->SetTitle(L"Pick the Red Life folder (the one with Red Life.exe)"); }
        else { COMDLG_FILTERSPEC f[] = { { L"MelonLoader zip", L"*.zip" } }; dlg->SetFileTypes(1, f); dlg->SetOptions(o | FOS_FORCEFILESYSTEM); dlg->SetTitle(L"Pick MelonLoader.x64.zip"); }
        if (SUCCEEDED(dlg->Show(gWnd)))
        {
            IShellItem* it; if (SUCCEEDED(dlg->GetResult(&it))) { PWSTR p; if (SUCCEEDED(it->GetDisplayName(SIGDN_FILESYSPATH, &p))) { out = p; CoTaskMemFree(p); } it->Release(); }
        }
        dlg->Release();
    }
    return out;
}

// ============================================================ drawing kit
static const Color Accent(255, 10, 132, 255);
static std::map<int, float> anim;
static int hoverId = -1, pressId = -1;
static DWORD lastTick = 0;
static bool animating = false;
static float gDt = 0.016f;
static float Anim(int id, float target, float speed = 14.f)
{
    auto it = anim.find(id); float v = it == anim.end() ? target : it->second;
    v += (target - v) * (1.f - std::exp(-speed * gDt));
    if (std::fabs(v - target) < 0.002f) v = target; else animating = true;
    anim[id] = v; return v;
}

static Color A(const Color& c, float a) { return Color((BYTE)std::clamp(a * 255.f, 0.f, 255.f), c.GetR(), c.GetG(), c.GetB()); }
static Color Wh(float a) { return Color((BYTE)std::clamp(a * 255.f, 0.f, 255.f), 255, 255, 255); }

static void RR(GraphicsPath& p, RectF r, float rad)
{
    rad = std::min(rad, std::min(r.Width, r.Height) / 2.f);
    float d = rad * 2.f;
    p.Reset();
    if (d <= 0.5f) { p.AddRectangle(r); return; }
    p.AddArc(r.X, r.Y, d, d, 180, 90);
    p.AddArc(r.X + r.Width - d, r.Y, d, d, 270, 90);
    p.AddArc(r.X + r.Width - d, r.Y + r.Height - d, d, d, 0, 90);
    p.AddArc(r.X, r.Y + r.Height - d, d, d, 90, 90);
    p.CloseFigure();
}

static void Glass(Graphics& g, RectF r, float rad, Color tint, float tintA, float sheen = 0.16f, float rim = 0.26f)
{
    GraphicsPath p; RR(p, r, rad);
    SolidBrush b(A(tint, tintA)); g.FillPath(&b, &p);
    if (sheen > 0.001f)
    {
        // gradients only inside their band (GDI+ gradients would otherwise repeat)
        GraphicsState gs = g.Save();
        g.SetClip(&p, CombineModeIntersect);
        float th = std::max(2.f, r.Height * 0.62f);
        LinearGradientBrush lg(PointF(0, r.Y - 1.f), PointF(0, r.Y + th + 1.f), Wh(sheen), Wh(0));
        g.FillRectangle(&lg, RectF(r.X, r.Y, r.Width, th));
        float by = r.Y + r.Height * 0.6f, bh = r.Height * 0.4f;
        LinearGradientBrush lb(PointF(0, by - 1.f), PointF(0, by + bh + 1.f), Wh(0), Wh(sheen * 0.35f));
        g.FillRectangle(&lb, RectF(r.X, by, r.Width, bh));
        g.Restore(gs);
    }
    if (rim > 0.001f)
    {
        Pen pen(Wh(rim), 1.f); g.DrawPath(&pen, &p);
        RectF in(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2); GraphicsPath pi; RR(pi, in, std::max(0.f, rad - 1));
        Pen pen2(Wh(rim * 0.25f), 1.f); g.DrawPath(&pen2, &pi);
    }
}

static FontFamily* famRegular; static FontFamily* famSemi;
static void Text(Graphics& g, const wstring& s, RectF r, float size, Color c, bool semibold = false, StringAlignment h = StringAlignmentNear, bool ellipsis = false)
{
    Font f(semibold ? famSemi : famRegular, size, FontStyleRegular, UnitPixel);
    StringFormat sf; sf.SetAlignment(h); sf.SetLineAlignment(StringAlignmentCenter);
    sf.SetFormatFlags(StringFormatFlagsNoWrap); if (ellipsis) sf.SetTrimming(StringTrimmingEllipsisPath);
    SolidBrush sh(Color((BYTE)(c.GetA() * 0.45f), 0, 0, 0)); RectF rs(r.X, r.Y + 1, r.Width, r.Height);
    g.DrawString(s.c_str(), -1, &f, rs, &sf, &sh);
    SolidBrush b(c); g.DrawString(s.c_str(), -1, &f, r, &sf, &b);
}
static void TextWrap(Graphics& g, const wstring& s, RectF r, float size, Color c)
{
    Font f(famRegular, size, FontStyleRegular, UnitPixel);
    StringFormat sf; sf.SetAlignment(StringAlignmentNear); sf.SetLineAlignment(StringAlignmentCenter);
    SolidBrush b(c); g.DrawString(s.c_str(), -1, &f, r, &sf, &b);
}

// clickable regions, rebuilt each paint
struct Hit { int id; RectF r; };
static std::vector<Hit> hits;
static void AddHit(int id, RectF r) { hits.push_back({ id, r }); }

enum { ID_CLOSE = 1, ID_MIN, ID_CHANGE, ID_SW_ML, ID_SW_TR, ID_COOP, ID_INSTALL, ID_UNINSTALL, ID_LAUNCH, ID_ZIP, ID_DOTNET };

static void Button(Graphics& g, int id, RectF r, const wstring& label, int style /*0 glass,1 accent,2 danger*/, bool enabled = true)
{
    float h = Anim(id, enabled && hoverId == id ? 1.f : 0.f);
    float pr = Anim(1000 + id, pressId == id ? 1.f : 0.f, 30.f);
    float dim = enabled ? 1.f : 0.45f;
    RectF rr(r.X + pr * 1.5f, r.Y + pr * 1.5f, r.Width - pr * 3.f, r.Height - pr * 3.f);
    float rad = rr.Height / 2.f;
    if (style == 1) Glass(g, rr, rad, Accent, (0.80f + 0.15f * h) * dim, 0.32f, 0.40f * dim);
    else if (style == 2) Glass(g, rr, rad, Color(255, 235, 72, 77), (0.12f + 0.55f * h) * dim, 0.2f, (0.25f + 0.2f * h) * dim);
    else Glass(g, rr, rad, Color(255, 255, 255, 255), (0.08f + 0.08f * h) * dim, 0.16f + 0.06f * h, (0.22f + 0.14f * h) * dim);
    Text(g, label, rr, 14.f, Wh(0.97f * dim), style != 0, StringAlignmentCenter);
    if (enabled) AddHit(id, r);
}

static void Switch(Graphics& g, int id, RectF sw, bool value, bool enabled = true)
{
    float dim = enabled ? 1.f : 0.45f;
    float k = Anim(2000 + id, value ? 1.f : 0.f, 13.f);
    Glass(g, sw, sw.Height / 2.f, Color(255, 255, 255, 255), 0.12f * (1.f - k) * dim, 0.10f, 0.24f * dim);
    if (k > 0.01f) Glass(g, sw, sw.Height / 2.f, Accent, 0.9f * k * dim, 0.30f * k, 0.34f * k * dim);
    float stretch = std::sin(3.14159f * std::clamp(k, 0.f, 1.f)) * 9.f;
    float kh = sw.Height - 6, kw = kh + stretch;
    float center = (sw.X + 3 + kh / 2) + (sw.Width - 6 - kh) * k;
    float kx = std::clamp(center - kw / 2, sw.X + 3, sw.X + sw.Width - 3 - kw);
    RectF shadow(kx, sw.Y + 4.5f, kw, kh); GraphicsPath sp; RR(sp, shadow, kh / 2); SolidBrush sb(Color((BYTE)(55 * dim), 0, 0, 0)); g.FillPath(&sb, &sp);
    Glass(g, RectF(kx, sw.Y + 3, kw, kh), kh / 2, Color(255, 255, 255, 255), 0.97f * dim, 0.f, 0.55f * dim);
}

static void Chip(Graphics& g, RectF r, const wstring& s, Color c)
{
    Glass(g, r, r.Height / 2, c, 0.22f, 0.15f, 0.30f);
    GraphicsPath dp; RR(dp, RectF(r.X + 9, r.Y + r.Height / 2 - 3.5f, 7, 7), 3.5f); SolidBrush db(c); g.FillPath(&db, &dp);
    Text(g, s, RectF(r.X + 21, r.Y, r.Width - 26, r.Height), 12.f, Wh(0.95f), true);
}

static float ChipW(const wstring& s) { return 34.f + s.size() * 6.6f; }

// ============================================================ paint
static void Paint(Graphics& g)
{
    hits.clear();
    { static ULONGLONG last = 0; ULONGLONG now = GetTickCount64(); gDt = last ? std::clamp((now - last) / 1000.f, 0.001f, 0.05f) : 0.016f; last = now; }
    g.SetSmoothingMode(SmoothingModeAntiAlias);
    g.SetPixelOffsetMode(PixelOffsetModeHalf);
    g.SetTextRenderingHint(TextRenderingHintAntiAliasGridFit);
    g.Clear(Color(0, 0, 0, 0));
    g.ScaleTransform(gScale, gScale);

    // the window itself is the glass: soft tint over the acrylic, sheen, bright rim
    Glass(g, RectF(0.5f, 0.5f, W - 1, H - 1), 8.f, Color(255, 16, 18, 24), 0.42f, 0.12f, 0.22f);
    {   GraphicsPath wp; RR(wp, RectF(1, 1, W - 2, H - 2), 8.f);
        GraphicsState gs = g.Save(); g.SetClip(&wp, CombineModeIntersect);
        LinearGradientBrush ab(PointF(0, -1), PointF(0, 122), A(Accent, 0.16f), A(Accent, 0.f)); g.FillRectangle(&ab, RectF(1, 1, W - 2, 120));
        g.Restore(gs); }

    // header
    Glass(g, RectF(24, 24, 22, 22), 11, Accent, 0.95f, 0.45f, 0.5f);
    Text(g, L"Babushka Menu", RectF(56, 18, 300, 22), 19.f, Wh(1), true);
    Text(g, wstring(L"Setup · trainer ") + TRAINER_VERSION + L" · MelonLoader " + ML_VERSION, RectF(56, 40, 360, 16), 12.f, Wh(0.55f));
    {
        RectF c(W - 46, 18, 30, 30); float h = Anim(ID_CLOSE, hoverId == ID_CLOSE ? 1.f : 0.f);
        Glass(g, c, 15, h > 0.01f ? Color(255, 235, 72, 77) : Color(255, 255, 255, 255), 0.08f + 0.7f * h, 0.18f, 0.24f + 0.2f * h);
        Pen x(Wh(0.9f), 1.6f); x.SetStartCap(LineCapRound); x.SetEndCap(LineCapRound);
        g.DrawLine(&x, c.X + 11, c.Y + 11, c.X + 19, c.Y + 19); g.DrawLine(&x, c.X + 19, c.Y + 11, c.X + 11, c.Y + 19);
        AddHit(ID_CLOSE, c);
        RectF m(W - 84, 18, 30, 30); float hm = Anim(ID_MIN, hoverId == ID_MIN ? 1.f : 0.f);
        Glass(g, m, 15, Color(255, 255, 255, 255), 0.08f + 0.1f * hm, 0.18f, 0.24f + 0.15f * hm);
        g.DrawLine(&x, m.X + 10, m.Y + 15, m.X + 20, m.Y + 15);
        AddHit(ID_MIN, m);
    }

    float x = 24, w = W - 48, y = 76;
    auto section = [&](const wchar_t* t) { Text(g, t, RectF(x + 4, y, w, 16), 11.f, Wh(0.5f), true); y += 22; };

    // ---- game folder
    section(L"GAME FOLDER");
    {
        RectF card(x, y, w, 76); Glass(g, card, 18, Color(255, 255, 255, 255), 0.06f, 0.12f, 0.2f);
        bool found = !gGameDir.empty();
        Text(g, found ? gGameDir : L"Red Life wasn't found", RectF(card.X + 18, card.Y + 12, card.Width - 150, 22), 14.f, Wh(0.95f), true, StringAlignmentNear, true);
        Chip(g, RectF(card.X + 16, card.Y + 42, ChipW(gGameSource), 22), gGameSource, found ? Color(255, 64, 214, 104) : Color(255, 255, 179, 64));
        Button(g, ID_CHANGE, RectF(card.X + card.Width - 118, card.Y + 22, 102, 32), L"Change…", 0, !gBusy);
        y += 76 + 18;
    }

    // ---- components
    section(L"WHAT TO INSTALL");
    {
        RectF card(x, y, w, 186); Glass(g, card, 18, Color(255, 255, 255, 255), 0.06f, 0.12f, 0.2f);
        auto row = [&](int id, float ry, const wstring& title, const wstring& sub, St st, bool& opt, bool canToggle)
        {
            RectF rr(card.X + 8, ry, card.Width - 16, 54);
            float h = Anim(3000 + id, hoverId == id ? 1.f : 0.f);
            if (h > 0.01f) Glass(g, rr, 14, Color(255, 255, 255, 255), 0.05f * h, 0.06f * h, 0.12f * h);
            Text(g, title, RectF(rr.X + 12, rr.Y + 7, 260, 20), 14.5f, Wh(0.96f), true);
            Text(g, sub, RectF(rr.X + 12, rr.Y + 28, 300, 18), 12.f, Wh(0.55f));
            wstring cs; Color cc;
            switch (st) { case St::Installed: cs = L"Installed"; cc = Color(255, 64, 214, 104); break;
                          case St::Update: cs = L"Update ready"; cc = Accent; break;
                          case St::Disabled: cs = L"Off for co-op"; cc = Color(255, 255, 179, 64); break;
                          default: cs = L"Not installed"; cc = Color(255, 200, 200, 210); }
            Chip(g, RectF(rr.X + rr.Width - 72 - ChipW(cs), rr.Y + 16, ChipW(cs), 22), cs, cc);
            Switch(g, id, RectF(rr.X + rr.Width - 60, rr.Y + 13, 50, 28), opt, canToggle && !gBusy);
            if (canToggle && !gBusy) AddHit(id, rr);
        };
        row(ID_SW_ML, card.Y + 8, L"MelonLoader", wstring(L"Mod loader ") + ML_VERSION + L" from LavaGang (GitHub)", stML, optML, !gGameDir.empty());
        row(ID_SW_TR, card.Y + 66, L"Babushka Menu", wstring(L"F1 menu · version ") + TRAINER_VERSION, stTrainer, optTrainer, !gGameDir.empty());
        // .NET line
        RectF dn(card.X + 20, card.Y + 132, card.Width - 40, 40);
        Pen sep(Wh(0.10f), 1.f); g.DrawLine(&sep, card.X + 16, card.Y + 126, card.X + card.Width - 16, card.Y + 126);
        Text(g, L".NET 6 runtime", RectF(dn.X, dn.Y, 200, 40), 13.f, Wh(0.85f), true);
        if (dotnet6) Chip(g, RectF(dn.X + 128, dn.Y + 9, ChipW(L"Found"), 22), L"Found", Color(255, 64, 214, 104));
        else { Chip(g, RectF(dn.X + 128, dn.Y + 9, ChipW(L"Missing"), 22), L"Missing", Color(255, 235, 72, 77)); Button(g, ID_DOTNET, RectF(dn.X + dn.Width - 128, dn.Y + 5, 128, 30), L"Get .NET 6", 0, true); }
        if (dotnet6) Button(g, ID_ZIP, RectF(dn.X + dn.Width - 178, dn.Y + 5, 178, 30), gZipOverride.empty() ? L"Use a zip I downloaded" : L"Using your zip ✓", 0, !gBusy && optML);
        y += 186 + 18;
    }

    // ---- co-op
    {
        RectF card(x, y, w, 58); Glass(g, card, 18, Color(255, 255, 255, 255), 0.06f, 0.12f, 0.2f);
        bool can = stML == St::Installed || stML == St::Disabled;
        float h = Anim(3000 + ID_COOP, hoverId == ID_COOP ? 1.f : 0.f);
        if (h > 0.01f) Glass(g, RectF(card.X + 4, card.Y + 4, card.Width - 8, card.Height - 8), 15, Color(255, 255, 255, 255), 0.05f * h, 0.06f * h, 0.12f * h);
        Text(g, L"Mods on", RectF(card.X + 20, card.Y + 8, 200, 22), 14.5f, Wh(can ? 0.96f : 0.45f), true);
        Text(g, L"Turn off before you join or host a co-op game", RectF(card.X + 20, card.Y + 30, 360, 18), 12.f, Wh(can ? 0.55f : 0.3f));
        Switch(g, ID_COOP, RectF(card.X + card.Width - 68, card.Y + 15, 50, 28), stML == St::Installed, can && !gBusy);
        if (can && !gBusy) AddHit(ID_COOP, card);
        y += 58 + 18;
    }

    // ---- progress + status
    {
        float p; wstring st; int kind;
        { std::lock_guard<std::mutex> l(gMx); p = gProgress; st = gStatus; kind = gStatusKind; }
        gProgressShown += (p - gProgressShown) * (1.f - std::exp(-12.f * gDt)); if (std::fabs(p - gProgressShown) < 0.001f) gProgressShown = p; else animating = true;
        RectF track(x, y, w, 8);
        Glass(g, track, 4, Color(255, 255, 255, 255), 0.10f, 0.f, 0.16f);
        if (gProgressShown > 0.005f)
        {
            RectF fill(x, y, std::max(8.f, w * gProgressShown), 8);
            Color fc = kind == 2 ? Color(255, 235, 72, 77) : kind == 1 ? Color(255, 64, 214, 104) : Accent;
            Glass(g, fill, 4, fc, 0.95f, 0.35f, 0.f);
            if (gBusy) { float t = (GetTickCount() % 1400) / 1400.f; float sx = fill.X + (fill.Width + 60) * t - 60;
                LinearGradientBrush shine(PointF(sx, 0), PointF(sx + 60, 0), Wh(0), Wh(0)); Color cs[3] = { Wh(0), Wh(0.55f), Wh(0) }; REAL ps[3] = { 0, 0.5f, 1 }; shine.SetInterpolationColors(cs, ps, 3);
                GraphicsPath fp; RR(fp, fill, 4); Region rg(&fp); g.SetClip(&rg); g.FillRectangle(&shine, RectF(sx, y, 60, 8)); g.ResetClip(); animating = true; }
        }
        Color sc = kind == 2 ? Color(255, 255, 140, 140) : kind == 1 ? Color(255, 140, 240, 170) : Wh(0.75f);
        TextWrap(g, st, RectF(x + 2, y + 14, w - 4, 38), 13.f, sc);
        y += 60;
    }

    // ---- buttons
    {
        bool armed = uninstallArmedAt && GetTickCount() - uninstallArmedAt < 3500;
        if (uninstallArmedAt && !armed) uninstallArmedAt = 0; else if (armed) animating = true;
        float bw = (w - 16) / 3.f;
        bool anyInstalled = stML != St::Missing || stTrainer != St::Missing;
        Button(g, ID_UNINSTALL, RectF(x, y, bw, 44), armed ? L"Click to confirm" : L"Uninstall", 2, !gBusy && anyInstalled && !gGameDir.empty());
        Button(g, ID_LAUNCH, RectF(x + bw + 8, y, bw, 44), L"Launch game", 0, !gBusy && !gGameDir.empty());
        wstring il = gBusy ? L"Working…" : (optML || optTrainer) ? L"Install" : L"All set ✓";
        Button(g, ID_INSTALL, RectF(x + 2 * (bw + 8), y, bw, 44), il, 1, !gBusy && (optML || optTrainer) && !gGameDir.empty());
        y += 44 + 14;
    }
    Text(g, L"Solo play only. MelonLoader by LavaGang (Apache-2.0).", RectF(x, H - 30, w, 16), 11.f, Wh(0.38f), false, StringAlignmentCenter);
}

static void OnPaint(HWND hwnd)
{
    PAINTSTRUCT ps; HDC hdc = BeginPaint(hwnd, &ps);
    RECT rc; GetClientRect(hwnd, &rc);
    int cw = rc.right - rc.left, ch = rc.bottom - rc.top;
    BP_PAINTPARAMS pp{ sizeof(pp), BPPF_ERASE, nullptr, nullptr };
    HDC mem; HPAINTBUFFER pb = BeginBufferedPaint(hdc, &rc, BPBF_TOPDOWNDIB, &pp, &mem);
    if (pb)
    {
        animating = false;
        Bitmap bmp(cw, ch, PixelFormat32bppPARGB);
        { Graphics g(&bmp); Paint(g); }
        RGBQUAD* bits; int rowW;
        if (SUCCEEDED(GetBufferedPaintBits(pb, &bits, &rowW)))
        {
            BitmapData bd; Rect lr(0, 0, cw, ch);
            if (bmp.LockBits(&lr, ImageLockModeRead, PixelFormat32bppPARGB, &bd) == Ok)
            {
                for (int yy = 0; yy < ch; yy++) memcpy(bits + (size_t)yy * rowW, (BYTE*)bd.Scan0 + (size_t)yy * bd.Stride, (size_t)cw * 4);
                bmp.UnlockBits(&bd);
            }
        }
        EndBufferedPaint(pb, TRUE);
    }
    EndPaint(hwnd, &ps);
    // keep animating while anything is still moving
    bool moving = animating || gBusy;
    SetTimer(hwnd, 1, moving ? 16 : 250, nullptr);
}

// ============================================================ window
static int HitAt(int px, int py)
{
    float x = px / gScale, y = py / gScale;
    for (auto it = hits.rbegin(); it != hits.rend(); ++it) if (it->r.Contains(x, y)) return it->id;
    return -1;
}

static void Click(int id)
{
    switch (id)
    {
    case ID_CLOSE: PostMessageW(gWnd, WM_CLOSE, 0, 0); return;
    case ID_MIN: ShowWindow(gWnd, SW_MINIMIZE); return;
    case ID_CHANGE: { wstring p = PickPath(true); if (!p.empty()) {
            if (FileExists(Join(p, GAME_EXE))) { gGameDir = p; gGameSource = L"Picked by you"; Refresh(); SetStatus(L"Folder set.", 1, 0); }
            else SetStatus(L"That folder has no Red Life.exe in it.", 2, 0); } break; }
    case ID_SW_ML: optML = !optML; break;
    case ID_SW_TR: optTrainer = !optTrainer; break;
    case ID_ZIP: { wstring z = PickPath(false); if (!z.empty()) { gZipOverride = z; SetStatus(L"Will install MelonLoader from your zip.", 0); } break; }
    case ID_DOTNET: OpenAsUser(L"https://dotnet.microsoft.com/download/dotnet/6.0"); break;
    case ID_COOP: ToggleCoop(); break;
    case ID_LAUNCH: LaunchGame(); break;
    case ID_INSTALL: RunAsync(DoInstall); break;
    case ID_UNINSTALL:
        if (uninstallArmedAt && GetTickCount() - uninstallArmedAt < 3500) { uninstallArmedAt = 0; RunAsync(DoUninstall); }
        else uninstallArmedAt = GetTickCount();
        break;
    }
    InvalidateRect(gWnd, 0, FALSE);
}

typedef struct { int Attrib; PVOID pvData; SIZE_T cbData; } WCAD;
typedef struct { int AccentState; int AccentFlags; int GradientColor; int AnimationId; } ACCENTPOLICY;

static void ApplyBackdrop(HWND h)
{
    BOOL dark = TRUE; DwmSetWindowAttribute(h, 20, &dark, sizeof(dark));               // immersive dark mode
    int corner = 2; DwmSetWindowAttribute(h, 33, &corner, sizeof(corner));             // rounded corners (Win11)
    MARGINS m = { -1, -1, -1, -1 }; DwmExtendFrameIntoClientArea(h, &m);
    typedef LONG(WINAPI * RtlGetVersionT)(PRTL_OSVERSIONINFOW);
    RTL_OSVERSIONINFOW vi{ sizeof(vi) };
    if (auto f = (RtlGetVersionT)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion")) f(&vi);
    if (vi.dwBuildNumber >= 22621) { int bd = 3; DwmSetWindowAttribute(h, 38, &bd, sizeof(bd)); }   // acrylic system backdrop
    else
    {   // Windows 10: acrylic blur through the composition API
        typedef BOOL(WINAPI * SWCA)(HWND, WCAD*);
        if (auto swca = (SWCA)GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetWindowCompositionAttribute"))
        { ACCENTPOLICY ap = { 4, 2, (int)0x99181410, 0 }; WCAD d = { 19, &ap, sizeof(ap) }; swca(h, &d); }
    }
}

static LRESULT CALLBACK WndProc(HWND h, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_CREATE: ApplyBackdrop(h); SetTimer(h, 1, 16, 0); return 0;
    case WM_NCCALCSIZE: if (wp) return 0; break;                     // whole window is client area
    case WM_NCHITTEST:
    {
        LRESULT r = DefWindowProcW(h, msg, wp, lp);
        if (r != HTCLIENT) return r;
        POINT pt = { GET_X_LPARAM(lp), GET_Y_LPARAM(lp) }; ScreenToClient(h, &pt);
        if (pt.y < 64 * gScale && HitAt(pt.x, pt.y) < 0) return HTCAPTION;   // drag by the header
        return HTCLIENT;
    }
    case WM_ERASEBKGND: return 1;
    case WM_PAINT: OnPaint(h); return 0;
    case WM_TIMER: InvalidateRect(h, 0, FALSE); return 0;
    case WM_APP + 1: InvalidateRect(h, 0, FALSE); return 0;
    case WM_MOUSEMOVE:
    {
        int id = HitAt(GET_X_LPARAM(lp), GET_Y_LPARAM(lp));
        if (id != hoverId) { hoverId = id; InvalidateRect(h, 0, FALSE); }
        TRACKMOUSEEVENT t{ sizeof(t), TME_LEAVE, h, 0 }; TrackMouseEvent(&t);
        return 0;
    }
    case WM_MOUSELEAVE: hoverId = -1; pressId = -1; InvalidateRect(h, 0, FALSE); return 0;
    case WM_SETCURSOR:
        if (LOWORD(lp) == HTCLIENT && hoverId >= 0) { SetCursor(LoadCursorW(0, IDC_HAND)); return TRUE; }
        break;
    case WM_LBUTTONDOWN: pressId = HitAt(GET_X_LPARAM(lp), GET_Y_LPARAM(lp)); SetCapture(h); InvalidateRect(h, 0, FALSE); return 0;
    case WM_LBUTTONUP:
    {
        ReleaseCapture();
        int id = HitAt(GET_X_LPARAM(lp), GET_Y_LPARAM(lp));
        int was = pressId; pressId = -1;
        if (id >= 0 && id == was) { if (id != ID_CLOSE) PlayRes(IDR_CLICK); Click(id); }
        InvalidateRect(h, 0, FALSE);
        return 0;
    }
    case WM_DPICHANGED:
    {
        gScale = HIWORD(wp) / 96.f;
        RECT* r = (RECT*)lp; SetWindowPos(h, 0, r->left, r->top, r->right - r->left, r->bottom - r->top, SWP_NOZORDER | SWP_NOACTIVATE);
        return 0;
    }
    case WM_CLOSE:
        if (gBusy) { SetStatus(L"Still working, give it a moment…", 0); return 0; }
        ShowWindow(h, SW_HIDE);
        PlaySoundW(MAKEINTRESOURCEW(IDR_SWOSCH), gInst, SND_RESOURCE | SND_SYNC | SND_NODEFAULT);
        DestroyWindow(h); return 0;
    case WM_DESTROY: PostQuitMessage(0); return 0;
    }
    return DefWindowProcW(h, msg, wp, lp);
}

int WINAPI wWinMain(HINSTANCE inst, HINSTANCE, PWSTR, int)
{
    gInst = inst;
    CoInitializeEx(0, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
    GdiplusStartupInput gsi; ULONG_PTR gtok; GdiplusStartup(&gtok, &gsi, 0);
    BufferedPaintInit();
    famRegular = new FontFamily(L"Segoe UI");
    famSemi = new FontFamily(L"Segoe UI Semibold");
    if (famSemi->GetLastStatus() != Ok) { delete famSemi; famSemi = new FontFamily(L"Segoe UI"); }

    FindGame();
    Refresh();
    if (!gGameDir.empty()) gStatus = L"Ready. Pick what to install and hit Install.";

    WNDCLASSEXW wc{ sizeof(wc) };
    wc.lpfnWndProc = WndProc; wc.hInstance = inst; wc.lpszClassName = L"BabushkaMenuSetup";
    wc.hCursor = LoadCursorW(0, IDC_ARROW); wc.hIcon = LoadIconW(inst, MAKEINTRESOURCEW(IDI_APP)); wc.hIconSm = wc.hIcon;
    wc.hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH);
    RegisterClassExW(&wc);

    HDC sdc = GetDC(0); float dpi = (float)GetDeviceCaps(sdc, LOGPIXELSX); ReleaseDC(0, sdc);
    gScale = dpi / 96.f;
    int ww = (int)(W * gScale), wh = (int)(H * gScale);
    RECT wa; SystemParametersInfoW(SPI_GETWORKAREA, 0, &wa, 0);
    gWnd = CreateWindowExW(WS_EX_APPWINDOW, wc.lpszClassName, L"Babushka Menu Setup",
        WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX,
        wa.left + (wa.right - wa.left - ww) / 2, wa.top + (wa.bottom - wa.top - wh) / 2, ww, wh, 0, 0, inst, 0);
    if (auto f = (UINT(WINAPI*)(HWND))GetProcAddress(GetModuleHandleW(L"user32.dll"), "GetDpiForWindow")) { gScale = f(gWnd) / 96.f; SetWindowPos(gWnd, 0, 0, 0, (int)(W * gScale), (int)(H * gScale), SWP_NOMOVE | SWP_NOZORDER); }
    ShowWindow(gWnd, SW_SHOW);
    UpdateWindow(gWnd);
    PlayRes(IDR_SWOSCH);

    MSG m;
    while (GetMessageW(&m, 0, 0, 0)) { TranslateMessage(&m); DispatchMessageW(&m); }
    BufferedPaintUnInit();
    GdiplusShutdown(gtok);
    CoUninitialize();
    return 0;
}
