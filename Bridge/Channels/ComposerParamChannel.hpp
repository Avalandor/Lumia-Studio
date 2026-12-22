#pragma once

// ============================================================================
//  CHANNEL 10B: ON-DEMAND EXTERNAL SHADER PARAMETER INSPECTOR
//  Zero per-frame overhead when idle — enumerates & mutates uniform variables
//  for a single selected .fx file on demand, and supports 1-click ReShade
//  Performance Mode toggle.
// ============================================================================

static constexpr uint32_t HCOMP_PCMD_MAGIC   = 0x48435031u; // 'HCP1'
static constexpr uint32_t HCOMP_PCMD_VERSION = 1u;
static constexpr uint32_t HCOMP_PDAT_MAGIC   = 0x48435053u; // 'HCPS'
static constexpr uint32_t HCOMP_PDAT_VERSION = 1u;
static constexpr uint32_t HCOMP_MAX_PARAMS   = 64u;

static constexpr uint32_t HCOMP_PCMD_INSPECT_EFFECT  = 1u;
static constexpr uint32_t HCOMP_PCMD_SET_UNIFORM     = 2u;
static constexpr uint32_t HCOMP_PCMD_RESET_UNIFORM   = 3u;
static constexpr uint32_t HCOMP_PCMD_RESET_ALL       = 4u;
static constexpr uint32_t HCOMP_PCMD_SET_PERF_MODE   = 5u;

#pragma pack(push, 4)
struct HCompParamCmdV1
{
    uint32_t magic;
    uint32_t version;
    uint32_t sequence;
    uint32_t cmdSeq;
    uint32_t cmdType;
    uint32_t valueType; // 0=bool, 1=float, 2=int, 3=uint
    uint32_t rows;      // 1..4
    int32_t  arg0;
    float    fVal[4];
    int32_t  iVal[4];
    char     effectFile[64];
    char     varName[64];
};

struct HCompParamEntryV1
{
    uint32_t baseType; // 0=bool, 1=float, 2=int, 3=uint
    uint32_t rows;     // 1..4
    uint32_t uiType;   // 0=slider, 1=drag, 2=combo, 3=color, 4=checkbox, 5=input
    uint32_t flags;    // bit 0 = hasMin, bit 1 = hasMax, bit 2 = hasStep
    float    minVal;
    float    maxVal;
    float    stepVal;
    uint32_t pad0;
    float    fVal[4];
    int32_t  iVal[4];
    char     varName[64];
    char     label[64];
    char     category[48];
    char     tooltip[128];
    char     items[192]; // ui_items delimited by '|'
};

struct HCompParamSnapshotV1
{
    uint32_t          magic;
    uint32_t          version;
    uint32_t          sequence;
    uint32_t          lastHandledCmdSeq;
    uint32_t          paramCount;
    uint32_t          performanceMode;
    uint32_t          totalUniformsFound;
    uint32_t          lastCmdResult;
    char              effectFile[64];
    HCompParamEntryV1 entries[HCOMP_MAX_PARAMS];
};
#pragma pack(pop)

static_assert(sizeof(HCompParamCmdV1) == 192, "HCompParamCmdV1 size mismatch");
static_assert(sizeof(HCompParamEntryV1) == 560, "HCompParamEntryV1 size mismatch");
static_assert(sizeof(HCompParamSnapshotV1) == 35936, "HCompParamSnapshotV1 size mismatch");

static HANDLE                g_compParamCmdHandle  = nullptr;
static HCompParamCmdV1      *g_compParamCmdView    = nullptr;
static HANDLE                g_compParamDatHandle  = nullptr;
static HCompParamSnapshotV1 *g_compParamDatView    = nullptr;
static uint32_t              g_compParamLastCmdSeq = 0u;
static uint32_t              g_compParamWriteSeq   = 0u;
static bool                  g_compParamDirtySnap  = false;
static char                  g_compInspectedEffect[64] = {};
static HCompParamSnapshotV1  g_compParamScratch    = {};

static constexpr uint32_t HCOMP_UIBIND_MAX_SAVED = 128u;

struct UiBindSavedUniform
{
    uint32_t baseType; // 0=bool, 1=float, 2=int, 3=uint
    uint32_t rows;     // 1..4
    float    fVal[4];
    int32_t  iVal[4];
    char     varName[64];
};

struct UiBindEffectBackup
{
    bool     active            = false;
    bool     sawUnloaded       = false;
    bool     restoredOnce      = false;
    int32_t  elapsedFrames     = 0;
    int32_t  settleFrames      = 0;
    uint32_t prevUniformCount  = 0u;
    uint64_t prevTriggerHandle = 0u;
    uint32_t savedCount        = 0u;
    char     effectFile[64]    = {};
    char     triggerVar[64]    = {};
    UiBindSavedUniform saved[HCOMP_UIBIND_MAX_SAVED] = {};
};
static UiBindEffectBackup    g_uiBindBackup        = {};

static void CancelPendingUiBindBackup()
{
    g_uiBindBackup.active       = false;
    g_uiBindBackup.sawUnloaded  = false;
    g_uiBindBackup.restoredOnce = false;
    g_uiBindBackup.savedCount   = 0u;
}

static void TryOpenComposerParamSharedMemory()
{
    if (g_compParamCmdView == nullptr)
    {
        wchar_t mapName[96] = {};
        MakePidMapName(mapName, L"Local\\LumiaComposerParamCmd_v1");
        g_compParamCmdHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
        if (g_compParamCmdHandle != nullptr)
        {
            g_compParamCmdView = static_cast<HCompParamCmdV1 *>(
                MapViewOfFile(g_compParamCmdHandle, FILE_MAP_READ, 0, 0, sizeof(HCompParamCmdV1)));
            if (g_compParamCmdView == nullptr)
            {
                CloseHandle(g_compParamCmdHandle);
                g_compParamCmdHandle = nullptr;
            }
        }
    }

    if (g_compParamDatView == nullptr)
    {
        wchar_t mapName[96] = {};
        MakePidMapName(mapName, L"Local\\LumiaComposerParamData_v1");
        g_compParamDatHandle = OpenFileMappingW(FILE_MAP_WRITE, FALSE, mapName);
        if (g_compParamDatHandle != nullptr)
        {
            g_compParamDatView = static_cast<HCompParamSnapshotV1 *>(
                MapViewOfFile(g_compParamDatHandle, FILE_MAP_WRITE, 0, 0, sizeof(HCompParamSnapshotV1)));
            if (g_compParamDatView == nullptr)
            {
                CloseHandle(g_compParamDatHandle);
                g_compParamDatHandle = nullptr;
            }
        }
    }
}

static void CloseComposerParamSharedMemory()
{
    if (g_compParamCmdView != nullptr)
    {
        UnmapViewOfFile(g_compParamCmdView);
        g_compParamCmdView = nullptr;
    }
    if (g_compParamCmdHandle != nullptr)
    {
        CloseHandle(g_compParamCmdHandle);
        g_compParamCmdHandle = nullptr;
    }
    if (g_compParamDatView != nullptr)
    {
        UnmapViewOfFile(g_compParamDatView);
        g_compParamDatView = nullptr;
    }
    if (g_compParamDatHandle != nullptr)
    {
        CloseHandle(g_compParamDatHandle);
        g_compParamDatHandle = nullptr;
    }
    g_compParamLastCmdSeq = 0u;
    g_compParamDirtySnap  = false;
    g_compInspectedEffect[0] = '\0';
    CancelPendingUiBindBackup();
}

static void UpsertUiBindSavedUniform(
    const char *varName, uint32_t baseType, uint32_t rows,
    const float fVal[4], const int32_t iVal[4])
{
    if (varName == nullptr || varName[0] == '\0')
        return;

    for (uint32_t i = 0u; i < g_uiBindBackup.savedCount; ++i)
    {
        if (std::strcmp(g_uiBindBackup.saved[i].varName, varName) == 0)
        {
            g_uiBindBackup.saved[i].baseType = baseType;
            g_uiBindBackup.saved[i].rows     = rows;
            std::memcpy(g_uiBindBackup.saved[i].fVal, fVal, sizeof(float) * 4u);
            std::memcpy(g_uiBindBackup.saved[i].iVal, iVal, sizeof(int32_t) * 4u);
            return;
        }
    }

    if (g_uiBindBackup.savedCount < HCOMP_UIBIND_MAX_SAVED)
    {
        UiBindSavedUniform &dst = g_uiBindBackup.saved[g_uiBindBackup.savedCount++];
        dst.baseType = baseType;
        dst.rows     = rows;
        std::memcpy(dst.fVal, fVal, sizeof(float) * 4u);
        std::memcpy(dst.iVal, iVal, sizeof(int32_t) * 4u);
        strncpy_s(dst.varName, sizeof(dst.varName), varName, _TRUNCATE);
    }
}

static void RemoveUiBindSavedUniform(const char *varName)
{
    if (varName == nullptr || varName[0] == '\0')
        return;

    for (uint32_t i = 0u; i < g_uiBindBackup.savedCount; ++i)
    {
        if (std::strcmp(g_uiBindBackup.saved[i].varName, varName) == 0)
        {
            g_uiBindBackup.saved[i] = g_uiBindBackup.saved[g_uiBindBackup.savedCount - 1u];
            --g_uiBindBackup.savedCount;
            return;
        }
    }
}

static uint32_t CountAndCaptureUiBindUniforms(effect_runtime *runtime, const char *effectFile, bool captureValues)
{
    if (runtime == nullptr || effectFile == nullptr || effectFile[0] == '\0')
        return 0u;

    uint32_t liveCount = 0u;
    runtime->enumerate_uniform_variables(effectFile, [&](effect_runtime *rt, effect_uniform_variable var) {
        bool isHidden = false;
        if (rt->get_annotation_bool_from_uniform_variable(var, "hidden", &isHidden, 1) && isHidden)
            return;

        char srcBuf[32] = {};
        size_t srcLen = sizeof(srcBuf);
        if (rt->get_annotation_string_from_uniform_variable(var, "source", srcBuf, &srcLen) && srcBuf[0] != '\0')
            return;

        format baseFmt = format::unknown;
        uint32_t rows = 1u, cols = 1u, arrLen = 0u;
        rt->get_uniform_variable_type(var, &baseFmt, &rows, &cols, &arrLen);
        if (cols > 1u || rows == 0u || rows > 4u || arrLen > 0u)
            return;

        uint32_t baseType = 1u;
        if (baseFmt == format::r32_typeless)      baseType = 0u;
        else if (baseFmt == format::r32_float)    baseType = 1u;
        else if (baseFmt == format::r32_sint)     baseType = 2u;
        else if (baseFmt == format::r32_uint)     baseType = 3u;
        else return;

        ++liveCount;
        if (!captureValues)
            return;

        char nm[64] = {};
        size_t nl = sizeof(nm);
        rt->get_uniform_variable_name(var, nm, &nl);
        nm[sizeof(nm) - 1] = '\0';
        if (nm[0] == '\0')
            return;

        float fv[4] = {};
        int32_t iv[4] = {};
        if (baseType == 0u)
        {
            bool bv[4] = {};
            rt->get_uniform_value_bool(var, bv, rows);
            for (uint32_t r = 0u; r < rows; ++r) iv[r] = bv[r] ? 1 : 0;
        }
        else if (baseType == 1u)
        {
            rt->get_uniform_value_float(var, fv, rows);
        }
        else if (baseType == 2u)
        {
            rt->get_uniform_value_int(var, iv, rows);
        }
        else
        {
            uint32_t uv[4] = {};
            rt->get_uniform_value_uint(var, uv, rows);
            for (uint32_t r = 0u; r < rows; ++r) iv[r] = static_cast<int32_t>(uv[r]);
        }

        UpsertUiBindSavedUniform(nm, baseType, rows, fv, iv);
    });
    return liveCount;
}

static bool RestoreUiBindBackupValues(effect_runtime *runtime)
{
    if (runtime == nullptr || !g_uiBindBackup.active || g_uiBindBackup.effectFile[0] == '\0')
        return false;

    bool restoredAnyDiff = false;
    for (uint32_t i = 0u; i < g_uiBindBackup.savedCount; ++i)
    {
        const UiBindSavedUniform &s = g_uiBindBackup.saved[i];
        const effect_uniform_variable var = runtime->find_uniform_variable(g_uiBindBackup.effectFile, s.varName);
        if (var.handle == 0)
            continue;

        const uint32_t rows = (s.rows >= 1u && s.rows <= 4u) ? s.rows : 1u;
        if (s.baseType == 0u)
        {
            bool cur[4] = {};
            runtime->get_uniform_value_bool(var, cur, rows);
            bool want[4] = { s.iVal[0] != 0, s.iVal[1] != 0, s.iVal[2] != 0, s.iVal[3] != 0 };
            bool diff = false;
            for (uint32_t r = 0u; r < rows; ++r) if (cur[r] != want[r]) diff = true;
            if (diff)
            {
                runtime->set_uniform_value_bool(var, want, rows);
                restoredAnyDiff = true;
            }
        }
        else if (s.baseType == 1u)
        {
            float cur[4] = {};
            runtime->get_uniform_value_float(var, cur, rows);
            bool diff = false;
            for (uint32_t r = 0u; r < rows; ++r)
                if ( cur[r] - s.fVal[r] > 1e-5f || s.fVal[r] - cur[r] > 1e-5f ) diff = true;
            if (diff)
            {
                runtime->set_uniform_value_float(var, s.fVal, rows);
                restoredAnyDiff = true;
            }
        }
        else if (s.baseType == 2u)
        {
            int32_t cur[4] = {};
            runtime->get_uniform_value_int(var, cur, rows);
            bool diff = false;
            for (uint32_t r = 0u; r < rows; ++r) if (cur[r] != s.iVal[r]) diff = true;
            if (diff)
            {
                runtime->set_uniform_value_int(var, s.iVal, rows);
                restoredAnyDiff = true;
            }
        }
        else if (s.baseType == 3u)
        {
            uint32_t cur[4] = {};
            runtime->get_uniform_value_uint(var, cur, rows);
            uint32_t want[4] = {
                static_cast<uint32_t>(s.iVal[0]),
                static_cast<uint32_t>(s.iVal[1]),
                static_cast<uint32_t>(s.iVal[2]),
                static_cast<uint32_t>(s.iVal[3])
            };
            bool diff = false;
            for (uint32_t r = 0u; r < rows; ++r) if (cur[r] != want[r]) diff = true;
            if (diff)
            {
                runtime->set_uniform_value_uint(var, want, rows);
                restoredAnyDiff = true;
            }
        }
    }
    return restoredAnyDiff;
}

// Runs inside OnBeginEffects (AFTER ReShade's update_effects() finishes single-effect compilation
// and .ini reload, and RIGHT BEFORE any shader renders the frame!).
// Note: ReShade's addon_event::reshade_reloaded_effects is NOT fired for single-effect reloads
// triggered by set_preprocessor_definition_for_effect, so we track completion directly per frame.
static void SyncPendingUiBindOnBeginEffects(effect_runtime *runtime)
{
    if (!g_uiBindBackup.active || runtime == nullptr)
        return;

    ++g_uiBindBackup.elapsedFrames;

    const effect_uniform_variable curTrigger = runtime->find_uniform_variable(
        g_uiBindBackup.effectFile,
        g_uiBindBackup.triggerVar);

    if (curTrigger.handle == 0)
    {
        // Effect is currently unloaded / compiling on ReShade's background worker thread.
        g_uiBindBackup.sawUnloaded = true;
        if (g_uiBindBackup.elapsedFrames > 300)
        {
            CancelPendingUiBindBackup();
            g_compParamDirtySnap = true;
        }
        return;
    }

    const uint32_t liveCount = CountAndCaptureUiBindUniforms(runtime, g_uiBindBackup.effectFile, false);
    const bool restoredAnyDiff = RestoreUiBindBackupValues(runtime);

    const bool detectedReload =
        g_uiBindBackup.sawUnloaded ||
        (curTrigger.handle != g_uiBindBackup.prevTriggerHandle) ||
        (liveCount != g_uiBindBackup.prevUniformCount) ||
        restoredAnyDiff;

    if (detectedReload)
    {
        g_uiBindBackup.restoredOnce      = true;
        g_uiBindBackup.sawUnloaded       = false;
        g_uiBindBackup.prevTriggerHandle = curTrigger.handle;
        g_uiBindBackup.prevUniformCount  = liveCount;
        g_uiBindBackup.settleFrames      = 20;
        g_compParamDirtySnap             = true;
    }
    else if (!g_uiBindBackup.restoredOnce)
    {
        if (g_uiBindBackup.elapsedFrames >= 4)
        {
            g_uiBindBackup.restoredOnce = true;
            g_uiBindBackup.settleFrames = 15;
            g_compParamDirtySnap        = true;
        }
        else if (g_uiBindBackup.elapsedFrames > 300)
        {
            CancelPendingUiBindBackup();
        }
    }
    else
    {
        if (--g_uiBindBackup.settleFrames <= 0)
        {
            CancelPendingUiBindBackup();
            g_compParamDirtySnap = true;
        }
    }
}

static void OnComposerParamReloadedEffects(effect_runtime *runtime)
{
    if (g_uiBindBackup.active && runtime != nullptr)
    {
        RestoreUiBindBackupValues(runtime);
    }

    if (g_compInspectedEffect[0] != '\0')
        g_compParamDirtySnap = true;
}

static bool ReadReShadePerformanceMode(effect_runtime *runtime)
{
    char valBuf[16] = {};
    size_t valSize = sizeof(valBuf);
    if (reshade::get_config_value(runtime, "GENERAL", "PerformanceMode", valBuf, &valSize))
        return (valBuf[0] == '1' || valBuf[0] == 't' || valBuf[0] == 'T');
    valSize = sizeof(valBuf);
    if (reshade::get_config_value(nullptr, "GENERAL", "PerformanceMode", valBuf, &valSize))
        return (valBuf[0] == '1' || valBuf[0] == 't' || valBuf[0] == 'T');
    return false;
}

static uint32_t ParseUiType(const char *uiTypeStr, uint32_t baseType, uint32_t rows, bool hasItems)
{
    if (baseType == 0u && rows == 1u)
        return 4u; // checkbox
    if (uiTypeStr != nullptr && uiTypeStr[0] != '\0')
    {
        if (ContainsCaseInsensitive(uiTypeStr, "color"))
            return 3u;
        if (ContainsCaseInsensitive(uiTypeStr, "combo") || ContainsCaseInsensitive(uiTypeStr, "radio"))
            return 2u;
        if (ContainsCaseInsensitive(uiTypeStr, "drag"))
            return 1u;
        if (ContainsCaseInsensitive(uiTypeStr, "input"))
            return 5u;
        if (ContainsCaseInsensitive(uiTypeStr, "slider"))
            return 0u;
    }
    if (hasItems)
        return 2u; // combo
    return (rows >= 3u && baseType == 1u) ? 1u : 0u;
}

static void PublishComposerParamSnapshot(effect_runtime *runtime, uint32_t lastHandledCmdSeq, uint32_t lastCmdResult)
{
    if (runtime == nullptr || g_compParamDatView == nullptr)
        return;

    std::memset(&g_compParamScratch, 0, sizeof(HCompParamSnapshotV1));
    g_compParamScratch.magic             = HCOMP_PDAT_MAGIC;
    g_compParamScratch.version           = HCOMP_PDAT_VERSION;
    g_compParamScratch.lastHandledCmdSeq = lastHandledCmdSeq;
    g_compParamScratch.performanceMode   = ReadReShadePerformanceMode(runtime) ? 1u : 0u;
    g_compParamScratch.lastCmdResult     = lastCmdResult;
    std::memcpy(g_compParamScratch.effectFile, g_compInspectedEffect, sizeof(g_compParamScratch.effectFile));
    g_compParamScratch.effectFile[sizeof(g_compParamScratch.effectFile) - 1] = '\0';

    if (g_compInspectedEffect[0] != '\0')
    {
        uint32_t count = 0u;
        uint32_t totalFound = 0u;

        runtime->enumerate_uniform_variables(g_compInspectedEffect, [&](effect_runtime *rt, effect_uniform_variable var) {
            // Skip hidden or built-in source uniforms (frametime, timer, bufferwidth, etc.)
            bool isHidden = false;
            if (rt->get_annotation_bool_from_uniform_variable(var, "hidden", &isHidden, 1) && isHidden)
                return;

            char srcBuf[32] = {};
            size_t srcLen = sizeof(srcBuf);
            if (rt->get_annotation_string_from_uniform_variable(var, "source", srcBuf, &srcLen) && srcBuf[0] != '\0')
                return;

            format baseFmt = format::unknown;
            uint32_t rows = 1u, cols = 1u, arrLen = 0u;
            rt->get_uniform_variable_type(var, &baseFmt, &rows, &cols, &arrLen);
            if (cols > 1u || rows == 0u || rows > 4u || arrLen > 0u)
                return;

            uint32_t baseType = 1u;
            if (baseFmt == format::r32_typeless)
                baseType = 0u; // bool
            else if (baseFmt == format::r32_float)
                baseType = 1u; // float
            else if (baseFmt == format::r32_sint)
                baseType = 2u; // int
            else if (baseFmt == format::r32_uint)
                baseType = 3u; // uint
            else
                return;

            ++totalFound;
            if (count >= HCOMP_MAX_PARAMS)
                return;

            HCompParamEntryV1 &e = g_compParamScratch.entries[count];
            e.baseType = baseType;
            e.rows     = rows;

            size_t nameLen = sizeof(e.varName);
            rt->get_uniform_variable_name(var, e.varName, &nameLen);
            e.varName[sizeof(e.varName) - 1] = '\0';

            size_t lblLen = sizeof(e.label);
            if (!rt->get_annotation_string_from_uniform_variable(var, "ui_label", e.label, &lblLen) || e.label[0] == '\0')
                std::memcpy(e.label, e.varName, sizeof(e.label));
            e.label[sizeof(e.label) - 1] = '\0';

            size_t catLen = sizeof(e.category);
            if (!rt->get_annotation_string_from_uniform_variable(var, "ui_category", e.category, &catLen))
                e.category[0] = '\0';
            e.category[sizeof(e.category) - 1] = '\0';

            size_t tipLen = sizeof(e.tooltip);
            if (!rt->get_annotation_string_from_uniform_variable(var, "ui_tooltip", e.tooltip, &tipLen))
                e.tooltip[0] = '\0';
            e.tooltip[sizeof(e.tooltip) - 1] = '\0';

            // Parse ui_items (ReShade separates items with internal '\0' bytes!)
            bool hasItems = false;
            char rawItems[256] = {};
            size_t rawItemsLen = sizeof(rawItems);
            if (rt->get_annotation_string_from_uniform_variable(var, "ui_items", rawItems, &rawItemsLen) && rawItemsLen > 1u)
            {
                size_t outPos = 0u;
                size_t limit = (rawItemsLen < sizeof(rawItems)) ? rawItemsLen : sizeof(rawItems);
                for (size_t k = 0u; k < limit && outPos + 1u < sizeof(e.items); ++k)
                {
                    char c = rawItems[k];
                    if (c == '\0')
                    {
                        if (k + 1u < limit && rawItems[k + 1u] != '\0')
                            e.items[outPos++] = '|';
                        else
                            break;
                    }
                    else
                    {
                        e.items[outPos++] = c;
                    }
                }
                e.items[outPos] = '\0';
                hasItems = (outPos > 0u);
            }

            char uiTypeBuf[32] = {};
            size_t uiTypeLen = sizeof(uiTypeBuf);
            if (!rt->get_annotation_string_from_uniform_variable(var, "ui_type", uiTypeBuf, &uiTypeLen))
                uiTypeBuf[0] = '\0';
            e.uiType = ParseUiType(uiTypeBuf, baseType, rows, hasItems);

            // Read min / max / step annotations
            float minF = 0.0f, maxF = 1.0f, stepF = 0.01f;
            int32_t minI = 0, maxI = 100, stepI = 1;
            if (rt->get_annotation_float_from_uniform_variable(var, "ui_min", &minF, 1))
            {
                e.minVal = minF;
                e.flags |= 1u;
            }
            else if (rt->get_annotation_int_from_uniform_variable(var, "ui_min", &minI, 1))
            {
                e.minVal = static_cast<float>(minI);
                e.flags |= 1u;
            }

            if (rt->get_annotation_float_from_uniform_variable(var, "ui_max", &maxF, 1))
            {
                e.maxVal = maxF;
                e.flags |= 2u;
            }
            else if (rt->get_annotation_int_from_uniform_variable(var, "ui_max", &maxI, 1))
            {
                e.maxVal = static_cast<float>(maxI);
                e.flags |= 2u;
            }
            else
            {
                e.maxVal = (baseType == 1u) ? 1.0f : 100.0f;
            }

            if (rt->get_annotation_float_from_uniform_variable(var, "ui_step", &stepF, 1))
            {
                e.stepVal = stepF;
                e.flags |= 4u;
            }
            else if (rt->get_annotation_int_from_uniform_variable(var, "ui_step", &stepI, 1))
            {
                e.stepVal = static_cast<float>(stepI);
                e.flags |= 4u;
            }
            else
            {
                e.stepVal = (baseType == 1u) ? 0.01f : 1.0f;
            }

            // Read live uniform value
            if (baseType == 0u)
            {
                bool bv[4] = {};
                rt->get_uniform_value_bool(var, bv, rows);
                for (uint32_t r = 0u; r < rows; ++r)
                    e.iVal[r] = bv[r] ? 1 : 0;
            }
            else if (baseType == 1u)
            {
                rt->get_uniform_value_float(var, e.fVal, rows);
            }
            else if (baseType == 2u)
            {
                rt->get_uniform_value_int(var, e.iVal, rows);
            }
            else if (baseType == 3u)
            {
                uint32_t uv[4] = {};
                rt->get_uniform_value_uint(var, uv, rows);
                for (uint32_t r = 0u; r < rows; ++r)
                    e.iVal[r] = static_cast<int32_t>(uv[r]);
            }

            ++count;
        });

        g_compParamScratch.paramCount         = count;
        g_compParamScratch.totalUniformsFound = totalFound;
    }

    // Seqlock write: odd -> payload -> even
    volatile uint32_t *seqPtr = reinterpret_cast<volatile uint32_t *>(&g_compParamDatView->sequence);
    const uint32_t oddSeq = ++g_compParamWriteSeq | 1u;
    g_compParamWriteSeq = oddSeq;
    *seqPtr = oddSeq;
    MemoryBarrier();

    g_compParamScratch.sequence = oddSeq;
    std::memcpy(g_compParamDatView, &g_compParamScratch, sizeof(HCompParamSnapshotV1));
    MemoryBarrier();

    const uint32_t evenSeq = ++g_compParamWriteSeq;
    *seqPtr = evenSeq;
}

static bool SyncUniformUiBind(effect_runtime *runtime, const char *effectFile, effect_uniform_variable var)
{
    if (runtime == nullptr || var.handle == 0)
        return false;

    char bindBuf[64] = {};
    size_t bindLen = sizeof(bindBuf);
    if (!runtime->get_annotation_string_from_uniform_variable(var, "ui_bind", bindBuf, &bindLen) || bindBuf[0] == '\0')
        return false;
    bindBuf[sizeof(bindBuf) - 1] = '\0';

    format baseFmt = format::unknown;
    uint32_t rows = 1u, cols = 1u, arrLen = 0u;
    runtime->get_uniform_variable_type(var, &baseFmt, &rows, &cols, &arrLen);
    if (cols > 1u || rows == 0u || rows > 4u || arrLen > 0u)
        return false;

    char valBuf[64] = {};
    size_t pos = 0u;
    if (baseFmt == format::r32_typeless)
    {
        bool bv[4] = {};
        runtime->get_uniform_value_bool(var, bv, rows);
        for (uint32_t r = 0u; r < rows && pos + 2u < sizeof(valBuf); ++r)
        {
            if (r > 0u) valBuf[pos++] = ',';
            valBuf[pos++] = bv[r] ? '1' : '0';
        }
        valBuf[pos] = '\0';
    }
    else if (baseFmt == format::r32_sint)
    {
        int32_t iv[4] = {};
        runtime->get_uniform_value_int(var, iv, rows);
        for (uint32_t r = 0u; r < rows && pos + 1u < sizeof(valBuf); ++r)
        {
            const int n = std::snprintf(valBuf + pos, sizeof(valBuf) - pos, (r > 0u) ? ",%d" : "%d", iv[r]);
            if (n <= 0) break;
            pos += static_cast<size_t>(n);
        }
    }
    else if (baseFmt == format::r32_uint)
    {
        uint32_t uv[4] = {};
        runtime->get_uniform_value_uint(var, uv, rows);
        for (uint32_t r = 0u; r < rows && pos + 1u < sizeof(valBuf); ++r)
        {
            const int n = std::snprintf(valBuf + pos, sizeof(valBuf) - pos, (r > 0u) ? ",%u" : "%u", uv[r]);
            if (n <= 0) break;
            pos += static_cast<size_t>(n);
        }
    }
    else if (baseFmt == format::r32_float)
    {
        float fv[4] = {};
        runtime->get_uniform_value_float(var, fv, rows);
        for (uint32_t r = 0u; r < rows && pos + 1u < sizeof(valBuf); ++r)
        {
            const int n = std::snprintf(valBuf + pos, sizeof(valBuf) - pos, (r > 0u) ? ",%.6g" : "%.6g", fv[r]);
            if (n <= 0) break;
            pos += static_cast<size_t>(n);
        }
    }
    else
    {
        return false;
    }

    valBuf[sizeof(valBuf) - 1] = '\0';
    const char *targetFx = (effectFile != nullptr && effectFile[0] != '\0') ? effectFile : g_compInspectedEffect;

    char curVal[64] = {};
    size_t curLen = sizeof(curVal);
    if (targetFx[0] != '\0')
    {
        const bool hasCur = runtime->get_preprocessor_definition_for_effect(targetFx, bindBuf, curVal, &curLen);
        curVal[sizeof(curVal) - 1] = '\0';
        if (!hasCur || std::strcmp(curVal, valBuf) != 0)
        {
            runtime->set_preprocessor_definition_for_effect(targetFx, bindBuf, valBuf);
            return true;
        }
    }
    else
    {
        const bool hasCur = runtime->get_preprocessor_definition(bindBuf, curVal, &curLen);
        curVal[sizeof(curVal) - 1] = '\0';
        if (!hasCur || std::strcmp(curVal, valBuf) != 0)
        {
            runtime->set_preprocessor_definition(bindBuf, valBuf);
            return true;
        }
    }
    return false;
}

static void UpdateComposerParamsOnPresent(effect_runtime *runtime, uint32_t presentTick)
{
    if (runtime == nullptr)
        return;

    if ((g_compParamCmdView == nullptr || g_compParamDatView == nullptr) && (presentTick % 30u) == 14u)
        TryOpenComposerParamSharedMemory();

    if (g_compParamCmdView == nullptr || g_compParamDatView == nullptr)
        return;

    HCompParamCmdV1 cmd = {};
    bool hasValidCmd = TryReadSeqlock(g_compParamCmdView, cmd) &&
                       cmd.magic == HCOMP_PCMD_MAGIC &&
                       cmd.version == HCOMP_PCMD_VERSION;

    bool handledNewCmd = false;
    bool needSnapshot = false;
    uint32_t cmdResult = 0u;

    if (hasValidCmd && cmd.cmdSeq != 0u && cmd.cmdSeq != g_compParamLastCmdSeq)
    {
        g_compParamLastCmdSeq = cmd.cmdSeq;
        handledNewCmd = true;
        cmd.effectFile[sizeof(cmd.effectFile) - 1] = '\0';
        cmd.varName[sizeof(cmd.varName) - 1] = '\0';

        switch (cmd.cmdType)
        {
        case HCOMP_PCMD_INSPECT_EFFECT:
            if (_stricmp(g_compInspectedEffect, cmd.effectFile) != 0)
                CancelPendingUiBindBackup();
            std::memcpy(g_compInspectedEffect, cmd.effectFile, sizeof(g_compInspectedEffect));
            g_compInspectedEffect[sizeof(g_compInspectedEffect) - 1] = '\0';
            needSnapshot = true;
            break;

        case HCOMP_PCMD_SET_UNIFORM:
        {
            const char *fx = (cmd.effectFile[0] != '\0') ? cmd.effectFile : nullptr;
            const char *targetFx = (fx != nullptr && fx[0] != '\0') ? fx : g_compInspectedEffect;
            const effect_uniform_variable var = runtime->find_uniform_variable(fx, cmd.varName);
            if (var.handle != 0)
            {
                const uint32_t rows = (cmd.rows >= 1u && cmd.rows <= 4u) ? cmd.rows : 1u;
                if (cmd.valueType == 0u)
                {
                    bool bv[4] = { cmd.iVal[0] != 0, cmd.iVal[1] != 0, cmd.iVal[2] != 0, cmd.iVal[3] != 0 };
                    runtime->set_uniform_value_bool(var, bv, rows);
                }
                else if (cmd.valueType == 1u)
                {
                    runtime->set_uniform_value_float(var, cmd.fVal, rows);
                }
                else if (cmd.valueType == 2u)
                {
                    runtime->set_uniform_value_int(var, cmd.iVal, rows);
                }
                else if (cmd.valueType == 3u)
                {
                    uint32_t uv[4] = {
                        static_cast<uint32_t>(cmd.iVal[0]),
                        static_cast<uint32_t>(cmd.iVal[1]),
                        static_cast<uint32_t>(cmd.iVal[2]),
                        static_cast<uint32_t>(cmd.iVal[3])
                    };
                    runtime->set_uniform_value_uint(var, uv, rows);
                }

                // Keep active settle backup in sync if user drags sliders right after a ui_bind toggle
                if (g_uiBindBackup.active && targetFx[0] != '\0' &&
                    _stricmp(g_uiBindBackup.effectFile, targetFx) == 0)
                {
                    UpsertUiBindSavedUniform(cmd.varName, cmd.valueType, rows, cmd.fVal, cmd.iVal);
                }

                // Check if this uniform carries a ui_bind macro before triggering single-effect recompile
                char bindProbe[64] = {};
                size_t bindProbeLen = sizeof(bindProbe);
                const bool hasUiBind =
                    targetFx[0] != '\0' &&
                    runtime->get_annotation_string_from_uniform_variable(var, "ui_bind", bindProbe, &bindProbeLen) &&
                    bindProbe[0] != '\0';

                if (hasUiBind)
                {
                    if (!g_uiBindBackup.active || _stricmp(g_uiBindBackup.effectFile, targetFx) != 0)
                    {
                        g_uiBindBackup.savedCount = 0u;
                        strncpy_s(g_uiBindBackup.effectFile, sizeof(g_uiBindBackup.effectFile), targetFx, _TRUNCATE);
                    }
                    const uint32_t preCount = CountAndCaptureUiBindUniforms(runtime, targetFx, true);
                    UpsertUiBindSavedUniform(cmd.varName, cmd.valueType, rows, cmd.fVal, cmd.iVal);

                    const uint64_t preHandle = var.handle;
                    if (SyncUniformUiBind(runtime, fx, var))
                    {
                        g_uiBindBackup.active            = true;
                        g_uiBindBackup.sawUnloaded       = false;
                        g_uiBindBackup.restoredOnce      = false;
                        g_uiBindBackup.elapsedFrames     = 0;
                        g_uiBindBackup.settleFrames      = 20;
                        g_uiBindBackup.prevUniformCount  = preCount;
                        g_uiBindBackup.prevTriggerHandle = preHandle;
                        strncpy_s(g_uiBindBackup.triggerVar, sizeof(g_uiBindBackup.triggerVar), cmd.varName, _TRUNCATE);

                        // Also check immediately in case single-effect reload ran synchronously inside the call
                        const effect_uniform_variable postVar = runtime->find_uniform_variable(targetFx, cmd.varName);
                        if (postVar.handle == 0)
                        {
                            g_uiBindBackup.sawUnloaded = true;
                        }
                        else
                        {
                            const bool diffNow = RestoreUiBindBackupValues(runtime);
                            if (postVar.handle != preHandle || diffNow)
                            {
                                g_uiBindBackup.restoredOnce      = true;
                                g_uiBindBackup.prevTriggerHandle = postVar.handle;
                                g_compParamDirtySnap             = true;
                            }
                        }
                    }
                    else if (!g_uiBindBackup.restoredOnce && g_uiBindBackup.elapsedFrames == 0)
                    {
                        CancelPendingUiBindBackup();
                    }
                }
                needSnapshot = false;
            }
            else
            {
                cmdResult = 1u;
            }
            break;
        }

        case HCOMP_PCMD_RESET_UNIFORM:
        {
            const char *fx = (cmd.effectFile[0] != '\0') ? cmd.effectFile : nullptr;
            const char *targetFx = (fx != nullptr && fx[0] != '\0') ? fx : g_compInspectedEffect;
            const effect_uniform_variable var = runtime->find_uniform_variable(fx, cmd.varName);
            if (var.handle != 0)
            {
                if (g_uiBindBackup.active && targetFx[0] != '\0' &&
                    _stricmp(g_uiBindBackup.effectFile, targetFx) == 0)
                {
                    RemoveUiBindSavedUniform(cmd.varName);
                }
                runtime->reset_uniform_value(var);
                if (SyncUniformUiBind(runtime, fx, var) && targetFx[0] != '\0')
                {
                    g_uiBindBackup.savedCount = 0u;
                    strncpy_s(g_uiBindBackup.effectFile, sizeof(g_uiBindBackup.effectFile), targetFx, _TRUNCATE);
                    strncpy_s(g_uiBindBackup.triggerVar, sizeof(g_uiBindBackup.triggerVar), cmd.varName, _TRUNCATE);
                    g_uiBindBackup.prevUniformCount  = CountAndCaptureUiBindUniforms(runtime, targetFx, true);
                    g_uiBindBackup.prevTriggerHandle = var.handle;
                    g_uiBindBackup.active            = true;
                    g_uiBindBackup.sawUnloaded       = false;
                    g_uiBindBackup.restoredOnce      = false;
                    g_uiBindBackup.elapsedFrames     = 0;
                    g_uiBindBackup.settleFrames      = 20;
                    needSnapshot                     = false;
                }
                else
                {
                    needSnapshot = true;
                }
            }
            else
            {
                cmdResult = 1u;
            }
            break;
        }

        case HCOMP_PCMD_RESET_ALL:
        {
            CancelPendingUiBindBackup();
            const char *fx = (cmd.effectFile[0] != '\0') ? cmd.effectFile : g_compInspectedEffect;
            if (fx[0] != '\0')
            {
                runtime->enumerate_uniform_variables(fx, [fx](effect_runtime *rt, effect_uniform_variable var) {
                    bool isHidden = false;
                    if (rt->get_annotation_bool_from_uniform_variable(var, "hidden", &isHidden, 1) && isHidden)
                        return;
                    char srcBuf[32] = {};
                    size_t srcLen = sizeof(srcBuf);
                    if (rt->get_annotation_string_from_uniform_variable(var, "source", srcBuf, &srcLen) && srcBuf[0] != '\0')
                        return;
                    rt->reset_uniform_value(var);
                    SyncUniformUiBind(rt, fx, var);
                });
                needSnapshot = true;
            }
            else
            {
                cmdResult = 1u;
            }
            break;
        }

        case HCOMP_PCMD_SET_PERF_MODE:
        {
            const char *val = (cmd.arg0 != 0) ? "1" : "0";
            reshade::set_config_value(runtime, "GENERAL", "PerformanceMode", val);
            reshade::set_config_value(nullptr, "GENERAL", "PerformanceMode", val);
            // Trigger clean effect reload so dynamic uniforms become editable immediately
            char curVal[16] = {};
            size_t curSize = sizeof(curVal);
            const bool hasVal = runtime->get_preprocessor_definition("LUMIA_RELOAD", curVal, &curSize);
            const char *nextVal = (hasVal && curVal[0] == '1') ? "2" : "1";
            runtime->set_preprocessor_definition("LUMIA_RELOAD", nextVal);
            needSnapshot = true;
            break;
        }

        default:
            cmdResult = 1u;
            break;
        }
    }

    const bool isMidUiBindCompile =
        g_uiBindBackup.active &&
        g_compInspectedEffect[0] != '\0' &&
        _stricmp(g_uiBindBackup.effectFile, g_compInspectedEffect) == 0 &&
        runtime->find_uniform_variable(g_uiBindBackup.effectFile, g_uiBindBackup.triggerVar).handle == 0;

    if (!isMidUiBindCompile && (needSnapshot || g_compParamDirtySnap))
    {
        if (g_uiBindBackup.active)
            RestoreUiBindBackupValues(runtime);
        g_compParamDirtySnap = false;
        PublishComposerParamSnapshot(runtime, g_compParamLastCmdSeq, cmdResult);
    }
    else if (handledNewCmd && g_compParamDatView != nullptr)
    {
        g_compParamDatView->lastHandledCmdSeq = g_compParamLastCmdSeq;
        g_compParamDatView->lastCmdResult = cmdResult;
    }
}
