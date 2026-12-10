// openvi_mods.dll — cargador de .rpf editados para GTA VI bajo LarpCity (y VIctory).
//
// Basado en vicerpf_mods (vicerpf, tools/modloader, de Ethan Aldrich, licencia MIT):
// Copyright (c) Ethan Aldrich. Se permite su uso, copia, modificación y distribución bajo la licencia MIT.
//
// Qué hace:
//  1. Quita la comprobación de firma de los .rpf: al montar un archivo, el juego comprueba el bloque 6
//     (firma) salvo que el bit 0 de los indicadores del dispositivo esté activo
//     (mov al,[rdx+8]; test al,1; sete dl; jmp <open>). Un .rpf reescrito conserva la firma antigua, que
//     ya no cuadra, y el juego se para en System Init. Se cambia "sete dl" por "xor dl,dl" en memoria,
//     antes de que el juego arranque. No se toca nada en disco.
//  2. Redirige las aperturas de .rpf: si el juego abre ...\common.rpf y existe <carpeta de esta dll>\rpf\common.rpf
//     (o ...\pack\x\x.rpf -> rpf\pack\x\x.rpf), abre ese. Así los originales del juego no se tocan.
//
// Larp carga las .dll de Larp\mods al arrancar, antes de mapear la imagen del juego (larp-image-*.dll).
#include <windows.h>
#include <share.h>
#include <winternl.h>
#include <MinHook.h>
#include <atomic>
#include <cstdio>
#include <cstdint>
#include <cstring>
#include <cwctype>
#include <mutex>
#include <string>
#include <utility>
#include <vector>

namespace {

std::wstring g_dir;
FILE* g_log = nullptr;
std::mutex g_lock;
std::vector<std::pair<std::wstring, std::wstring>> g_mods;  // (final de la ruta del juego, .rpf editado)
std::atomic<int> g_seen{0};
const wchar_t kSep = L'\\';

void logf(const wchar_t* fmt, ...) {
    if (!g_log) return;
    std::lock_guard<std::mutex> lock(g_lock);
    SYSTEMTIME t; GetLocalTime(&t);
    fwprintf(g_log, L"[%02d:%02d:%02d.%03d] ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds);
    va_list ap; va_start(ap, fmt); vfwprintf(g_log, fmt, ap); va_end(ap);
    fputwc(L'\n', g_log); fflush(g_log);
}

std::wstring lower(std::wstring s) {
    for (auto& c : s) c = c == L'/' ? kSep : static_cast<wchar_t>(towlower(c));
    return s;
}

void findMods(const std::wstring& dir, const std::wstring& rel) {
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + kSep + L"*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return;
    do {
        std::wstring n = fd.cFileName;
        if (n == L"." || n == L"..") continue;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) findMods(dir + kSep + n, rel + kSep + n);
        else if (n.size() > 4 && lower(n.substr(n.size() - 4)) == L".rpf") g_mods.emplace_back(lower(rel + kSep + n), dir + kSep + n);
    } while (FindNextFileW(h, &fd));
    FindClose(h);
}

std::wstring g_modsLower;
const wchar_t* modFor(const wchar_t* path, DWORD access) {
    if (!path || g_mods.empty()) return nullptr;
    std::wstring p = lower(path);
    if (p.size() <= 4 || p.compare(p.size() - 4, 4, L".rpf") != 0) return nullptr;
    if (p.compare(0, g_modsLower.size(), g_modsLower) == 0) return nullptr;  // ya es uno de los nuestros
    if (g_seen.fetch_add(1) < 400) logf(L"abre %ls", path);
    if (access & (GENERIC_WRITE | GENERIC_ALL)) return nullptr;
    for (auto& m : g_mods) {
        const std::wstring& key = m.first;
        if (p.size() >= key.size() && p.compare(p.size() - key.size(), key.size(), key) == 0) {
            logf(L"  -> %ls", m.second.c_str());
            return m.second.c_str();
        }
    }
    return nullptr;
}

using CreateW = HANDLE(WINAPI*)(LPCWSTR, DWORD, DWORD, LPSECURITY_ATTRIBUTES, DWORD, DWORD, HANDLE);
using Create2 = HANDLE(WINAPI*)(LPCWSTR, DWORD, DWORD, DWORD, void*);
CreateW g_createW = nullptr;
Create2 g_create2 = nullptr;

HANDLE WINAPI hkCreateW(LPCWSTR path, DWORD access, DWORD share, LPSECURITY_ATTRIBUTES sa, DWORD disp, DWORD flags, HANDLE tmpl) {
    const wchar_t* mod = modFor(path, access);
    if (mod) share |= FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;
    return g_createW(mod ? mod : path, access, share, sa, disp, flags, tmpl);
}
HANDLE WINAPI hkCreate2(LPCWSTR path, DWORD access, DWORD share, DWORD disp, void* params) {
    const wchar_t* mod = modFor(path, access);
    if (mod) share |= FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE;
    return g_create2(mod ? mod : path, access, share, disp, params);
}

const uint8_t kSigCheck[] = {0x8A, 0x42, 0x08, 0xA8, 0x01, 0x0F, 0x94, 0xC2, 0xE9};

// RVA de la única coincidencia de pat en las secciones de la imagen (las ejecutables primero)
DWORD findCode(const uint8_t* hdr, const uint8_t* pat, size_t n, bool execOnly) {
    auto nt = reinterpret_cast<const IMAGE_NT_HEADERS64*>(hdr + reinterpret_cast<const IMAGE_DOS_HEADER*>(hdr)->e_lfanew);
    auto sec = IMAGE_FIRST_SECTION(nt);
    DWORD found = 0, hits = 0;
    for (WORD i = 0; i < nt->FileHeader.NumberOfSections; i++) {
        if (execOnly && !(sec[i].Characteristics & IMAGE_SCN_MEM_EXECUTE)) continue;
        DWORD len = sec[i].Misc.VirtualSize;
        const uint8_t* p = hdr + sec[i].VirtualAddress;
        MEMORY_BASIC_INFORMATION mbi{};
        if (!VirtualQuery(p, &mbi, sizeof mbi) || mbi.State != MEM_COMMIT) continue;
        for (DWORD j = 0; j + n <= len; j++)
            if (p[j] == pat[0] && memcmp(p + j, pat, n) == 0) { found = sec[i].VirtualAddress + j; hits++; }
    }
    if (hits > 1) logf(L"patrón de la firma: %lu coincidencias (se esperaba una)", hits);
    return hits == 1 ? found : 0;
}

std::wstring processCommandLine() {
    auto peb = reinterpret_cast<PEB*>(NtCurrentTeb()->ProcessEnvironmentBlock);
    if (!peb || !peb->ProcessParameters) return GetCommandLineW();
    const UNICODE_STRING& s = peb->ProcessParameters->CommandLine;
    return std::wstring(s.Buffer, s.Length / sizeof(wchar_t));
}

std::vector<std::wstring> splitArgs(const std::wstring& line) {
    std::vector<std::wstring> out; std::wstring cur; bool quoted = false, any = false;
    for (wchar_t c : line) {
        if (c == L'"') { quoted = !quoted; any = true; }
        else if ((c == L' ' || c == L'\t') && !quoted) { if (any || !cur.empty()) out.push_back(cur); cur.clear(); any = false; }
        else cur += c;
    }
    if (any || !cur.empty()) out.push_back(cur);
    return out;
}

void patchSignatureCheck(uint8_t* base) {
    DWORD rva = findCode(base, kSigCheck, sizeof kSigCheck, true);
    if (!rva) rva = findCode(base, kSigCheck, sizeof kSigCheck, false);
    if (!rva) {
        // en el ejecutable original de la línea de órdenes (si la copia mapeada difiere)
        auto args = splitArgs(processCommandLine());
        for (size_t i = 1; i < args.size() && !rva; i++) {
            const std::wstring& a = args[i];
            if (a.size() > 4 && _wcsicmp(a.c_str() + a.size() - 4, L".exe") == 0 && GetFileAttributesW(a.c_str()) != INVALID_FILE_ATTRIBUTES) {
                HMODULE orig = LoadLibraryExW(a.c_str(), nullptr, LOAD_LIBRARY_AS_IMAGE_RESOURCE);
                if (orig) { rva = findCode(reinterpret_cast<const uint8_t*>(reinterpret_cast<uintptr_t>(orig) & ~uintptr_t(3)), kSigCheck, sizeof kSigCheck, true); FreeLibrary(orig); }
                logf(L"ejecutable original %ls: patrón en RVA 0x%X", a.c_str(), rva);
            }
        }
    }
    if (!rva) { logf(L"no se encontró la comprobación de firma: los .rpf editados serán rechazados"); return; }
    uint8_t* at = base + rva;
    if (memcmp(at, kSigCheck, sizeof kSigCheck) != 0) { logf(L"comprobación de firma: bytes inesperados en %p, no se cambia", at); return; }
    DWORD old = 0;
    if (!VirtualProtect(at + 5, 3, PAGE_EXECUTE_READWRITE, &old)) { logf(L"VirtualProtect falló (%lu)", GetLastError()); return; }
    static const uint8_t xorDl[3] = {0x30, 0xD2, 0x90};  // xor dl,dl; nop
    memcpy(at + 5, xorDl, 3);
    VirtualProtect(at + 5, 3, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at + 5, 3);
    logf(L"comprobación de firma de los .rpf desactivada en %p (RVA 0x%X)", at, rva);
}

std::atomic<bool> g_done{false};
bool isGameImage(const wchar_t* name, size_t len) {
    return (len >= 11 && _wcsnicmp(name, L"larp-image-", 11) == 0) || (len >= 14 && _wcsnicmp(name, L"victory-image-", 14) == 0);
}
void install(uint8_t* base, const wchar_t* name, size_t len) {
    if (g_done.exchange(true)) return;
    logf(L"imagen del juego %.*ls en %p", (int)len, name, base);
    patchSignatureCheck(base);
}

struct UNICODE_STR { USHORT Length, MaximumLength; PWSTR Buffer; };
struct NotifyData { ULONG Flags; const UNICODE_STR* FullDllName; const UNICODE_STR* BaseDllName; PVOID DllBase; ULONG SizeOfImage; };
using Callback = VOID(CALLBACK*)(ULONG reason, const NotifyData* data, PVOID ctx);
using Register = LONG(NTAPI*)(ULONG flags, Callback cb, PVOID ctx, PVOID* cookie);

VOID CALLBACK onDll(ULONG reason, const NotifyData* d, PVOID) {
    if (reason != 1 || g_done || !d->BaseDllName || !d->BaseDllName->Buffer) return;
    size_t len = d->BaseDllName->Length / sizeof(wchar_t);
    if (!isGameImage(d->BaseDllName->Buffer, len) || d->SizeOfImage < (64u << 20)) return;
    install(static_cast<uint8_t*>(d->DllBase), d->BaseDllName->Buffer, len);
}

// por si la imagen ya estaba cargada
struct LdrEntry { LIST_ENTRY InLoadOrder; LIST_ENTRY InMemoryOrder; LIST_ENTRY InInit; PVOID DllBase; PVOID EntryPoint; ULONG SizeOfImage; UNICODE_STRING FullDllName; UNICODE_STRING BaseDllName; };
void scanLoaded() {
    auto peb = reinterpret_cast<PEB*>(NtCurrentTeb()->ProcessEnvironmentBlock);
    if (!peb || !peb->Ldr) return;
    auto head = reinterpret_cast<LIST_ENTRY*>(&peb->Ldr->InMemoryOrderModuleList);
    for (auto e = head->Flink; e != head; e = e->Flink) {
        auto m = CONTAINING_RECORD(e, LdrEntry, InMemoryOrder);
        if (!m->BaseDllName.Buffer) continue;
        size_t len = m->BaseDllName.Length / sizeof(wchar_t);
        if (isGameImage(m->BaseDllName.Buffer, len) && m->SizeOfImage >= (64u << 20)) { install(static_cast<uint8_t*>(m->DllBase), m->BaseDllName.Buffer, len); return; }
    }
}

template <typename F>
void hook(void* target, void* detour, F* orig, const wchar_t* what) {
    if (!target) { logf(L"%ls: no encontrado", what); return; }
    MH_STATUS st = MH_CreateHook(target, detour, reinterpret_cast<void**>(orig));
    if (st == MH_OK) st = MH_EnableHook(target);
    logf(L"%ls en %p: %S", what, target, MH_StatusToString(st));
}

}  // namespace

extern "C" BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, void*) {
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
    DisableThreadLibraryCalls(inst);
    wchar_t path[MAX_PATH];
    GetModuleFileNameW(inst, path, MAX_PATH);
    g_dir = path;
    g_dir.resize(g_dir.find_last_of(L"/\\"));
    g_log = _wfsopen((g_dir + kSep + L"openvi_mods.log").c_str(), L"w, ccs=UTF-8", _SH_DENYNO);
    logf(L"openvi_mods 1.0 (basado en vicerpf_mods, MIT)");
    g_modsLower = lower(g_dir + kSep + L"rpf" + kSep);
    findMods(g_dir + kSep + L"rpf", L"");
    logf(L"%zu .rpf editados en %ls", g_mods.size(), (g_dir + kSep + L"rpf").c_str());
    for (auto& m : g_mods) logf(L"  %ls", m.first.c_str());
    if (MH_Initialize() == MH_OK && !g_mods.empty()) {
        HMODULE kb = GetModuleHandleW(L"kernelbase.dll");
        hook(reinterpret_cast<void*>(GetProcAddress(kb, "CreateFileW")), reinterpret_cast<void*>(&hkCreateW), &g_createW, L"CreateFileW");
        hook(reinterpret_cast<void*>(GetProcAddress(kb, "CreateFile2")), reinterpret_cast<void*>(&hkCreate2), &g_create2, L"CreateFile2");
    }
    auto reg = reinterpret_cast<Register>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "LdrRegisterDllNotification"));
    PVOID cookie = nullptr;
    LONG s = reg ? reg(0, onDll, nullptr, &cookie) : -1;
    logf(L"aviso de carga de módulos: %ls", s == 0 ? L"registrado" : L"FALLÓ");
    scanLoaded();
    return TRUE;
}
