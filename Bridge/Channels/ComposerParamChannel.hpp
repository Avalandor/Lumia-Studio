#pragma once

#include <cstddef>

// ============================================================================
//  CHANNEL 10B: ON-DEMAND EXTERNAL SHADER PARAMETER INSPECTOR (ABI v2)
//  Zero per-frame overhead when idle — SPSC lock-free ring buffer (32 cmds)
//  with SET_UNIFORM coalescing, 256-param / 512-byte dropdown capacity, and
//  seqlocked header-only ACK updates so active sliders never snap back.
// ============================================================================

static constexpr uint32_t HCOMP_PCMD_MAGIC     = 0x48435032u; // 'HCP2'
static constexpr uint32_t HCOMP_PCMD_VERSION   = 2u;
static constexpr uint32_t HCOMP_PCMD_QUEUE_CAP = 32u;
static constexpr uint32_t HCOMP_PDAT_MAGIC     = 0x48435053u; // 'HCPS'
static constexpr uint32_t HCOMP_PDAT_VERSION   = 2u;
static constexpr uint32_t HCOMP_MAX_PARAMS     = 256u;

static constexpr uint32_t HCOMP_PCMD_INSPECT_EFFECT  = 1u;
static constexpr uint32_t HCOMP_PCMD_SET_UNIFORM     = 2u;
static constexpr uint32_t HCOMP_PCMD_RESET_UNIFORM   = 3u;
static constexpr uint32_t HCOMP_PCMD_RESET_ALL       = 4u;
static constexpr uint32_t HCOMP_PCMD_SET_PERF_MODE   = 5u;

#pragma pack(push, 4)
struct HCompParamCmdSlotV2
{
    uint32_t cmdSeq;
    uint32_t cmdType;
    uint32_t valueType; // 0=bool, 1=float, 2=int, 3=uint
    uint32_t rows;      // 1..4
    int32_t  arg0;
    uint32_t pad0;
    float    fVal[4];
    int32_t  iVal[4];
    char     effectFile[64];
    char     varName[64];
};

struct HCompParamCmdQueueV2
{
    uint32_t            magic;
    uint32_t            version;
    uint32_t            capacity;
    uint32_t            writeIdx;
    uint32_t            pad0;
    uint32_t            pad1;
    uint32_t            pad2;
    uint32_t            pad3;
    HCompParamCmdSlotV2 slots[HCOMP_PCMD_QUEUE_CAP];
};

struct HCompParamEntryV2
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
    char     items[512]; // ui_items delimited by '|'
};

struct HCompParamSnapshotV2
{
    uint32_t          magic;
    uint32_t          version;
    uint32_t          sequence;
    uint32_t          lastHandledCmdSeq;
    uint32_t          paramCount;
    uint32_t          performanceMode;
    uint32_t          totalUniformsFound;
    uint32_t          lastCmdResult;   // 0=ok, 1=error, 2=locked (PerformanceMode)
    uint32_t          entriesVersion;  // Incremented only when entries[] are refreshed
    uint32_t          pad0;
    char              effectFile[64];
    HCompParamEntryV2 entries[HCOMP_MAX_PARAMS];
};
#pragma pack(pop)

static_assert(sizeof(HCompParamCmdSlotV2) == 184, "HCompParamCmdSlotV2 size mismatch");
static_assert(sizeof(HCompParamCmdQueueV2) == 5920, "HCompParamCmdQueueV2 size mismatch");
static_assert(sizeof(HCompParamEntryV2) == 880, "HCompParamEntryV2 size mismatch");
static_assert(sizeof(HCompParamSnapshotV2) == 225384, "HCompParamSnapshotV2 size mismatch");

static HANDLE                g_compParamCmdHandle      = nullptr;
static HCompParamCmdQueueV2 *g_compParamCmdView        = nullptr;
static HANDLE                g_compParamDatHandle      = nullptr;
static HCompParamSnapshotV2 *g_compParamDatView        = nullptr;
static uint32_t              g_compParamCmdReadIdx     = 0u;
static bool                  g_compParamCmdQueueSynced = false;
static uint32_t              g_compParamLastCmdSeq     = 0u;
static uint32_t              g_compParamWriteSeq       = 0u;
static uint32_t              g_compParamEntriesVersion = 0u;
static bool                  g_compParamDirtySnap      = false;
static char                  g_compInspectedEffect[64] = {};
static HCompParamSnapshotV2  g_compParamScratch        = {};

static constexpr uint32_t HCOMP_UIBIND_MAX_SAVED = 256u;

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
static UiBindEffectBackup g_uiBindBackup = {};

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
        MakePidMapName(mapName, L"Local\\LumiaComposerParamCmd_v2");
        g_compParamCmdHandle = OpenFileMappingW(FILE_MAP_READ, FALSE, mapName);
        if (g_compParamCmdHandle != nullptr)
        {
            g_compParamCmdView = static_cast<HCompParamCmdQueueV2 *>(
                MapViewOfFile(g_compParamCmdHandle, FILE_MAP_READ, 0, 0, sizeof(HCompParamCmdQueueV2)));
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
        MakePidMapName(mapName, L"Local\\LumiaComposerParamData_v2");
        g_compParamDatHandle = OpenFileMappingW(FILE_MAP_WRITE, FALSE, mapName);
        if (g_compParamDatHandle != nullptr)
        {
            g_compParamDatView = static_cast<HCompParamSnapshotV2 *>(
                MapViewOfFile(g_compParamDatHandle, FILE_MAP_WRITE, 0, 0, sizeof(HCompParamSnapshotV2)));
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
    g_compParamCmdReadIdx     = 0u;
    g_compParamCmdQueueSynced = false;
    g_compParamLastCmdSeq     = 0u;
    g_compParamDirtySnap      = false;
    g_compInspectedEffect[0]  = '\0';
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
                if (cur[r] - s.fVal[r] > 1e-5f || s.fVal[r] - cur[r] > 1e-5f) diff = true;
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
        if (g_uiBindBackup.elapsedFrames > 360)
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
        // Give ReShade's background compiler up to ~90 frames (~1.5s at 60fps) before
        // assuming the ui_bind change did not trigger a reload.
        if (g_uiBindBackup.elapsedFrames >= 90)
        {
            g_uiBindBackup.restoredOnce = true;
            g_uiBindBackup.settleFrames = 15;
            g_compParamDirtySnap        = true;
        }
        else if (g_uiBindBackup.elapsedFrames > 360)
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
        RestoreUiBindBackupValues(runtime);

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

    std::memset(&g_compParamScratch, 0, offsetof(HCompParamSnapshotV2, entries));
    g_compParamScratch.magic             = HCOMP_PDAT_MAGIC;
    g_compParamScratch.version           = HCOMP_PDAT_VERSION;
    g_compParamScratch.lastHandledCmdSeq = lastHandledCmdSeq;
    g_compParamScratch.performanceMode   = ReadReShadePerformanceMode(runtime) ? 1u : 0u;
    g_compParamScratch.lastCmdResult     = lastCmdResult;
    g_compParamScratch.entriesVersion    = ++g_compParamEntriesVersion;
    std::memcpy(g_compParamScratch.effectFile, g_compInspectedEffect, sizeof(g_compParamScratch.effectFile));
    g_compParamScratch.effectFile[sizeof(g_compParamScratch.effectFile) - 1] = '\0';

    uint32_t count = 0u;
    if (g_compInspectedEffect[0] != '\0')
    {
        uint32_t totalFound = 0u;

        runtime->enumerate_uniform_variables(g_compInspectedEffect, [&](effect_runtime *rt, effect_uniform_variable var) {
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

            ++totalFound;
            if (count >= HCOMP_MAX_PARAMS)
                return;

            HCompParamEntryV2 &e = g_compParamScratch.entries[count];
            std::memset(&e, 0, sizeof(HCompParamEntryV2));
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

            // Parse ui_items (ReShade separates items with internal '\0' bytes)
            bool hasItems = false;
            char rawItems[1024] = {};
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

    const size_t copyBytes = offsetof(HCompParamSnapshotV2, entries) + static_cast<size_t>(count) * sizeof(HCompParamEntryV2);

    // Seqlock write: odd -> payload -> even
    volatile uint32_t *seqPtr = reinterpret_cast<volatile uint32_t *>(&g_compParamDatView->sequence);
    const uint32_t oddSeq = ++g_compParamWriteSeq | 1u;
    g_compParamWriteSeq = oddSeq;
    *seqPtr = oddSeq;
    MemoryBarrier();

    g_compParamScratch.sequence = oddSeq;
    std::memcpy(g_compParamDatView, &g_compParamScratch, copyBytes);
    MemoryBarrier();

    const uint32_t evenSeq = ++g_compParamWriteSeq;
    *seqPtr = evenSeq;
}

// Seqlocked header-only ACK update (preserves entriesVersion so C# does not overwrite active drag sliders)
static void PublishComposerParamAckOnly(uint32_t lastHandledCmdSeq, uint32_t lastCmdResult)
{
    if (g_compParamDatView == nullptr)
        return;

    volatile uint32_t *seqPtr = reinterpret_cast<volatile uint32_t *>(&g_compParamDatView->sequence);
    const uint32_t oddSeq = ++g_compParamWriteSeq | 1u;
    g_compParamWriteSeq = oddSeq;
    *seqPtr = oddSeq;
    MemoryBarrier();

    g_compParamDatView->lastHandledCmdSeq = lastHandledCmdSeq;
    g_compParamDatView->lastCmdResult     = lastCmdResult;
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

    bool handledNewCmd = false;
    bool needSnapshot  = false;
    uint32_t cmdResult = 0u;

    if (g_compParamCmdView->magic == HCOMP_PCMD_MAGIC &&
        g_compParamCmdView->version == HCOMP_PCMD_VERSION &&
        g_compParamCmdView->capacity == HCOMP_PCMD_QUEUE_CAP)
    {
        const volatile uint32_t *writeIdxPtr = reinterpret_cast<const volatile uint32_t *>(&g_compParamCmdView->writeIdx);
        const uint32_t writeIdx = *writeIdxPtr;
        std::atomic_thread_fence(std::memory_order_acquire);

        if (!g_compParamCmdQueueSynced)
        {
            g_compParamCmdQueueSynced = true;
            g_compParamCmdReadIdx = (writeIdx > 4u) ? writeIdx : 0u;
        }

        if (writeIdx - g_compParamCmdReadIdx > HCOMP_PCMD_QUEUE_CAP)
            g_compParamCmdReadIdx = writeIdx - HCOMP_PCMD_QUEUE_CAP;

        static HCompParamCmdSlotV2 pending[HCOMP_PCMD_QUEUE_CAP] = {};
        uint32_t pendingCount = 0u;
        while (g_compParamCmdReadIdx != writeIdx && pendingCount < HCOMP_PCMD_QUEUE_CAP)
        {
            const uint32_t slotIdx = g_compParamCmdReadIdx & (HCOMP_PCMD_QUEUE_CAP - 1u);
            std::memcpy(&pending[pendingCount], &g_compParamCmdView->slots[slotIdx], sizeof(HCompParamCmdSlotV2));
            pending[pendingCount].effectFile[sizeof(pending[pendingCount].effectFile) - 1] = '\0';
            pending[pendingCount].varName[sizeof(pending[pendingCount].varName) - 1]       = '\0';
            ++g_compParamCmdReadIdx;
            ++pendingCount;
        }

        const bool perfModeLocked = (pendingCount > 0u) && ReadReShadePerformanceMode(runtime);

        for (uint32_t i = 0u; i < pendingCount; ++i)
        {
            const HCompParamCmdSlotV2 &cmd = pending[i];
            if (cmd.cmdSeq == 0u || cmd.cmdSeq == g_compParamLastCmdSeq)
                continue;

            // Coalesce superseded SET_UNIFORM commands for the same (effectFile, varName)
            // before any barrier command (RESET / INSPECT / PERF_MODE).
            if (cmd.cmdType == HCOMP_PCMD_SET_UNIFORM)
            {
                bool coalesced = false;
                for (uint32_t j = i + 1u; j < pendingCount; ++j)
                {
                    if (pending[j].cmdType != HCOMP_PCMD_SET_UNIFORM)
                        break;
                    if (_stricmp(pending[j].effectFile, cmd.effectFile) == 0 &&
                        std::strcmp(pending[j].varName, cmd.varName) == 0)
                    {
                        coalesced = true;
                        break;
                    }
                }
                if (coalesced)
                {
                    g_compParamLastCmdSeq = cmd.cmdSeq;
                    handledNewCmd = true;
                    continue;
                }
            }

            g_compParamLastCmdSeq = cmd.cmdSeq;
            handledNewCmd = true;
            uint32_t thisResult = 0u;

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
                if (perfModeLocked)
                {
                    thisResult = 2u; // Locked by ReShade Performance Mode
                    break;
                }
                if (cmd.effectFile[0] == '\0' || cmd.varName[0] == '\0')
                {
                    thisResult = 1u;
                    break;
                }

                const uint32_t rows = (cmd.rows >= 1u && cmd.rows <= 4u) ? cmd.rows : 1u;
                if (cmd.valueType == 1u)
                {
                    bool allFinite = true;
                    for (uint32_t r = 0u; r < rows; ++r)
                    {
                        if (!std::isfinite(cmd.fVal[r]))
                        {
                            allFinite = false;
                            break;
                        }
                    }
                    if (!allFinite)
                    {
                        thisResult = 1u;
                        break;
                    }
                }

                const char *targetFx = cmd.effectFile;
                const effect_uniform_variable var = runtime->find_uniform_variable(targetFx, cmd.varName);
                if (var.handle != 0)
                {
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
                    if (g_uiBindBackup.active && _stricmp(g_uiBindBackup.effectFile, targetFx) == 0)
                        UpsertUiBindSavedUniform(cmd.varName, cmd.valueType, rows, cmd.fVal, cmd.iVal);

                    // Check if this uniform carries a ui_bind macro before triggering single-effect recompile
                    char bindProbe[64] = {};
                    size_t bindProbeLen = sizeof(bindProbe);
                    const bool hasUiBind =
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
                        if (SyncUniformUiBind(runtime, targetFx, var))
                        {
                            g_uiBindBackup.active            = true;
                            g_uiBindBackup.sawUnloaded       = false;
                            g_uiBindBackup.restoredOnce      = false;
                            g_uiBindBackup.elapsedFrames     = 0;
                            g_uiBindBackup.settleFrames      = 20;
                            g_uiBindBackup.prevUniformCount  = preCount;
                            g_uiBindBackup.prevTriggerHandle = preHandle;
                            strncpy_s(g_uiBindBackup.triggerVar, sizeof(g_uiBindBackup.triggerVar), cmd.varName, _TRUNCATE);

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
                }
                else
                {
                    thisResult = 1u;
                }
                break;
            }

            case HCOMP_PCMD_RESET_UNIFORM:
            {
                if (cmd.effectFile[0] == '\0' || cmd.varName[0] == '\0')
                {
                    thisResult = 1u;
                    break;
                }
                const char *targetFx = cmd.effectFile;
                const effect_uniform_variable var = runtime->find_uniform_variable(targetFx, cmd.varName);
                if (var.handle != 0)
                {
                    if (g_uiBindBackup.active && _stricmp(g_uiBindBackup.effectFile, targetFx) == 0)
                        RemoveUiBindSavedUniform(cmd.varName);

                    runtime->reset_uniform_value(var);

                    // Check ui_bind & capture ALL uniform values BEFORE calling SyncUniformUiBind()
                    char bindProbe[64] = {};
                    size_t bindProbeLen = sizeof(bindProbe);
                    const bool hasUiBind =
                        runtime->get_annotation_string_from_uniform_variable(var, "ui_bind", bindProbe, &bindProbeLen) &&
                        bindProbe[0] != '\0';

                    if (hasUiBind)
                    {
                        if (!g_uiBindBackup.active || _stricmp(g_uiBindBackup.effectFile, targetFx) != 0)
                        {
                            g_uiBindBackup.savedCount = 0u;
                            strncpy_s(g_uiBindBackup.effectFile, sizeof(g_uiBindBackup.effectFile), targetFx, _TRUNCATE);
                        }
                        const uint32_t preCount  = CountAndCaptureUiBindUniforms(runtime, targetFx, true);
                        const uint64_t preHandle = var.handle;

                        if (SyncUniformUiBind(runtime, targetFx, var))
                        {
                            g_uiBindBackup.active            = true;
                            g_uiBindBackup.sawUnloaded       = false;
                            g_uiBindBackup.restoredOnce      = false;
                            g_uiBindBackup.elapsedFrames     = 0;
                            g_uiBindBackup.settleFrames      = 20;
                            g_uiBindBackup.prevUniformCount  = preCount;
                            g_uiBindBackup.prevTriggerHandle = preHandle;
                            strncpy_s(g_uiBindBackup.triggerVar, sizeof(g_uiBindBackup.triggerVar), cmd.varName, _TRUNCATE);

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
                        else
                        {
                            if (!g_uiBindBackup.restoredOnce && g_uiBindBackup.elapsedFrames == 0)
                                CancelPendingUiBindBackup();
                            needSnapshot = true;
                        }
                    }
                    else
                    {
                        needSnapshot = true;
                    }
                }
                else
                {
                    thisResult = 1u;
                }
                break;
            }

            case HCOMP_PCMD_RESET_ALL:
            {
                CancelPendingUiBindBackup();
                const char *fx = (cmd.effectFile[0] != '\0') ? cmd.effectFile : g_compInspectedEffect;
                if (fx[0] != '\0')
                {
                    // Collect handles first; never mutate preprocessor definitions inside enumerate_uniform_variables!
                    std::vector<effect_uniform_variable> toReset;
                    runtime->enumerate_uniform_variables(fx, [&toReset](effect_runtime *rt, effect_uniform_variable var) {
                        bool isHidden = false;
                        if (rt->get_annotation_bool_from_uniform_variable(var, "hidden", &isHidden, 1) && isHidden)
                            return;
                        char srcBuf[32] = {};
                        size_t srcLen = sizeof(srcBuf);
                        if (rt->get_annotation_string_from_uniform_variable(var, "source", srcBuf, &srcLen) && srcBuf[0] != '\0')
                            return;
                        toReset.push_back(var);
                    });

                    for (const effect_uniform_variable &var : toReset)
                        runtime->reset_uniform_value(var);
                    for (const effect_uniform_variable &var : toReset)
                        SyncUniformUiBind(runtime, fx, var);

                    needSnapshot = true;
                }
                else
                {
                    thisResult = 1u;
                }
                break;
            }

            case HCOMP_PCMD_SET_PERF_MODE:
            {
                const char *val = (cmd.arg0 != 0) ? "1" : "0";
                reshade::set_config_value(runtime, "GENERAL", "PerformanceMode", val);
                reshade::set_config_value(nullptr, "GENERAL", "PerformanceMode", val);
                TriggerCleanFullEffectReload(runtime);
                needSnapshot = true;
                break;
            }

            default:
                thisResult = 1u;
                break;
            }

            if (thisResult != 0u)
                cmdResult = thisResult;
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
        if (g_compParamDatView->magic != HCOMP_PDAT_MAGIC || g_compParamDatView->version != HCOMP_PDAT_VERSION)
            PublishComposerParamSnapshot(runtime, g_compParamLastCmdSeq, cmdResult);
        else
            PublishComposerParamAckOnly(g_compParamLastCmdSeq, cmdResult);
    }
}
