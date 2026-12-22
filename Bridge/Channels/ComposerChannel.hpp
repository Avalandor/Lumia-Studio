#pragma once

#include <string>

// ============================================================================
//  CHANNEL 10: ON-DEMAND RESHADE PRESET COMPOSER CONTROL CHANNEL
//  Zero per-frame overhead when idle — only enumerates or mutates ReShade
//  presets & techniques when the user issues a command or requests a refresh.
// ============================================================================

static constexpr uint32_t HCOMP_CMD_MAGIC    = 0x48434D31u; // 'HCM1'
static constexpr uint32_t HCOMP_CMD_VERSION  = 1u;
static constexpr uint32_t HCOMP_STAT_MAGIC   = 0x48435331u; // 'HCS1'
static constexpr uint32_t HCOMP_STAT_VERSION = 2u;
static constexpr uint32_t HCOMP_MAX_TECHS    = 1024u;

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
struct HCompCmdV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t cmdSeq;
    uint32_t cmdType;
    int32_t  arg0;
    int32_t  arg1;
    uint32_t pad0;
    char     textArg[528];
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

static_assert(sizeof(HCompCmdV1) == 560, "HCompCmdV1 size mismatch");
static_assert(sizeof(HCompTechEntryV1) == 136, "HCompTechEntryV1 size mismatch");
static_assert(sizeof(HCompStatusV1) == 139824, "HCompStatusV1 size mismatch");

static HANDLE          g_compCmdHandle    = nullptr;
static HCompCmdV1     *g_compCmdView      = nullptr;
static HANDLE          g_compStatusHandle = nullptr;
static HCompStatusV1  *g_compStatusView   = nullptr;
static uint32_t        g_compLastCmdSeq   = 0u;
static uint32_t        g_compHeartbeat    = 0u;
static uint32_t        g_compWriteSeq     = 0u;
static bool            g_compDirtySnap    = true;
static int             g_compLastEffects  = -1;
static int             g_compEnforceLumiaFrames = 0;
static HCompStatusV1   g_compScratchSnap  = {};

struct HCompOrderSnap
{
    uint32_t         count = 0u;
    effect_technique list[HCOMP_MAX_TECHS] = {};
};

static std::vector<HCompOrderSnap> g_compUndoStack;
static std::vector<HCompOrderSnap> g_compRedoStack;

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

static void PushComposerSnap(std::vector<HCompOrderSnap> &stack, const HCompOrderSnap &snap)
{
    if (stack.size() >= HCOMP_HISTORY_MAX)
        stack.erase(stack.begin());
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
        MakePidMapName(mapName, L"Local\\LumiaComposerCmd_v1");
        g_compCmdHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
        if (g_compCmdHandle != nullptr)
        {
            g_compCmdView = static_cast<HCompCmdV1 *>(
                MapViewOfFile(g_compCmdHandle, FILE_MAP_READ, 0, 0, sizeof(HCompCmdV1)));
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
    g_compLastCmdSeq = 0u;
    g_compDirtySnap  = true;
    g_compEnforceLumiaFrames = 0;
    ClearComposerOrderHistory();
}

static int ComputeLumiaSortRank(const char *techName);

static bool EnforceLumiaOnlyPipeline(effect_runtime *runtime)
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

        const bool isLumia  = ContainsCaseInsensitive(nm, "LUMIA_");
        const bool isActive = rt->get_technique_state(tech);
        if (isLumia && !isActive)
        {
            rt->set_technique_state(tech, true);
            mutated = true;
        }
        else if (!isLumia && isActive)
        {
            rt->set_technique_state(tech, false);
            mutated = true;
        }

        items[count].tech = tech;
        items[count].rank = isLumia ? ComputeLumiaSortRank(nm) : 300;
        ++count;
    });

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

static void OnComposerReloadedEffects()
{
    ClearComposerOrderHistory();
    g_compDirtySnap = true;
}

static int ComputeLumiaSortRank(const char *techName)
{
    // 0: Pre-pass optical flow / normal analysis (must read clean raw game frame)
    if (ContainsCaseInsensitive(techName, "LAUNCHPAD"))             return 0;

    // 1-2: Lumia 3D Lighting & GI (Engine v2.0 G-Buffer + Linear HDR)
    if (ContainsCaseInsensitive(techName, "LUMIA_STUDIOLIGHT"))     return 1;
    if (ContainsCaseInsensitive(techName, "LUMIA_SSGI_STUDIO"))     return 2;

    // 3: External AO / GI (must run before DoF blur and atmospheric fog)
    if (ContainsCaseInsensitive(techName, "MXAO") ||
        ContainsCaseInsensitive(techName, "PPFXSSDO") ||
        ContainsCaseInsensitive(techName, "RTGI") ||
        ContainsCaseInsensitive(techName, "SSAO") ||
        ContainsCaseInsensitive(techName, "HBAO"))                  return 3;

    // 4-6: Lumia Stage & Volumetric Atmosphere
    if (ContainsCaseInsensitive(techName, "LUMIA_STAGEDEPTH"))      return 4;
    if (ContainsCaseInsensitive(techName, "LUMIA_GODRAYS"))         return 5;
    if (ContainsCaseInsensitive(techName, "LUMIA_PARTICLES"))       return 6;

    // 7: External Anti-Aliasing (clean geometry edges before optical DoF)
    if (ContainsCaseInsensitive(techName, "FXAA") ||
        ContainsCaseInsensitive(techName, "SMAA") ||
        ContainsCaseInsensitive(techName, "CMAA") ||
        ContainsCaseInsensitive(techName, "ANTIALIAS"))             return 7;

    // 8-9: Lumia Optics DoF & Optional ColorStudio
    if (ContainsCaseInsensitive(techName, "LUMIA_OPTICSDOF"))       return 8;
    if (ContainsCaseInsensitive(techName, "LUMIA_COLORSTUDIO"))     return 9;

    // 100: Final 90-degree vertical viewport rotation (always last)
    if (ContainsCaseInsensitive(techName, "LUMIA_VERTICALPREVIEW")) return 100;

    // 50: External Bloom, LUT, Grading, Sharpen (original relative order preserved!)
    return 50;
}

static bool IsSafePresetIniPath(const char *path)
{
    if (path == nullptr || path[0] == '\0')
        return false;
    size_t len = 0u;
    while (path[len] != '\0')
    {
        const unsigned char c = static_cast<unsigned char>(path[len]);
        if (c < 0x20u)
            return false;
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
    if (len < 5u)
        return false;
    return _stricmp(path + (len - 4u), ".ini") == 0;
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

    std::memset(&g_compScratchSnap, 0, sizeof(HCompStatusV1));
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

    // Seqlock write: odd -> payload -> even
    volatile uint32_t *seqPtr = reinterpret_cast<volatile uint32_t *>(&g_compStatusView->sequence);
    const uint32_t oddSeq = ++g_compWriteSeq | 1u;
    g_compWriteSeq = oddSeq;
    *seqPtr = oddSeq;
    MemoryBarrier();

    g_compScratchSnap.sequence = oddSeq;
    std::memcpy(g_compStatusView, &g_compScratchSnap, sizeof(HCompStatusV1));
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

    HCompCmdV1 cmd = {};
    bool hasValidCmd = TryReadSeqlock(g_compCmdView, cmd) &&
                       cmd.magic == HCOMP_CMD_MAGIC &&
                       cmd.version == HCOMP_CMD_VERSION;

    bool handledNewCmd = false;
    uint32_t cmdResult = 0u;

    if (hasValidCmd && cmd.cmdSeq != 0u && cmd.cmdSeq != g_compLastCmdSeq)
    {
        g_compLastCmdSeq = cmd.cmdSeq;
        handledNewCmd = true;
        cmd.textArg[sizeof(cmd.textArg) - 1] = '\0';

        switch (cmd.cmdType)
        {
        case HCOMP_CMD_REFRESH:
            break;

        case HCOMP_CMD_SET_PRESET:
            if (IsSafePresetIniPath(cmd.textArg))
            {
                ClearComposerOrderHistory();
                CancelPendingUiBindBackup();
                if ((cmd.arg0 & HCOMP_PRESET_FLAG_SAVE_FIRST) != 0)
                    runtime->save_current_preset();
                runtime->set_current_preset_path(cmd.textArg);
                if ((cmd.arg0 & HCOMP_PRESET_FLAG_ENFORCE_LUMIA_ONLY) != 0)
                {
                    EnforceLumiaOnlyPipeline(runtime);
                    g_compEnforceLumiaFrames = 10;
                }
                else
                {
                    g_compEnforceLumiaFrames = 0;
                }
            }
            else
                cmdResult = 1u;
            break;

        case HCOMP_CMD_SAVE_PRESET:
            runtime->save_current_preset();
            break;

        case HCOMP_CMD_SET_TECH:
        {
            effect_technique exactTarget    = { 0 };
            effect_technique fallbackTarget = { 0 };
            int32_t idx = 0;
            runtime->enumerate_techniques(nullptr, [&](effect_runtime *rt, effect_technique tech) {
                char nm[64] = {};
                size_t nl = sizeof(nm);
                rt->get_technique_name(tech, nm, &nl);
                nm[sizeof(nm) - 1] = '\0';

                const bool nameMatches = (cmd.textArg[0] == '\0') || (std::strcmp(nm, cmd.textArg) == 0);
                if (idx == cmd.arg0 && nameMatches)
                {
                    exactTarget = tech;
                }
                else if (fallbackTarget.handle == 0 && cmd.textArg[0] != '\0' && std::strcmp(nm, cmd.textArg) == 0)
                {
                    fallbackTarget = tech;
                }
                ++idx;
            });
            effect_technique target = (exactTarget.handle != 0) ? exactTarget : fallbackTarget;
            if (target.handle != 0)
                runtime->set_technique_state(target, cmd.arg1 != 0);
            else
                cmdResult = 1u;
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
                cmdResult = 1u;
            }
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

                const bool isActive = rt->get_technique_state(tech);
                const bool isLumia  = ContainsCaseInsensitive(nm, "LUMIA_");
                bool inPreset = isActive || isLumia;
                if (!inPreset && !presetEffects.empty())
                {
                    char fx[64] = {};
                    size_t fl = sizeof(fx);
                    rt->get_technique_effect_name(tech, fx, &fl);
                    fx[sizeof(fx) - 1] = '\0';
                    inPreset = IsEffectInPresetList(fx, presetEffects);
                }

                items[count].tech    = tech;
                if (isActive)
                    items[count].rank = ComputeLumiaSortRank(nm);          // Tier 1: Active shaders (0..100)
                else if (inPreset)
                    items[count].rank = 110 + ComputeLumiaSortRank(nm);    // Tier 2: Inactive preset/Lumia shaders (110..210)
                else
                    items[count].rank = 300;                               // Tier 3: Unused external shaders (original order)
                items[count].origIdx = count;
                ++count;
            });

            // Stable insertion sort by rank
            for (uint32_t i = 1; i < count; ++i)
            {
                SortItem key = items[i];
                uint32_t j = i;
                while (j > 0 && items[j - 1].rank > key.rank)
                {
                    items[j] = items[j - 1];
                    --j;
                }
                items[j] = key;
            }

            static effect_technique ordered[HCOMP_MAX_TECHS] = {};
            for (uint32_t i = 0; i < count; ++i)
                ordered[i] = items[i].tech;
            if (count > 0u)
            {
                PushComposerUndoFromRuntime(runtime);
                runtime->reorder_techniques(count, ordered);
            }
            break;
        }

        case HCOMP_CMD_SET_EFFECTS:
            runtime->set_effects_state(cmd.arg0 != 0);
            break;

        case HCOMP_CMD_RELOAD_ALL:
        {
            ClearComposerOrderHistory();
            CancelPendingUiBindBackup();
            char curVal[16] = {};
            size_t curSize = sizeof(curVal);
            const bool hasVal = runtime->get_preprocessor_definition("LUMIA_RELOAD", curVal, &curSize);
            const char *nextVal = (hasVal && curVal[0] == '1') ? "2" : "1";
            runtime->set_preprocessor_definition("LUMIA_RELOAD", nextVal);
            break;
        }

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
                cmdResult = 1u;
            }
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
                    cmdResult = 1u;
                }
            }
            else
            {
                cmdResult = 1u;
            }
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
                    cmdResult = 1u;
                }
            }
            else
            {
                cmdResult = 1u;
            }
            break;
        }

        default:
            cmdResult = 1u;
            break;
        }

        g_compDirtySnap = true;
        g_hasScannedConflicts = false; // Immediately re-scan conflict flags too
    }

    if (g_compEnforceLumiaFrames > 0)
    {
        --g_compEnforceLumiaFrames;
        if (EnforceLumiaOnlyPipeline(runtime))
            g_compDirtySnap = true;
    }

    // Keep global FX ON/OFF synced when user toggles via ReShade hotkey (e.g. Shift+F3)
    if (!g_compDirtySnap && (presentTick % 10u) == 4u)
    {
        const int curFx = runtime->get_effects_state() ? 1 : 0;
        if (g_compLastEffects != curFx)
            g_compDirtySnap = true;
    }

    if (handledNewCmd || g_compDirtySnap)
    {
        g_compDirtySnap = false;
        PublishComposerSnapshot(runtime, g_compLastCmdSeq, cmdResult);
    }
}
