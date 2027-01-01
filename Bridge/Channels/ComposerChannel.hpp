#pragma once

#include <cstddef>
#include <string>
#include <vector>

// ============================================================================
//  CHANNEL 10: ON-DEMAND RESHADE PRESET COMPOSER CONTROL CHANNEL (ABI v2)
//  Zero per-frame overhead when idle — SPSC lock-free ring buffer (32 cmds)
//  plus native ReShade 6 overlay event sync & O(1) deque undo/redo history.
// ============================================================================

static constexpr uint32_t HCOMP_CMD_MAGIC     = 0x48434D32u; // 'HCM2'
static constexpr uint32_t HCOMP_CMD_VERSION   = 2u;
static constexpr uint32_t HCOMP_CMD_QUEUE_CAP = 32u;
static constexpr uint32_t HCOMP_STAT_MAGIC    = 0x48435331u; // 'HCS1'
static constexpr uint32_t HCOMP_STAT_VERSION  = 2u;
static constexpr uint32_t HCOMP_MAX_TECHS     = 1024u;

static constexpr uint32_t HCOMP_CMD_REFRESH       = 1u;
static constexpr uint32_t HCOMP_CMD_SET_PRESET    = 2u;
static constexpr uint32_t HCOMP_CMD_SAVE_PRESET   = 3u;
static constexpr uint32_t HCOMP_CMD_SET_TECH      = 4u;
static constexpr uint32_t HCOMP_CMD_MOVE_TECH     = 5u;
static constexpr uint32_t HCOMP_CMD_AUTOSORT      = 6u;
static constexpr uint32_t HCOMP_CMD_SET_EFFECTS   = 7u;
static constexpr uint32_t HCOMP_CMD_RELOAD_ALL    = 8u;
static constexpr uint32_t HCOMP_CMD_REORDER_TECH  = 9u;
static constexpr uint32_t HCOMP_CMD_UNDO_ORDER    = 10u;
static constexpr uint32_t HCOMP_CMD_REDO_ORDER    = 11u;
static constexpr uint32_t HCOMP_HISTORY_MAX       = 100u;

static constexpr int32_t  HCOMP_PRESET_FLAG_SAVE_FIRST         = 1;
static constexpr int32_t  HCOMP_PRESET_FLAG_ENFORCE_LUMIA_ONLY = 2;

#pragma pack(push, 4)
struct HCompCmdSlotV2
{
    uint32_t cmdSeq;
    uint32_t cmdType;
    int32_t  arg0;
    int32_t  arg1;
    char     textArg[528];
    char     effectFile[64];
};

struct HCompCmdQueueV2
{
    uint32_t       magic;
    uint32_t       version;
    uint32_t       capacity;
    uint32_t       writeIdx;
    uint32_t       pad0;
    uint32_t       pad1;
    uint32_t       pad2;
    uint32_t       pad3;
    HCompCmdSlotV2 slots[HCOMP_CMD_QUEUE_CAP];
};

struct HCompTechEntryV1
{
    uint32_t enabled;
    uint32_t flags;        // bit 0 = isLumia
    char     name[64];
    char     effectFile[64];
};

struct HCompStatusV1
{
    uint32_t         magic;
    uint32_t         version;
    uint32_t         sequence;
    uint32_t         lastHandledCmdSeq;
    uint32_t         bridgeHeartbeat;
    uint32_t         effectsEnabled;
    uint32_t         techniqueCount;
    uint32_t         lastCmdResult; // 0 = ok, 1 = error
    char             currentPresetPath[528];
    HCompTechEntryV1 techniques[HCOMP_MAX_TECHS];
};
#pragma pack(pop)

static_assert(sizeof(HCompCmdSlotV2) == 608, "HCompCmdSlotV2 size mismatch");
static_assert(sizeof(HCompCmdQueueV2) == 19488, "HCompCmdQueueV2 size mismatch");
static_assert(sizeof(HCompTechEntryV1) == 136, "HCompTechEntryV1 size mismatch");
static_assert(sizeof(HCompStatusV1) == 139824, "HCompStatusV1 size mismatch");

static HANDLE           g_compCmdHandle          = nullptr;
static HCompCmdQueueV2 *g_compCmdView            = nullptr;
static HANDLE           g_compStatusHandle       = nullptr;
static HCompStatusV1   *g_compStatusView         = nullptr;
static uint32_t         g_compCmdReadIdx         = 0u;
static bool             g_compCmdQueueSynced     = false;
static uint32_t         g_compLastCmdSeq         = 0u;
static uint32_t         g_compHeartbeat          = 0u;
static uint32_t         g_compWriteSeq           = 0u;
static bool             g_compDirtySnap          = true;
static int              g_compLastEffects        = -1;
static bool             g_compPendingEnforceLumia = false;
static uint32_t         g_compEnforceLumiaMask   = 0u; // 0 = all 8 core Lumia modules
static uint64_t         g_compEnforceDeadlineMs  = 0ULL;
static int              g_compPendingSnapDelay   = 0;
static uint32_t         g_compPendingCmdResult   = 0u;
static HCompStatusV1    g_compScratchSnap        = {};

struct HCompOrderSnap
{
    uint32_t         count = 0u;
    effect_technique list[HCOMP_MAX_TECHS] = {};
};

static std::deque<HCompOrderSnap> g_compUndoStack;
static std::deque<HCompOrderSnap> g_compRedoStack;

static void CancelPendingUiBindBackup();

static void ClearComposerOrderHistory()
{
    g_compUndoStack.clear();
    g_compRedoStack.clear();
}

static void CaptureComposerOrder(effect_runtime *runtime, HCompOrderSnap &out)
{
    out.count = 0u;
    runtime->enumerate_techniques(nullptr, [&out](effect_runtime *, effect_technique tech) {
        if (out.count < HCOMP_MAX_TECHS)
            out.list[out.count++] = tech;
    });
}

static void PushComposerSnap(std::deque<HCompOrderSnap> &stack, const HCompOrderSnap &snap)
{
    if (stack.size() >= HCOMP_HISTORY_MAX)
        stack.pop_front();
    stack.push_back(snap);
}

static void PushComposerUndoFromRuntime(effect_runtime *runtime)
{
    static HCompOrderSnap s_snap;
    CaptureComposerOrder(runtime, s_snap);
    if (s_snap.count > 0u)
    {
        PushComposerSnap(g_compUndoStack, s_snap);
        g_compRedoStack.clear();
    }
}

static void TryOpenComposerSharedMemory()
{
    if (g_compCmdView == nullptr)
    {
        wchar_t mapName[96] = {};
        MakePidMapName(mapName, L"Local\\LumiaComposerCmd_v2");
        g_compCmdHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
        if (g_compCmdHandle != nullptr)
        {
            g_compCmdView = static_cast<HCompCmdQueueV2 *>(
                MapViewOfFile(g_compCmdHandle, FILE_MAP_READ, 0, 0, sizeof(HCompCmdQueueV2)));
            if (g_compCmdView == nullptr)
            {
                CloseHandle(g_compCmdHandle);
                g_compCmdHandle = nullptr;
            }
        }
    }

    if (g_compStatusView == nullptr)
    {
        wchar_t mapName[96] = {};
        MakePidMapName(mapName, L"Local\\LumiaComposerStatus_v2");
        g_compStatusHandle = OpenFileMappingW(FILE_MAP_WRITE, FALSE, mapName);
        if (g_compStatusHandle != nullptr)
        {
            g_compStatusView = static_cast<HCompStatusV1 *>(
                MapViewOfFile(g_compStatusHandle, FILE_MAP_WRITE, 0, 0, sizeof(HCompStatusV1)));
            if (g_compStatusView == nullptr)
            {
                CloseHandle(g_compStatusHandle);
                g_compStatusHandle = nullptr;
            }
        }
    }
}

static void CloseComposerSharedMemory()
{
    if (g_compCmdView != nullptr)    { UnmapViewOfFile(g_compCmdView); g_compCmdView = nullptr; }
    if (g_compCmdHandle != nullptr)  { CloseHandle(g_compCmdHandle);   g_compCmdHandle = nullptr; }
    if (g_compStatusView != nullptr) { UnmapViewOfFile(g_compStatusView); g_compStatusView = nullptr; }
    if (g_compStatusHandle != nullptr){ CloseHandle(g_compStatusHandle);  g_compStatusHandle = nullptr; }
    g_compCmdReadIdx          = 0u;
    g_compCmdQueueSynced      = false;
    g_compLastCmdSeq          = 0u;
    g_compDirtySnap           = true;
    g_compLastEffects         = -1;
    g_compPendingEnforceLumia = false;
    g_compEnforceLumiaMask    = 0u;
    g_compEnforceDeadlineMs   = 0ULL;
    g_compPendingSnapDelay    = 0;
    g_compPendingCmdResult    = 0u;
    ClearComposerOrderHistory();
}

static int ComputeLumiaSortRank(const char *techName, const char *effectFile = nullptr);

static int ResolveLumiaModuleBit(const char *techName)
{
    if (ContainsCaseInsensitive(techName, "LUMIA_STUDIOLIGHT"))     return 0;
    if (ContainsCaseInsensitive(techName, "LUMIA_COLORSTUDIO"))     return 1;
    if (ContainsCaseInsensitive(techName, "LUMIA_OPTICSDOF"))       return 2;
    if (ContainsCaseInsensitive(techName, "LUMIA_SSGI_STUDIO"))     return 3;
    if (ContainsCaseInsensitive(techName, "LUMIA_GODRAYS"))         return 4;
    if (ContainsCaseInsensitive(techName, "LUMIA_VERTICALPREVIEW")) return 5;
    if (ContainsCaseInsensitive(techName, "LUMIA_STAGEDEPTH"))      return 6;
    if (ContainsCaseInsensitive(techName, "LUMIA_PARTICLES"))       return 7;
    return -1;
}

static bool EnforceLumiaOnlyPipeline(effect_runtime *runtime, uint32_t moduleMask, uint32_t *outCount = nullptr)
{
    if (runtime == nullptr)
        return false;

    struct LumiaItem { effect_technique tech; int rank; };
    static LumiaItem items[HCOMP_MAX_TECHS] = {};
    uint32_t count = 0u;
    bool mutated = false;

    runtime->enumerate_techniques(nullptr, [&](effect_runtime *rt, effect_technique tech) {
        if (count >= HCOMP_MAX_TECHS)
            return;
        char nm[64] = {};
        size_t nl = sizeof(nm);
        rt->get_technique_name(tech, nm, &nl);
        nm[sizeof(nm) - 1] = '\0';

        char fx[64] = {};
        size_t fl = sizeof(fx);
        rt->get_technique_effect_name(tech, fx, &fl);
        fx[sizeof(fx) - 1] = '\0';

        const bool isLumia  = ContainsCaseInsensitive(nm, "LUMIA_");
        const bool isActive = rt->get_technique_state(tech);
        if (isLumia)
        {
            const int bit = ResolveLumiaModuleBit(nm);
            const bool wantOn = (moduleMask == 0u) || (bit >= 0 && (moduleMask & (1u << bit)) != 0u);
            if (wantOn != isActive)
            {
                rt->set_technique_state(tech, wantOn);
                mutated = true;
            }
        }
        else if (isActive)
        {
            rt->set_technique_state(tech, false);
            mutated = true;
        }

        items[count].tech = tech;
        items[count].rank = isLumia ? ComputeLumiaSortRank(nm, fx) : 300;
        ++count;
    });

    if (outCount != nullptr)
        *outCount = count;

    if (count == 0u)
        return false;

    bool alreadyOrdered = true;
    for (uint32_t i = 1u; i < count; ++i)
    {
        if (items[i - 1u].rank > items[i].rank)
        {
            alreadyOrdered = false;
            break;
        }
    }

    if (!alreadyOrdered)
    {
        for (uint32_t i = 1u; i < count; ++i)
        {
            LumiaItem key = items[i];
            uint32_t j = i;
            while (j > 0u && items[j - 1u].rank > key.rank)
            {
                items[j] = items[j - 1u];
                --j;
            }
            items[j] = key;
        }

        static effect_technique ordered[HCOMP_MAX_TECHS] = {};
        for (uint32_t i = 0u; i < count; ++i)
            ordered[i] = items[i].tech;
        runtime->reorder_techniques(count, ordered);
        mutated = true;
    }

    return mutated;
}

static void TryApplyPendingEnforceLumia(effect_runtime *runtime)
{
    if (!g_compPendingEnforceLumia || runtime == nullptr)
        return;

    uint32_t techCount = 0u;
    EnforceLumiaOnlyPipeline(runtime, g_compEnforceLumiaMask, &techCount);
    if (techCount > 0u)
    {
        g_compPendingEnforceLumia = false;
        g_compEnforceLumiaMask    = 0u;
        g_compEnforceDeadlineMs   = 0ULL;
        g_compDirtySnap           = true;
        g_hasScannedConflicts     = false;
    }
}

static void OnComposerReloadedEffects(effect_runtime *runtime)
{
    ClearComposerOrderHistory();
    g_compPendingSnapDelay = 0;
    if (g_compPendingEnforceLumia)
        TryApplyPendingEnforceLumia(runtime);
    g_compDirtySnap       = true;
    g_hasScannedConflicts = false;
}

static void OnComposerPresetChanged(effect_runtime *runtime)
{
    ClearComposerOrderHistory();
    CancelPendingUiBindBackup();
    g_compPendingSnapDelay = 0;
    if (g_compPendingEnforceLumia)
        TryApplyPendingEnforceLumia(runtime);
    g_compDirtySnap       = true;
    g_hasScannedConflicts = false;
}

static void OnComposerOverlayMutated()
{
    g_compDirtySnap       = true;
    g_hasScannedConflicts = false;
}

static bool IsExternalDofTechnique(const char *techName, const char *effectFile)
{
    if (ContainsCaseInsensitive(techName, "LUMIA_"))
        return false;
    if (ContainsCaseInsensitive(techName, "ADOF") ||
        ContainsCaseInsensitive(techName, "CINEMATICDOF") ||
        ContainsCaseInsensitive(techName, "QUINT_DOF") ||
        ContainsCaseInsensitive(techName, "MAGICDOF") ||
        ContainsCaseInsensitive(techName, "MATSODOF") ||
        ContainsCaseInsensitive(techName, "RINGDOF") ||
        ContainsCaseInsensitive(techName, "GP65CJ042DOF") ||
        ContainsCaseInsensitive(techName, "MARTYMCFLY") ||
        ContainsCaseInsensitive(techName, "MARTYSMODS_DOF") ||
        ContainsCaseInsensitive(techName, "DEPTHOFFIELD") ||
        ContainsCaseInsensitive(techName, "FOCALDOF") ||
        ContainsCaseInsensitive(techName, "LIGHTDOF") ||
        ContainsCaseInsensitive(techName, "PIRATE_DEPTH_DOF") ||
        ContainsCaseInsensitive(techName, "DEPTHSHARPENSTATICDOF"))
        return true;

    if (effectFile != nullptr && effectFile[0] != '\0')
    {
        if (ContainsCaseInsensitive(effectFile, "DEPTHOFFIELD") ||
            ContainsCaseInsensitive(effectFile, "QUINT_DOF") ||
            ContainsCaseInsensitive(effectFile, "CINEMATICDOF") ||
            ContainsCaseInsensitive(effectFile, "FOCALDOF") ||
            ContainsCaseInsensitive(effectFile, "LIGHTDOF") ||
            ContainsCaseInsensitive(effectFile, "PIRATE_DEPTH_DOF") ||
            _stricmp(effectFile, "DOF.fx") == 0)
            return true;
    }
    return false;
}

// Unified optical pipeline rank table — mirrors PresetComposer.ComputeSortRank() in C#.
static int ComputeLumiaSortRank(const char *techName, const char *effectFile)
{
    // 90: UI mask / RestoreUI (check BEFORE KeepUI because FFRestoreUI lives in KeepUI.fx!)
    if (ContainsCaseInsensitive(techName, "RESTOREUI") ||
        ContainsCaseInsensitive(techName, "UIMASK_BOTTOM"))         return 90;

    // -10: UI mask / KeepUI capture (must precede all effects when Native Pre-UI is OFF)
    if (ContainsCaseInsensitive(techName, "KEEPUI") ||
        ContainsCaseInsensitive(techName, "UIMASK_TOP"))            return -10;

    // 0: Pre-pass optical flow / normal analysis (must read clean raw game frame)
    if (ContainsCaseInsensitive(techName, "LAUNCHPAD"))             return 0;

    // 1-2: Lumia 3D Lighting & GI (matches LumiaStudio_Master.ini: SSGI -> StudioLight -> SSR)
    if (ContainsCaseInsensitive(techName, "LUMIA_SSGI_STUDIO"))     return 1;
    if (ContainsCaseInsensitive(techName, "LUMIA_STUDIOLIGHT"))     return 2;

    // 3: External AO / GI (must run before DoF blur and atmospheric fog)
    if (ContainsCaseInsensitive(techName, "MXAO") ||
        ContainsCaseInsensitive(techName, "PPFXSSDO") ||
        ContainsCaseInsensitive(techName, "RTGI") ||
        ContainsCaseInsensitive(techName, "SSAO") ||
        ContainsCaseInsensitive(techName, "HBAO") ||
        ContainsCaseInsensitive(techName, "ZN_GI") ||
        ContainsCaseInsensitive(techName, "ZN_SDIL") ||
        ContainsCaseInsensitive(techName, "PIRATE_DEPTH_GI") ||
        ContainsCaseInsensitive(techName, "UBER_RT") ||
        ContainsCaseInsensitive(techName, "NGLIGHTING") ||
        ContainsCaseInsensitive(techName, "MARTYSMODS_NEWGI") ||
        ContainsCaseInsensitive(techName, "MARTYSMODS_SPECGI") ||
        ContainsCaseInsensitive(techName, "MARTYSMODS_RELIGHT") ||
        (effectFile != nullptr && (
            ContainsCaseInsensitive(effectFile, "ZN_GI") ||
            ContainsCaseInsensitive(effectFile, "PIRATE_DEPTH_GI") ||
            ContainsCaseInsensitive(effectFile, "UBER_RT") ||
            ContainsCaseInsensitive(effectFile, "NGLIGHTING"))))    return 3;

    // 4-6: Lumia Volumetric Atmosphere, Stage & Particles (matches LumiaStudio_Master.ini)
    if (ContainsCaseInsensitive(techName, "LUMIA_GODRAYS"))         return 4;
    if (ContainsCaseInsensitive(techName, "LUMIA_STAGEDEPTH"))      return 5;
    if (ContainsCaseInsensitive(techName, "LUMIA_PARTICLES"))       return 6;

    // 7: External Anti-Aliasing (clean geometry edges before optical DoF)
    if (ContainsCaseInsensitive(techName, "FXAA") ||
        ContainsCaseInsensitive(techName, "SMAA") ||
        ContainsCaseInsensitive(techName, "CMAA") ||
        ContainsCaseInsensitive(techName, "ANTIALIAS") ||
        ContainsCaseInsensitive(techName, "HQAA") ||
        ContainsCaseInsensitive(techName, "DLAA") ||
        ContainsCaseInsensitive(techName, "TFAA") ||
        ContainsCaseInsensitive(techName, "NFAA") ||
        ContainsCaseInsensitive(techName, "BIAA") ||
        _stricmp(techName, "TAA") == 0 ||
        (effectFile != nullptr && (
            ContainsCaseInsensitive(effectFile, "SMAA") ||
            ContainsCaseInsensitive(effectFile, "FXAA") ||
            ContainsCaseInsensitive(effectFile, "HQAA") ||
            ContainsCaseInsensitive(effectFile, "DLAA") ||
            ContainsCaseInsensitive(effectFile, "BIAA") ||
            _stricmp(effectFile, "TAA.fx") == 0)))                  return 7;

    // 8: Optical DoF (Lumia OpticsDoF & External DoF run before grading/sharpen/grain)
    if (ContainsCaseInsensitive(techName, "LUMIA_OPTICSDOF") ||
        IsExternalDofTechnique(techName, effectFile))               return 8;

    // 9: Lumia ColorStudio (runs before external LUT/Sharpen/Finishing so Engine v2 Pre-Tonemap HDR stays intact)
    if (ContainsCaseInsensitive(techName, "LUMIA_COLORSTUDIO"))     return 9;

    // 100: Final 90-degree vertical viewport rotation (always last)
    if (ContainsCaseInsensitive(techName, "LUMIA_VERTICALPREVIEW")) return 100;

    // 50: External Bloom, LUT, Grading, Sharpen (original relative order preserved)
    return 50;
}

static std::wstring ComposerUtf8ToWide(const char *s)
{
    if (s == nullptr || s[0] == '\0')
        return {};
    const int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, nullptr, 0);
    if (n <= 1)
        return {};
    std::wstring w(static_cast<size_t>(n - 1), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s, -1, w.data(), n);
    return w;
}

static std::wstring NormalizeFullPathWide(const std::wstring &path)
{
    if (path.empty())
        return {};
    wchar_t buf[1024] = {};
    const DWORD len = GetFullPathNameW(path.c_str(), static_cast<DWORD>(sizeof(buf) / sizeof(buf[0])), buf, nullptr);
    if (len == 0u || len >= static_cast<DWORD>(sizeof(buf) / sizeof(buf[0])))
        return path;
    return std::wstring(buf, len);
}

static bool IsSafePresetIniPath(const char *path, bool requireExists = true)
{
    if (path == nullptr || path[0] == '\0')
        return false;
    // Reject UNC network paths (\\server\share or //server/share) so Present never blocks on network I/O
    if ((path[0] == '\\' && path[1] == '\\') || (path[0] == '/' && path[1] == '/'))
        return false;

    size_t len = 0u;
    while (path[len] != '\0')
    {
        const unsigned char c = static_cast<unsigned char>(path[len]);
        if (c < 0x20u || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
            return false;
        // Reject NTFS Alternate Data Streams & malformed colons: ':' is only valid as a drive-letter prefix (X:\ or X:/)
        if (c == ':')
        {
            const unsigned char d = static_cast<unsigned char>(path[0]);
            const bool isDriveColon = (len == 1u) &&
                ((d >= 'A' && d <= 'Z') || (d >= 'a' && d <= 'z')) &&
                (path[2] == '\\' || path[2] == '/');
            if (!isDriveColon)
                return false;
        }
        // Reject parent-directory traversal segments ("..\" or "../" or trailing "/..")
        if (c == '.' && path[len + 1u] == '.')
        {
            const bool startOk = (len == 0u || path[len - 1u] == '\\' || path[len - 1u] == '/');
            const char after = path[len + 2u];
            const bool endOk = (after == '\0' || after == '\\' || after == '/');
            if (startOk && endOk)
                return false;
        }
        ++len;
    }
    if (len < 5u || _stricmp(path + (len - 4u), ".ini") != 0)
        return false;

    wchar_t wPath[528] = {};
    if (MultiByteToWideChar(CP_UTF8, 0, path, -1, wPath, static_cast<int>(sizeof(wPath) / sizeof(wPath[0]))) <= 0)
        return false;
    const DWORD attrs = GetFileAttributesW(wPath);
    if (attrs != INVALID_FILE_ATTRIBUTES)
    {
        if ((attrs & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)) != 0u)
            return false;
        return true;
    }
    if (requireExists)
        return false;

    // Save As target (new file): verify parent folder exists and is a directory.
    // Note: Do NOT reject FILE_ATTRIBUTE_REPARSE_POINT on parentDir so Directory Junctions
    // and OneDrive-synced preset folders continue to work cleanly.
    wchar_t parentDir[528] = {};
    if (wcscpy_s(parentDir, wPath) != 0)
        return false;
    wchar_t *lastSlash = wcsrchr(parentDir, L'\\');
    wchar_t *lastFwd   = wcsrchr(parentDir, L'/');
    if (lastFwd > lastSlash)
        lastSlash = lastFwd;
    if (lastSlash != nullptr)
    {
        if (lastSlash == parentDir + 2 && parentDir[1] == L':')
            *(lastSlash + 1) = L'\0';
        else
            *lastSlash = L'\0';
        const DWORD dirAttrs = GetFileAttributesW(parentDir);
        if (dirAttrs == INVALID_FILE_ATTRIBUTES || (dirAttrs & FILE_ATTRIBUTE_DIRECTORY) == 0u)
            return false;
    }
    return true;
}

static void CollectPresetConfiguredEffects(effect_runtime *runtime, std::vector<std::string> &outEffects)
{
    outEffects.clear();
    if (runtime == nullptr)
        return;

    char presetPath[528] = {};
    size_t pathLen = sizeof(presetPath);
    runtime->get_current_preset_path(presetPath, &pathLen);
    presetPath[sizeof(presetPath) - 1] = '\0';
    if (presetPath[0] == '\0')
        return;

    FILE *fp = nullptr;
    wchar_t wPath[528] = {};
    if (MultiByteToWideChar(CP_UTF8, 0, presetPath, -1, wPath, static_cast<int>(sizeof(wPath) / sizeof(wPath[0]))) > 0)
    {
        _wfopen_s(&fp, wPath, L"rb");
    }
    if (fp == nullptr)
    {
        if (fopen_s(&fp, presetPath, "rb") != 0 || fp == nullptr)
            return;
    }

    char line[512] = {};
    while (std::fgets(line, static_cast<int>(sizeof(line)), fp) != nullptr)
    {
        // If a very long line (e.g. Techniques= or PreprocessorDefinitions=) was truncated, discard the remainder up to '\n'
        const size_t lineLen = std::strlen(line);
        if (lineLen > 0u && line[lineLen - 1u] != '\n')
        {
            int ch = 0;
            while ((ch = std::fgetc(fp)) != EOF && ch != '\n') {}
        }

        const char *p = line;
        while (*p == ' ' || *p == '\t' || *p == '\r' || *p == '\n')
            ++p;
        if (*p != '[')
            continue;

        const char *start = p + 1;
        const char *end = std::strchr(start, ']');
        if (end == nullptr || end <= start)
            continue;

        outEffects.emplace_back(start, static_cast<size_t>(end - start));
    }
    std::fclose(fp);
}

static bool IsEffectInPresetList(const char *effectFile, const std::vector<std::string> &list)
{
    if (effectFile == nullptr || effectFile[0] == '\0')
        return false;
    for (const std::string &item : list)
    {
        if (_stricmp(item.c_str(), effectFile) == 0)
            return true;
    }
    return false;
}

static void PublishComposerSnapshot(effect_runtime *runtime, uint32_t lastHandledCmdSeq, uint32_t lastCmdResult)
{
    if (g_compStatusView == nullptr || runtime == nullptr)
        return;

    // Clear only header + active entries area when copying
    std::memset(&g_compScratchSnap, 0, offsetof(HCompStatusV1, techniques));
    g_compScratchSnap.magic             = HCOMP_STAT_MAGIC;
    g_compScratchSnap.version           = HCOMP_STAT_VERSION;
    g_compScratchSnap.lastHandledCmdSeq = lastHandledCmdSeq;
    g_compScratchSnap.bridgeHeartbeat   = ++g_compHeartbeat;
    const bool fxOn = runtime->get_effects_state();
    g_compLastEffects = fxOn ? 1 : 0;
    g_compScratchSnap.effectsEnabled    = fxOn ? 1u : 0u;
    g_compScratchSnap.lastCmdResult     = lastCmdResult;

    char presetBuf[528] = {};
    size_t presetSize = sizeof(presetBuf);
    runtime->get_current_preset_path(presetBuf, &presetSize);
    presetBuf[sizeof(presetBuf) - 1] = '\0';
    std::memcpy(g_compScratchSnap.currentPresetPath, presetBuf, sizeof(g_compScratchSnap.currentPresetPath));

    uint32_t count = 0u;
    runtime->enumerate_techniques(nullptr, [&count](effect_runtime *rt, effect_technique tech) {
        if (count >= HCOMP_MAX_TECHS)
            return;

        HCompTechEntryV1 &entry = g_compScratchSnap.techniques[count];
        std::memset(&entry, 0, sizeof(HCompTechEntryV1));
        entry.enabled = rt->get_technique_state(tech) ? 1u : 0u;

        size_t nameLen = sizeof(entry.name);
        rt->get_technique_name(tech, entry.name, &nameLen);
        entry.name[sizeof(entry.name) - 1] = '\0';

        size_t fxLen = sizeof(entry.effectFile);
        rt->get_technique_effect_name(tech, entry.effectFile, &fxLen);
        entry.effectFile[sizeof(entry.effectFile) - 1] = '\0';

        entry.flags = ContainsCaseInsensitive(entry.name, "LUMIA_") ? 1u : 0u;
        ++count;
    });
    g_compScratchSnap.techniqueCount = count;

    const size_t copyBytes = offsetof(HCompStatusV1, techniques) + static_cast<size_t>(count) * sizeof(HCompTechEntryV1);

    // Seqlock write: odd -> payload -> even
    volatile uint32_t *seqPtr = reinterpret_cast<volatile uint32_t *>(&g_compStatusView->sequence);
    const uint32_t oddSeq = ++g_compWriteSeq | 1u;
    g_compWriteSeq = oddSeq;
    *seqPtr = oddSeq;
    MemoryBarrier();

    g_compScratchSnap.sequence = oddSeq;
    std::memcpy(g_compStatusView, &g_compScratchSnap, copyBytes);
    MemoryBarrier();

    const uint32_t evenSeq = ++g_compWriteSeq;
    *seqPtr = evenSeq;
}

static void UpdateComposerOnPresent(effect_runtime *runtime, uint32_t presentTick)
{
    if (runtime == nullptr)
        return;

    if ((g_compCmdView == nullptr || g_compStatusView == nullptr) && (presentTick % 30u) == 12u)
        TryOpenComposerSharedMemory();

    if (g_compCmdView == nullptr || g_compStatusView == nullptr)
        return;

    bool handledNewCmd = false;
    bool deferSnapshot = false;
    uint32_t cmdResult = 0u;

    if (g_compCmdView->magic == HCOMP_CMD_MAGIC &&
        g_compCmdView->version == HCOMP_CMD_VERSION &&
        g_compCmdView->capacity == HCOMP_CMD_QUEUE_CAP)
    {
        const volatile uint32_t *writeIdxPtr = reinterpret_cast<const volatile uint32_t *>(&g_compCmdView->writeIdx);
        const uint32_t writeIdx = *writeIdxPtr;
        std::atomic_thread_fence(std::memory_order_acquire);

        if (!g_compCmdQueueSynced)
        {
            g_compCmdQueueSynced = true;
            // On fresh bridge hot-reload mid-session, avoid replaying dozens of historical commands.
            // On normal startup (<= 4 initial commands like RequestRefresh), drain from 0.
            g_compCmdReadIdx = (writeIdx > 4u) ? writeIdx : 0u;
            g_compDirtySnap = true;
        }

        if (writeIdx - g_compCmdReadIdx > HCOMP_CMD_QUEUE_CAP)
            g_compCmdReadIdx = writeIdx - HCOMP_CMD_QUEUE_CAP;

        uint32_t drained = 0u;
        while (g_compCmdReadIdx != writeIdx && drained < HCOMP_CMD_QUEUE_CAP)
        {
            HCompCmdSlotV2 cmd = {};
            const uint32_t slotReadIdx = g_compCmdReadIdx;
            const uint32_t slotIdx = slotReadIdx & (HCOMP_CMD_QUEUE_CAP - 1u);
            std::memcpy(&cmd, &g_compCmdView->slots[slotIdx], sizeof(HCompCmdSlotV2));
            std::atomic_thread_fence(std::memory_order_acquire);
            const uint32_t postWriteIdx = *writeIdxPtr;
            if ((postWriteIdx - slotReadIdx) > HCOMP_CMD_QUEUE_CAP)
            {
                // Producer lapped the ring buffer during memcpy; skip torn slot and resync
                g_compCmdReadIdx = postWriteIdx - HCOMP_CMD_QUEUE_CAP;
                continue;
            }
            ++g_compCmdReadIdx;
            ++drained;

            if (cmd.cmdSeq == 0u || cmd.cmdSeq == g_compLastCmdSeq)
                continue;

            g_compLastCmdSeq = cmd.cmdSeq;
            handledNewCmd = true;
            cmd.textArg[sizeof(cmd.textArg) - 1] = '\0';
            cmd.effectFile[sizeof(cmd.effectFile) - 1] = '\0';

            uint32_t thisResult = 0u;
            bool stopDrainThisFrame = false;

            switch (cmd.cmdType)
            {
            case HCOMP_CMD_REFRESH:
                g_compDirtySnap = true;
                break;

            case HCOMP_CMD_SET_PRESET:
                if (IsSafePresetIniPath(cmd.textArg, true))
                {
                    ClearComposerOrderHistory();
                    CancelPendingUiBindBackup();
                    if ((cmd.arg0 & HCOMP_PRESET_FLAG_SAVE_FIRST) != 0)
                        runtime->save_current_preset();

                    char curPathUtf8[528] = {};
                    size_t curLen = sizeof(curPathUtf8);
                    runtime->get_current_preset_path(curPathUtf8, &curLen);
                    curPathUtf8[sizeof(curPathUtf8) - 1] = '\0';
                    const std::wstring wCurNorm = NormalizeFullPathWide(ComposerUtf8ToWide(curPathUtf8));
                    const std::wstring wDstNorm = NormalizeFullPathWide(ComposerUtf8ToWide(cmd.textArg));
                    const bool samePreset = !wCurNorm.empty() && !wDstNorm.empty() &&
                                            (_wcsicmp(wCurNorm.c_str(), wDstNorm.c_str()) == 0);

                    if ((cmd.arg0 & HCOMP_PRESET_FLAG_ENFORCE_LUMIA_ONLY) != 0)
                    {
                        g_compPendingEnforceLumia = true;
                        g_compEnforceLumiaMask    = static_cast<uint32_t>(cmd.arg1);
                        g_compEnforceDeadlineMs   = GetTickCount64() + 10000ULL;
                    }
                    else
                    {
                        g_compPendingEnforceLumia = false;
                        g_compEnforceLumiaMask    = 0u;
                        g_compEnforceDeadlineMs   = 0ULL;
                    }

                    if (samePreset)
                    {
                        // ReShade may skip OnComposerPresetChanged for an identical path — enforce immediately
                        if (g_compPendingEnforceLumia)
                            TryApplyPendingEnforceLumia(runtime);
                        g_compDirtySnap = true;
                    }
                    else
                    {
                        RequestPreUiReloadCooldown(18);
                        runtime->set_current_preset_path(cmd.textArg);
                        g_compPendingSnapDelay = 15;
                        deferSnapshot = true;
                        stopDrainThisFrame = true;
                    }
                }
                else
                {
                    thisResult = 1u;
                    g_compDirtySnap = true;
                }
                break;

            case HCOMP_CMD_SAVE_PRESET:
                if (cmd.textArg[0] == '\0')
                {
                    runtime->save_current_preset();
                    g_compDirtySnap = true;
                }
                else if (IsSafePresetIniPath(cmd.textArg, false))
                {
                    // Save As New Copy: preserve original creator preset byte-for-byte with atomic restore
                    char origPathUtf8[528] = {};
                    size_t origLen = sizeof(origPathUtf8);
                    runtime->get_current_preset_path(origPathUtf8, &origLen);
                    origPathUtf8[sizeof(origPathUtf8) - 1] = '\0';

                    const std::wstring wOrig = NormalizeFullPathWide(ComposerUtf8ToWide(origPathUtf8));
                    const std::wstring wNew  = NormalizeFullPathWide(ComposerUtf8ToWide(cmd.textArg));

                    if (wOrig.empty() || _wcsicmp(wOrig.c_str(), wNew.c_str()) == 0)
                    {
                        runtime->save_current_preset();
                        g_compDirtySnap = true;
                    }
                    else
                    {
                        // 1. Read original preset bytes into memory before saving; abort if file exists but backup fails
                        std::vector<uint8_t> origBytes;
                        const DWORD origAttrs = GetFileAttributesW(wOrig.c_str());
                        const bool origExists = (origAttrs != INVALID_FILE_ATTRIBUTES) && ((origAttrs & FILE_ATTRIBUTE_DIRECTORY) == 0u);
                        bool backupOk = !origExists;

                        if (origExists)
                        {
                            HANDLE hRead = CreateFileW(wOrig.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
                            if (hRead != INVALID_HANDLE_VALUE)
                            {
                                LARGE_INTEGER fsz = {};
                                if (GetFileSizeEx(hRead, &fsz) && fsz.QuadPart >= 0 && fsz.QuadPart <= 16LL * 1024LL * 1024LL)
                                {
                                    const size_t expected = static_cast<size_t>(fsz.QuadPart);
                                    origBytes.resize(expected);
                                    size_t offset = 0u;
                                    bool readFailed = false;
                                    while (offset < expected)
                                    {
                                        DWORD chunk = 0u;
                                        const DWORD want = static_cast<DWORD>(expected - offset);
                                        if (!ReadFile(hRead, origBytes.data() + offset, want, &chunk, nullptr) || chunk == 0u)
                                        {
                                            readFailed = true;
                                            break;
                                        }
                                        offset += chunk;
                                    }
                                    backupOk = !readFailed && (offset == expected);
                                }
                                CloseHandle(hRead);
                            }
                        }

                        if (!backupOk)
                        {
                            // Never clobber the original creator preset if we could not back it up safely
                            thisResult = 1u;
                            g_compDirtySnap = true;
                            break;
                        }

                        // 2. Save live ReShade state cleanly, copy to new target path, then atomically restore original file
                        runtime->save_current_preset();
                        const bool copied = CopyFileW(wOrig.c_str(), wNew.c_str(), FALSE) != 0;

                        bool restoredOk = true;
                        if (origExists)
                        {
                            restoredOk = false;
                            const std::wstring wTmp = wOrig + L".lumia.tmp";
                            HANDLE hWrite = CreateFileW(wTmp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
                            if (hWrite != INVALID_HANDLE_VALUE)
                            {
                                size_t offset = 0u;
                                bool writeFailed = false;
                                while (offset < origBytes.size())
                                {
                                    DWORD chunk = 0u;
                                    const DWORD want = static_cast<DWORD>(origBytes.size() - offset);
                                    if (!WriteFile(hWrite, origBytes.data() + offset, want, &chunk, nullptr) || chunk == 0u)
                                    {
                                        writeFailed = true;
                                        break;
                                    }
                                    offset += chunk;
                                }
                                const bool flushed = !writeFailed && (FlushFileBuffers(hWrite) != 0);
                                CloseHandle(hWrite);

                                if (flushed && offset == origBytes.size())
                                    restoredOk = MoveFileExW(wTmp.c_str(), wOrig.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH) != 0;
                                if (!restoredOk)
                                    DeleteFileW(wTmp.c_str());
                            }
                        }

                        if (!restoredOk)
                            thisResult = 1u;

                        if (copied)
                        {
                            // 3. Switch ReShade to the newly saved preset copy
                            ClearComposerOrderHistory();
                            CancelPendingUiBindBackup();
                            RequestPreUiReloadCooldown(18);
                            runtime->set_current_preset_path(cmd.textArg);
                            g_compPendingSnapDelay = 15;
                            deferSnapshot = true;
                            stopDrainThisFrame = true;
                        }
                        else
                        {
                            thisResult = 1u;
                            g_compDirtySnap = true;
                        }
                    }
                }
                else
                {
                    thisResult = 1u;
                    g_compDirtySnap = true;
                }
                break;

            case HCOMP_CMD_SET_TECH:
            {
                const bool hasFx = (cmd.effectFile[0] != '\0');
                effect_technique exactFxMatch  = { 0 };
                effect_technique nameFxMatch   = { 0 };
                effect_technique exactIdxMatch = { 0 };
                effect_technique nameOnlyMatch = { 0 };
                int32_t idx = 0;

                runtime->enumerate_techniques(nullptr, [&](effect_runtime *rt, effect_technique tech) {
                    char nm[64] = {};
                    size_t nl = sizeof(nm);
                    rt->get_technique_name(tech, nm, &nl);
                    nm[sizeof(nm) - 1] = '\0';

                    char fx[64] = {};
                    size_t fl = sizeof(fx);
                    rt->get_technique_effect_name(tech, fx, &fl);
                    fx[sizeof(fx) - 1] = '\0';

                    const bool nameOk = (cmd.textArg[0] == '\0') || (std::strcmp(nm, cmd.textArg) == 0);
                    const bool fxOk   = !hasFx || (_stricmp(fx, cmd.effectFile) == 0);

                    if (idx == cmd.arg0 && nameOk && fxOk && exactFxMatch.handle == 0)
                        exactFxMatch = tech;
                    else if (hasFx && nameOk && fxOk && nameFxMatch.handle == 0)
                        nameFxMatch = tech;
                    else if (idx == cmd.arg0 && nameOk && exactIdxMatch.handle == 0)
                        exactIdxMatch = tech;
                    else if (!hasFx && cmd.textArg[0] != '\0' && std::strcmp(nm, cmd.textArg) == 0 && nameOnlyMatch.handle == 0)
                        nameOnlyMatch = tech;
                    ++idx;
                });

                effect_technique target = exactFxMatch;
                if (target.handle == 0) target = nameFxMatch;
                if (target.handle == 0 && !hasFx) target = exactIdxMatch;
                if (target.handle == 0 && !hasFx) target = nameOnlyMatch;

                if (target.handle != 0)
                    runtime->set_technique_state(target, cmd.arg1 != 0);
                else
                    thisResult = 1u;
                g_compDirtySnap = true;
                break;
            }

            case HCOMP_CMD_MOVE_TECH:
            {
                static effect_technique list[HCOMP_MAX_TECHS] = {};
                uint32_t count = 0u;
                runtime->enumerate_techniques(nullptr, [&](effect_runtime *, effect_technique tech) {
                    if (count < HCOMP_MAX_TECHS)
                        list[count++] = tech;
                });
                const int32_t fromIdx = cmd.arg0;
                const int32_t toIdx   = fromIdx + (cmd.arg1 < 0 ? -1 : 1);
                if (fromIdx >= 0 && fromIdx < static_cast<int32_t>(count) &&
                    toIdx >= 0 && toIdx < static_cast<int32_t>(count))
                {
                    PushComposerUndoFromRuntime(runtime);
                    const effect_technique tmp = list[fromIdx];
                    list[fromIdx] = list[toIdx];
                    list[toIdx]   = tmp;
                    runtime->reorder_techniques(count, list);
                }
                else
                {
                    thisResult = 1u;
                }
                g_compDirtySnap = true;
                break;
            }

            case HCOMP_CMD_AUTOSORT:
            {
                std::vector<std::string> presetEffects;
                CollectPresetConfiguredEffects(runtime, presetEffects);

                struct SortItem { effect_technique tech; int rank; uint32_t origIdx; };
                static SortItem items[HCOMP_MAX_TECHS] = {};
                uint32_t count = 0u;
                runtime->enumerate_techniques(nullptr, [&](effect_runtime *rt, effect_technique tech) {
                    if (count >= HCOMP_MAX_TECHS) return;
                    char nm[64] = {};
                    size_t nl = sizeof(nm);
                    rt->get_technique_name(tech, nm, &nl);
                    nm[sizeof(nm) - 1] = '\0';

                    char fx[64] = {};
                    size_t fl = sizeof(fx);
                    rt->get_technique_effect_name(tech, fx, &fl);
                    fx[sizeof(fx) - 1] = '\0';

                    const bool isActive = rt->get_technique_state(tech);
                    const bool isLumia  = ContainsCaseInsensitive(nm, "LUMIA_");
                    bool inPreset = isActive || isLumia;
                    if (!inPreset && !presetEffects.empty())
                        inPreset = IsEffectInPresetList(fx, presetEffects);

                    items[count].tech    = tech;
                    if (isActive)
                        items[count].rank = ComputeLumiaSortRank(nm, fx);          // Tier 1: Active (-10..100)
                    else if (inPreset)
                        items[count].rank = 200 + ComputeLumiaSortRank(nm, fx);    // Tier 2: Inactive preset/Lumia (190..300)
                    else
                        items[count].rank = 400;                                   // Tier 3: Unused external (original order)
                    items[count].origIdx = count;
                    ++count;
                });

                // Stable insertion sort by rank
                for (uint32_t i = 1u; i < count; ++i)
                {
                    SortItem key = items[i];
                    uint32_t j = i;
                    while (j > 0u && items[j - 1u].rank > key.rank)
                    {
                        items[j] = items[j - 1u];
                        --j;
                    }
                    items[j] = key;
                }

                static effect_technique ordered[HCOMP_MAX_TECHS] = {};
                for (uint32_t i = 0u; i < count; ++i)
                    ordered[i] = items[i].tech;
                if (count > 0u)
                {
                    PushComposerUndoFromRuntime(runtime);
                    runtime->reorder_techniques(count, ordered);
                }
                g_compDirtySnap = true;
                break;
            }

            case HCOMP_CMD_SET_EFFECTS:
                runtime->set_effects_state(cmd.arg0 != 0);
                g_compDirtySnap = true;
                break;

            case HCOMP_CMD_RELOAD_ALL:
                ClearComposerOrderHistory();
                CancelPendingUiBindBackup();
                TriggerCleanFullEffectReload(runtime);
                g_compPendingSnapDelay = 30;
                deferSnapshot = true;
                stopDrainThisFrame = true;
                break;

            case HCOMP_CMD_REORDER_TECH:
            {
                static effect_technique list[HCOMP_MAX_TECHS] = {};
                uint32_t count = 0u;
                runtime->enumerate_techniques(nullptr, [&](effect_runtime *, effect_technique tech) {
                    if (count < HCOMP_MAX_TECHS)
                        list[count++] = tech;
                });
                const int32_t n = static_cast<int32_t>(count);
                const int32_t fromIdx = cmd.arg0;
                int32_t toIdx = cmd.arg1;
                if (toIdx < 0) toIdx = 0;
                if (toIdx >= n) toIdx = n - 1;

                if (n > 1 && fromIdx >= 0 && fromIdx < n && fromIdx != toIdx)
                {
                    PushComposerUndoFromRuntime(runtime);
                    const effect_technique moved = list[fromIdx];
                    if (fromIdx < toIdx)
                    {
                        for (int32_t k = fromIdx; k < toIdx; ++k)
                            list[k] = list[k + 1];
                    }
                    else
                    {
                        for (int32_t k = fromIdx; k > toIdx; --k)
                            list[k] = list[k - 1];
                    }
                    list[toIdx] = moved;
                    runtime->reorder_techniques(count, list);
                }
                else if (fromIdx < 0 || fromIdx >= n)
                {
                    thisResult = 1u;
                }
                g_compDirtySnap = true;
                break;
            }

            case HCOMP_CMD_UNDO_ORDER:
            {
                if (!g_compUndoStack.empty())
                {
                    static HCompOrderSnap s_cur;
                    CaptureComposerOrder(runtime, s_cur);

                    static HCompOrderSnap s_prev;
                    s_prev = g_compUndoStack.back();
                    g_compUndoStack.pop_back();
                    if (s_prev.count > 0u && s_prev.count == s_cur.count)
                    {
                        PushComposerSnap(g_compRedoStack, s_cur);
                        runtime->reorder_techniques(s_prev.count, s_prev.list);
                    }
                    else
                    {
                        ClearComposerOrderHistory();
                        thisResult = 1u;
                    }
                }
                else
                {
                    thisResult = 1u;
                }
                g_compDirtySnap = true;
                break;
            }

            case HCOMP_CMD_REDO_ORDER:
            {
                if (!g_compRedoStack.empty())
                {
                    static HCompOrderSnap s_cur;
                    CaptureComposerOrder(runtime, s_cur);

                    static HCompOrderSnap s_next;
                    s_next = g_compRedoStack.back();
                    g_compRedoStack.pop_back();
                    if (s_next.count > 0u && s_next.count == s_cur.count)
                    {
                        PushComposerSnap(g_compUndoStack, s_cur);
                        runtime->reorder_techniques(s_next.count, s_next.list);
                    }
                    else
                    {
                        ClearComposerOrderHistory();
                        thisResult = 1u;
                    }
                }
                else
                {
                    thisResult = 1u;
                }
                g_compDirtySnap = true;
                break;
            }

            default:
                thisResult = 1u;
                g_compDirtySnap = true;
                break;
            }

            if (thisResult != 0u)
                g_compPendingCmdResult = thisResult;
            g_hasScannedConflicts = false;

            if (stopDrainThisFrame)
                break;
        }
    }

    // Timeout guard for pending All-in-One Lumia enforcement if reload never fired
    if (g_compPendingEnforceLumia && GetTickCount64() >= g_compEnforceDeadlineMs)
    {
        TryApplyPendingEnforceLumia(runtime);
        g_compPendingEnforceLumia = false;
        g_compEnforceLumiaMask    = 0u;
        g_compEnforceDeadlineMs   = 0ULL;
    }

    if (g_compPendingSnapDelay > 0)
    {
        if (--g_compPendingSnapDelay == 0)
            g_compDirtySnap = true;
    }

    // Keep global FX ON/OFF synced when user toggles via ReShade hotkey
    if (!g_compDirtySnap && (presentTick % 10u) == 4u)
    {
        const int curFx = runtime->get_effects_state() ? 1 : 0;
        if (g_compLastEffects != curFx)
            g_compDirtySnap = true;
    }

    if ((g_compDirtySnap || (handledNewCmd && !deferSnapshot)) && g_compPendingSnapDelay == 0)
    {
        g_compDirtySnap = false;
        const uint32_t publishResult = (g_compPendingCmdResult != 0u) ? g_compPendingCmdResult : cmdResult;
        g_compPendingCmdResult = 0u;
        PublishComposerSnapshot(runtime, g_compLastCmdSeq, publishResult);
    }
}
