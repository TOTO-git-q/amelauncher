#pragma once

// ============================================================================
// AME-ZERO v7.0 — Silicon-Boundary Mono Bridge (Zero IL Rewriting / Zero Cache!)
// ============================================================================
// Intercepts UnityPlayer's GetProcAddress(hMono, ...) via clean PE IAT swap:
//   1) mono_jit_init_version ->
//        * Calls mono_dllmap_insert(NULL, "amdaemon_api", NULL, ame_kernel.dll, NULL)
//        * Calls mono_dllmap_insert(NULL, "Cake",         NULL, ame_kernel.dll, NULL)
//        * Installs assembly preload hook ONLY for AmeRuntime + Harmony + SinMod.Api
//        * Boots AmeRuntime.Boot::EarlyInit()
//   2) Stock AMDaemon.NET.dll & stock Assembly-CSharp.dll load 100% UNMODIFIED!
//   3) Invokes AmeRuntime.Boot::OnGameAssemblyLoaded() the instant Assembly-CSharp
//      finishes loading (BEFORE Scene 0 Awake/Start!).
// ============================================================================

#include "ame_win32.h"

typedef void MonoDomain;
typedef void MonoAssembly;
typedef void MonoAssemblyName;
typedef void MonoImage;
typedef void MonoClass;
typedef void MonoMethod;
typedef void MonoObject;
typedef void MonoString;

typedef MonoDomain*   (*PFN_mono_jit_init_version)(const char* root_domain_name, const char* runtime_version);
typedef MonoAssembly* (*PFN_mono_domain_assembly_open)(MonoDomain* domain, const char* name);
typedef MonoAssembly* (*PFN_mono_assembly_open_full)(const char* filename, int* status, int refonly);
typedef MonoAssembly* (*PFN_mono_assembly_preload_func)(MonoAssemblyName* aname, char** assemblies_path, void* user_data);
typedef void          (*PFN_mono_install_assembly_preload_hook)(PFN_mono_assembly_preload_func func, void* user_data);
typedef const char*   (*PFN_mono_assembly_name_get_name)(MonoAssemblyName* aname);
typedef MonoImage*    (*PFN_mono_assembly_get_image)(MonoAssembly* assembly);
typedef MonoClass*    (*PFN_mono_class_from_name)(MonoImage* image, const char* name_space, const char* name);
typedef MonoMethod*   (*PFN_mono_class_get_method_from_name)(MonoClass* klass, const char* name, int param_count);
typedef MonoObject*   (*PFN_mono_runtime_invoke)(MonoMethod* method, void* obj, void** params, MonoObject** exc);
typedef MonoString*   (*PFN_mono_string_new)(MonoDomain* domain, const char* text);
typedef void          (*PFN_mono_dllmap_insert)(void* assembly_image, const char* dll, const char* func, const char* tdll, const char* tfunc);

typedef void (*PFN_AmeLogFn)(const char* line);

static HMODULE                               g_ameMonoModule = nullptr;
static MonoDomain*                           g_ameMonoDomain = nullptr;
static MonoAssembly*                         g_ameRuntimeAsm = nullptr;
static PFN_AmeLogFn                          g_ameMonoLog = nullptr;

static PFN_mono_jit_init_version             g_orig_mono_jit_init_version = nullptr;
static PFN_mono_domain_assembly_open         g_fn_mono_domain_assembly_open = nullptr;
static PFN_mono_assembly_open_full           g_fn_mono_assembly_open_full = nullptr;
static PFN_mono_install_assembly_preload_hook g_fn_mono_install_preload = nullptr;
static PFN_mono_assembly_name_get_name       g_fn_mono_aname_get_name = nullptr;
static PFN_mono_assembly_get_image           g_fn_mono_asm_get_image = nullptr;
static PFN_mono_class_from_name              g_fn_mono_class_from_name = nullptr;
static PFN_mono_class_get_method_from_name   g_fn_mono_class_get_method = nullptr;
static PFN_mono_runtime_invoke               g_fn_mono_runtime_invoke = nullptr;
static PFN_mono_string_new                   g_fn_mono_string_new = nullptr;
static PFN_mono_dllmap_insert                g_fn_mono_dllmap_insert = nullptr;

static char g_ameRuntimeDirUtf8[520]  = {};
static char g_ameConfigPathUtf8[520]  = {};
static char g_ameSelfDllPathUtf8[520] = {};

static bool AmeStrEqNoCaseA(const char* a, const char* b) {
    if (!a || !b) return false;
    while (*a && *b) {
        char ca = *a++, cb = *b++;
        if (ca >= 'A' && ca <= 'Z') ca = (char)(ca + 32);
        if (cb >= 'A' && cb <= 'Z') cb = (char)(cb + 32);
        if (ca != cb) return false;
    }
    return *a == 0 && *b == 0;
}

static size_t AmeStrLenA(const char* s) {
    size_t n = 0;
    while (s && s[n]) n++;
    return n;
}

static bool AmeJoinPathA(char* dst, size_t cap, const char* dir, const char* file) {
    if (!dir || !dir[0] || !file || !file[0]) return false;
    size_t d = 0;
    while (dir[d] && d + 2 < cap) { dst[d] = dir[d]; d++; }
    if (d > 0 && dst[d - 1] != '\\' && dst[d - 1] != '/') dst[d++] = '\\';
    size_t f = 0;
    while (file[f] && d + 1 < cap) { dst[d++] = file[f++]; }
    dst[d] = 0;
    return file[f] == 0;
}

static bool AmeFileExistsA(const char* utf8Path) {
    if (!utf8Path || !utf8Path[0]) return false;
    wchar_t wbuf[520] = {};
    if (MultiByteToWideChar(CP_UTF8_VAL, 0, utf8Path, -1, wbuf, 519) <= 0) return false;
    DWORD attr = GetFileAttributesW(wbuf);
    return attr != INVALID_FILE_ATTRS && (attr & 0x10u) == 0;
}

static void AmeLoadEnvUtf8(const wchar_t* envName, char* outUtf8, size_t outCap) {
    wchar_t wbuf[520] = {};
    DWORD len = GetEnvironmentVariableW(envName, wbuf, 519);
    if (len == 0 || len >= 519) { outUtf8[0] = 0; return; }
    int n = WideCharToMultiByte(CP_UTF8_VAL, 0, wbuf, -1, outUtf8, (int)outCap, nullptr, nullptr);
    if (n <= 0) outUtf8[0] = 0;
}

static void AmeBufAppendA(char* dst, size_t cap, const char* src) {
    if (!dst || cap == 0 || !src) return;
    size_t d = AmeStrLenA(dst);
    size_t i = 0;
    while (src[i] && d + 1 < cap) dst[d++] = src[i++];
    dst[d] = 0;
}

static void AmeInitMonoPaths(HMODULE hSelf, PFN_AmeLogFn logFn) {
    g_ameMonoLog = logFn;
    AmeLoadEnvUtf8(L"AME_RUNTIME_DIR", g_ameRuntimeDirUtf8, sizeof(g_ameRuntimeDirUtf8));
    AmeLoadEnvUtf8(L"AME_CONFIG_PATH", g_ameConfigPathUtf8, sizeof(g_ameConfigPathUtf8));

    wchar_t selfW[520] = {};
    if (GetModuleFileNameW(hSelf, selfW, 519) > 0) {
        WideCharToMultiByte(CP_UTF8_VAL, 0, selfW, -1, g_ameSelfDllPathUtf8, (int)sizeof(g_ameSelfDllPathUtf8), nullptr, nullptr);
    }

    if (g_ameMonoLog) {
        char msg[600];
        msg[0] = 0;
        AmeBufAppendA(msg, sizeof(msg), "AME-ZERO Mono runtime=");
        AmeBufAppendA(msg, sizeof(msg), g_ameRuntimeDirUtf8[0] ? g_ameRuntimeDirUtf8 : "(none)");
        g_ameMonoLog(msg);
        msg[0] = 0;
        AmeBufAppendA(msg, sizeof(msg), "AME-ZERO Mono self=");
        AmeBufAppendA(msg, sizeof(msg), g_ameSelfDllPathUtf8[0] ? g_ameSelfDllPathUtf8 : "(none)");
        g_ameMonoLog(msg);
    }
}

static void AmeInvokeBootMethod(const char* methodName) {
    if (!g_ameRuntimeAsm || !g_ameMonoDomain || !g_fn_mono_asm_get_image ||
        !g_fn_mono_class_from_name || !g_fn_mono_class_get_method || !g_fn_mono_runtime_invoke) {
        return;
    }
    MonoImage* img = g_fn_mono_asm_get_image(g_ameRuntimeAsm);
    if (!img) return;
    MonoClass* cls = g_fn_mono_class_from_name(img, "AmeRuntime", "Boot");
    if (!cls) {
        if (g_ameMonoLog) g_ameMonoLog("AmeMono ERROR: AmeRuntime.Boot class not found");
        return;
    }
    MonoMethod* fn = g_fn_mono_class_get_method(cls, methodName, 1);
    if (!fn) {
        if (g_ameMonoLog) {
            char msg[160];
            wsprintfA(msg, "AmeMono ERROR: AmeRuntime.Boot::%s(string) not found", methodName);
            g_ameMonoLog(msg);
        }
        return;
    }
    MonoString* arg = g_fn_mono_string_new ? g_fn_mono_string_new(g_ameMonoDomain, g_ameConfigPathUtf8) : nullptr;
    void* args[1] = { arg };
    MonoObject* exc = nullptr;
    g_fn_mono_runtime_invoke(fn, nullptr, args, &exc);
    if (g_ameMonoLog) {
        char msg[192];
        wsprintfA(msg, exc ? "AmeMono ERROR: AmeRuntime.Boot::%s threw (exc=%p)"
                           : "AmeMono: AmeRuntime.Boot::%s returned (exc=%p)", methodName, exc);
        g_ameMonoLog(msg);
    }
}

// Called once, from the mono_jit_init_version hook. Everything after EarlyInit (including the
// Assembly-CSharp hand-off, which rides Mono's own AssemblyLoad event) is owned by AmeRuntime.
static void AmeEnsureRuntimeLoaded() {
    if (g_ameRuntimeAsm) return;
    if (!g_ameMonoDomain || !g_fn_mono_domain_assembly_open || !g_ameRuntimeDirUtf8[0]) {
        if (g_ameMonoLog) g_ameMonoLog("AmeMono ERROR: AmeRuntime.dll not loaded (no domain, mono_domain_assembly_open or runtime dir)");
        return;
    }
    char rtPath[560];
    if (!AmeJoinPathA(rtPath, sizeof(rtPath), g_ameRuntimeDirUtf8, "AmeRuntime.dll")) return;
    g_ameRuntimeAsm = g_fn_mono_domain_assembly_open(g_ameMonoDomain, rtPath);
    if (g_ameMonoLog) {
        char msg[640];
        wsprintfA(msg, "AmeMono: Loaded AmeRuntime.dll -> %p (", g_ameRuntimeAsm);
        AmeBufAppendA(msg, sizeof(msg), rtPath);
        AmeBufAppendA(msg, sizeof(msg), ")");
        g_ameMonoLog(msg);
    }
    if (g_ameRuntimeAsm) {
        AmeInvokeBootMethod("EarlyInit");
    }
}

static MonoAssembly* AmeMonoPreloadHook(MonoAssemblyName* aname, char** assemblies_path, void* user_data) {
    (void)assemblies_path;
    (void)user_data;
    if (!aname || !g_fn_mono_aname_get_name || !g_fn_mono_assembly_open_full) return nullptr;
    const char* name = g_fn_mono_aname_get_name(aname);
    if (!name || !name[0]) return nullptr;

    // ZERO redirection of AMDaemon.NET or Assembly-CSharp — 100% STOCK SDEZ!
    // This is AmeRuntime's managed closure that the game's Managed folder lacks; HarmonyX 2.10 and
    // MonoMod 22 are compiled against Mono.Cecil 0.10.4.0, the build dist\runtime ships.
    if (AmeStrEqNoCaseA(name, "SinMod.Api") ||
        AmeStrEqNoCaseA(name, "0Harmony") ||
        AmeStrEqNoCaseA(name, "MonoMod.RuntimeDetour") ||
        AmeStrEqNoCaseA(name, "MonoMod.Utils") ||
        AmeStrEqNoCaseA(name, "Mono.Cecil") ||
        AmeStrEqNoCaseA(name, "AmeRuntime")) {
        char fileName[128], target[560];
        wsprintfA(fileName, "%s.dll", name);
        if (g_ameRuntimeDirUtf8[0] && AmeJoinPathA(target, sizeof(target), g_ameRuntimeDirUtf8, fileName) && AmeFileExistsA(target)) {
            int st = 0;
            return g_fn_mono_assembly_open_full(target, &st, 0);
        }
    }
    return nullptr;
}

static void AmeResolveMonoApis(HMODULE hMono) {
    if (!hMono || g_ameMonoModule == hMono) return;
    g_ameMonoModule = hMono;
    g_fn_mono_domain_assembly_open = (PFN_mono_domain_assembly_open)GetProcAddress(hMono, "mono_domain_assembly_open");
    g_fn_mono_assembly_open_full   = (PFN_mono_assembly_open_full)GetProcAddress(hMono, "mono_assembly_open_full");
    g_fn_mono_install_preload   = (PFN_mono_install_assembly_preload_hook)GetProcAddress(hMono, "mono_install_assembly_preload_hook");
    g_fn_mono_aname_get_name    = (PFN_mono_assembly_name_get_name)GetProcAddress(hMono, "mono_assembly_name_get_name");
    g_fn_mono_asm_get_image     = (PFN_mono_assembly_get_image)GetProcAddress(hMono, "mono_assembly_get_image");
    g_fn_mono_class_from_name   = (PFN_mono_class_from_name)GetProcAddress(hMono, "mono_class_from_name");
    g_fn_mono_class_get_method  = (PFN_mono_class_get_method_from_name)GetProcAddress(hMono, "mono_class_get_method_from_name");
    g_fn_mono_runtime_invoke    = (PFN_mono_runtime_invoke)GetProcAddress(hMono, "mono_runtime_invoke");
    g_fn_mono_string_new        = (PFN_mono_string_new)GetProcAddress(hMono, "mono_string_new");
    g_fn_mono_dllmap_insert     = (PFN_mono_dllmap_insert)GetProcAddress(hMono, "mono_dllmap_insert");
}

static MonoDomain* AmeHook_mono_jit_init_version(const char* root_domain_name, const char* runtime_version) {
    MonoDomain* dom = g_orig_mono_jit_init_version(root_domain_name, runtime_version);
    g_ameMonoDomain = dom;

    // SILICON-BOUNDARY HYPERVISOR BINDING:
    // Route stock AMDaemon.NET.dll ("amdaemon_api") & stock Assembly-CSharp.dll ("Cake")
    // straight into ame_kernel.dll with ZERO IL rewriting and ZERO disk mutation!
    if (dom && g_fn_mono_dllmap_insert && g_ameSelfDllPathUtf8[0]) {
        g_fn_mono_dllmap_insert(nullptr, "amdaemon_api",     nullptr, g_ameSelfDllPathUtf8, nullptr);
        g_fn_mono_dllmap_insert(nullptr, "amdaemon_api.dll", nullptr, g_ameSelfDllPathUtf8, nullptr);
        g_fn_mono_dllmap_insert(nullptr, "Cake",             nullptr, g_ameSelfDllPathUtf8, nullptr);
        g_fn_mono_dllmap_insert(nullptr, "Cake.dll",         nullptr, g_ameSelfDllPathUtf8, nullptr);
        if (g_ameMonoLog) {
            char msg[640];
            msg[0] = 0;
            AmeBufAppendA(msg, sizeof(msg), "AME-ZERO SILICON DLLMAP: amdaemon_api + Cake -> ");
            AmeBufAppendA(msg, sizeof(msg), g_ameSelfDllPathUtf8);
            AmeBufAppendA(msg, sizeof(msg), " (100% stock SDEZ!)");
            g_ameMonoLog(msg);
        }
    }

    if (dom && g_fn_mono_install_preload) {
        g_fn_mono_install_preload(&AmeMonoPreloadHook, nullptr);
    }
    AmeEnsureRuntimeLoaded();
    return dom;
}
