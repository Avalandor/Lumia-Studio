#pragma once

// ============================================================================
//  PRESENT CALLBACK - STATUS REPORTING & 1-CLICK ENABLE FOR ALL 6 CHANNELS
// ============================================================================
static uint32_t g_cachedMixMatchConflicts = 0u;
static bool     g_hasScannedConflicts     = false;

static bool ContainsCaseInsensitive(const char *haystack, const char *needle)
{
    if (haystack == nullptr || needle == nullptr || needle[0] == '\0')
        return false;
    for (const char *p = haystack; *p != '\0'; ++p)
    {
        const char *a = p;
        const char *b = needle;
        while (*a != '\0' && *b != '\0')
        {
            char ca = (*a >= 'a' && *a <= 'z') ? static_cast<char>(*a - 32) : *a;
            char cb = (*b >= 'a' && *b <= 'z') ? static_cast<char>(*b - 32) : *b;
            if (ca != cb) break;
            ++a;
            ++b;
        }
        if (*b == '\0')
            return true;
    }
    return false;
}

static uint32_t ScanActiveMixMatchConflicts(effect_runtime *runtime)
{
    struct ScanCtx
    {
        uint32_t flags = 0u;
        bool     seenExtColorBeforeLumia = false;
        bool     seenLumiaColor = false;
        bool     seenLumiaVertical = false;
    } ctx;

    runtime->enumerate_techniques(nullptr, [&ctx](effect_runtime *rt, effect_technique tech) {
        if (!rt->get_technique_state(tech))
            return;

        char nameBuf[128] = {};
        size_t nameLen = sizeof(nameBuf);
        rt->get_technique_name(tech, nameBuf, &nameLen);
        nameBuf[sizeof(nameBuf) - 1] = '\0';
        if (nameBuf[0] == '\0')
            return;

        char fxBuf[128] = {};
        size_t fxLen = sizeof(fxBuf);
        rt->get_technique_effect_name(tech, fxBuf, &fxLen);
        fxBuf[sizeof(fxBuf) - 1] = '\0';

        const bool isLumia = ContainsCaseInsensitive(nameBuf, "LUMIA_");

        if (ctx.seenLumiaVertical && !isLumia)
            ctx.flags |= (1u << 4); // VerticalPreviewNotLast

        if (isLumia)
        {
            if (ContainsCaseInsensitive(nameBuf, "LUMIA_COLORSTUDIO"))
            {
                ctx.seenLumiaColor = true;
                if (ctx.seenExtColorBeforeLumia)
                    ctx.flags |= (1u << 3); // ExternalColorAboveLumia
            }
            else if (ContainsCaseInsensitive(nameBuf, "LUMIA_VERTICALPREVIEW"))
            {
                ctx.seenLumiaVertical = true;
            }
            return;
        }

        if (ContainsCaseInsensitive(nameBuf, "KEEPUI") ||
            ContainsCaseInsensitive(nameBuf, "UIMASK") ||
            ContainsCaseInsensitive(nameBuf, "RESTOREUI"))
        {
            ctx.flags |= (1u << 0); // ExternalKeepUi
        }
        else if (ContainsCaseInsensitive(nameBuf, "ADOF") ||
                 ContainsCaseInsensitive(nameBuf, "CINEMATICDOF") ||
                 ContainsCaseInsensitive(nameBuf, "QUINT_DOF") ||
                 ContainsCaseInsensitive(nameBuf, "MAGICDOF") ||
                 ContainsCaseInsensitive(nameBuf, "MATSODOF") ||
                 ContainsCaseInsensitive(nameBuf, "RINGDOF") ||
                 ContainsCaseInsensitive(nameBuf, "GP65CJ042DOF") ||
                 ContainsCaseInsensitive(nameBuf, "MARTYMCFLY") ||
                 ContainsCaseInsensitive(nameBuf, "MARTYSMODS_DOF") ||
                 ContainsCaseInsensitive(nameBuf, "DEPTHOFFIELD") ||
                 ContainsCaseInsensitive(nameBuf, "FOCALDOF") ||
                 ContainsCaseInsensitive(nameBuf, "LIGHTDOF") ||
                 ContainsCaseInsensitive(nameBuf, "PIRATE_DEPTH_DOF") ||
                 ContainsCaseInsensitive(nameBuf, "DEPTHSHARPENSTATICDOF") ||
                 ContainsCaseInsensitive(fxBuf,   "DEPTHOFFIELD") ||
                 ContainsCaseInsensitive(fxBuf,   "QUINT_DOF") ||
                 ContainsCaseInsensitive(fxBuf,   "FOCALDOF") ||
                 ContainsCaseInsensitive(fxBuf,   "LIGHTDOF") ||
                 ContainsCaseInsensitive(fxBuf,   "PIRATE_DEPTH_DOF") ||
                 _stricmp(fxBuf, "DOF.fx") == 0)
        {
            ctx.flags |= (1u << 1); // ExternalDof
        }
        else if (ContainsCaseInsensitive(nameBuf, "VERTICALPREVIEW"))
        {
            ctx.flags |= (1u << 2); // ExternalVerticalPreview
        }

        if (!ctx.seenLumiaColor &&
            (ContainsCaseInsensitive(nameBuf, "LUT") ||
             ContainsCaseInsensitive(nameBuf, "LIGHTROOM") ||
             ContainsCaseInsensitive(nameBuf, "CURVES") ||
             ContainsCaseInsensitive(nameBuf, "PD80_") ||
             ContainsCaseInsensitive(nameBuf, "SELECTIVE_COLOR") ||
             ContainsCaseInsensitive(nameBuf, "TECHNICOLOR")))
        {
            ctx.seenExtColorBeforeLumia = true;
        }
    });

    return ctx.flags;
}

static void UpdateChannelsPresentStatus(effect_runtime *runtime, uint32_t presentTick)
{
    if (!g_u.resolved || (g_u.technique.handle == 0 && (presentTick % 60u) == 0u))
        ResolveStudioUniforms(runtime);
    if (!g_cu.resolved || (g_cu.technique.handle == 0 && (presentTick % 60u) == 15u))
        ResolveColorUniforms(runtime);
    if (!g_ou.resolved || (g_ou.technique.handle == 0 && (presentTick % 60u) == 30u))
        ResolveOpticsUniforms(runtime);
    if (!g_gu.resolved || (g_gu.technique.handle == 0 && (presentTick % 60u) == 45u))
        ResolveSsgiUniforms(runtime);
    if (!g_ru.resolved || (g_ru.technique.handle == 0 && (presentTick % 60u) == 52u))
        ResolveGodRaysUniforms(runtime);
    if (!g_vu.resolved || (g_vu.technique.handle == 0 && (presentTick % 60u) == 56u))
        ResolveVertPrevUniforms(runtime);
    if (!g_sdu.resolved || (g_sdu.technique.handle == 0 && (presentTick % 60u) == 58u))
        ResolveStageDepthUniforms(runtime);
    if (!g_pu.resolved || (g_pu.technique.handle == 0 && (presentTick % 60u) == 59u))
        ResolveParticlesUniforms(runtime);

    if (g_shmView == nullptr && (presentTick % 30u) == 1u)
        TryOpenSharedMemory();
    if (g_cShmView == nullptr && (presentTick % 30u) == 16u)
        TryOpenColorSharedMemory();
    if (g_oShmView == nullptr && (presentTick % 30u) == 21u)
        TryOpenOpticsSharedMemory();
    if (g_gShmView == nullptr && (presentTick % 30u) == 26u)
        TryOpenSsgiSharedMemory();
    if (g_rShmView == nullptr && (presentTick % 30u) == 28u)
        TryOpenGodRaysSharedMemory();
    if (g_vShmView == nullptr && (presentTick % 30u) == 29u)
        TryOpenVertPrevSharedMemory();
    if (g_sdShmView == nullptr && (presentTick % 30u) == 27u)
        TryOpenStageDepthSharedMemory();
    if (g_pShmView == nullptr && (presentTick % 30u) == 25u)
        TryOpenParticlesSharedMemory();

    bool effectsOn = runtime->get_effects_state();

    // --- Channel 1 (StudioLight) Status & 1-Click Enable ---
    uint32_t studioShaderState = 0;
    if (g_u.technique.handle != 0)
        studioShaderState = runtime->get_technique_state(g_u.technique) ? 2u : 1u;

    if (g_shmView != nullptr)
    {
        HSBridgeDataV4 snap;
        if (TryReadSeqlock(g_shmView, snap) && snap.magic == HS_IPC_MAGIC && snap.version == HS_IPC_VERSION)
        {
            if (!g_hasInitEnableReq)
            {
                g_hasInitEnableReq = true;
                g_lastEnableReqSeq = snap.requestEnableSeq;
            }
            else if (snap.requestEnableSeq != g_lastEnableReqSeq)
            {
                g_lastEnableReqSeq = snap.requestEnableSeq;
                if (snap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_u.technique.handle != 0 && studioShaderState == 1u)
                    {
                        runtime->set_technique_state(g_u.technique, true);
                        studioShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_statusView == nullptr && (presentTick % 30u) == 1u)
        TryOpenStatusMemory();

    if (!g_hasScannedConflicts || (presentTick % 240u) == 15u)
    {
        g_cachedMixMatchConflicts = effectsOn ? ScanActiveMixMatchConflicts(runtime) : 0u;
        g_hasScannedConflicts = true;
    }

    if (g_statusView != nullptr)
    {
        HSBridgeStatusV1 st;
        st.magic           = HS_STATUS_MAGIC;
        st.version         = HS_STATUS_VERSION;
        st.bridgeHeartbeat = ++g_statusHeartbeat;
        st.shaderState     = studioShaderState;
        st.effectsEnabled  = effectsOn ? 1u : 0u;
        st.bridgeVersion   = HS_BRIDGE_VERSION;
        st.hasUniforms     = (g_u.active.handle != 0) ? 1u : 0u;
        st.pad             = g_cachedMixMatchConflicts;
        std::memcpy(g_statusView, &st, sizeof(HSBridgeStatusV1));
    }

    // --- Channel 2 (ColorStudio) Status & 1-Click Enable ---
    uint32_t colorShaderState = 0;
    if (g_cu.technique.handle != 0)
        colorShaderState = runtime->get_technique_state(g_cu.technique) ? 2u : 1u;

    if (g_cShmView != nullptr)
    {
        HCBridgeDataV1 csnap;
        if (TryReadSeqlock(g_cShmView, csnap) && csnap.magic == HC_IPC_MAGIC && csnap.version == HC_IPC_VERSION)
        {
            if (!g_cHasInitEnableReq)
            {
                g_cHasInitEnableReq = true;
                g_cLastEnableReqSeq = csnap.requestEnableSeq;
            }
            else if (csnap.requestEnableSeq != g_cLastEnableReqSeq)
            {
                g_cLastEnableReqSeq = csnap.requestEnableSeq;
                if (csnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_cu.technique.handle != 0 && colorShaderState == 1u)
                    {
                        runtime->set_technique_state(g_cu.technique, true);
                        colorShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_cStatusView == nullptr && (presentTick % 30u) == 16u)
        TryOpenColorStatusMemory();

    if (g_cStatusView != nullptr)
    {
        HCBridgeStatusV1 cst;
        cst.magic           = HC_STATUS_MAGIC;
        cst.version         = HC_STATUS_VERSION;
        cst.bridgeHeartbeat = ++g_cStatusHeartbeat;
        cst.shaderState     = colorShaderState;
        cst.effectsEnabled  = effectsOn ? 1u : 0u;
        cst.bridgeVersion   = HS_BRIDGE_VERSION;
        cst.hasUniforms     = (g_cu.active.handle != 0) ? 1u : 0u;
        cst.pad             = 0u;
        std::memcpy(g_cStatusView, &cst, sizeof(HCBridgeStatusV1));
    }

    // --- Channel 3 (OpticsDOF) Status & 1-Click Enable ---
    uint32_t opticsShaderState = 0;
    if (g_ou.technique.handle != 0)
        opticsShaderState = runtime->get_technique_state(g_ou.technique) ? 2u : 1u;

    if (g_oShmView != nullptr)
    {
        HOBridgeDataV1 osnap;
        if (TryReadSeqlock(g_oShmView, osnap) && osnap.magic == HO_IPC_MAGIC && osnap.version == HO_IPC_VERSION)
        {
            if (!g_oHasInitEnableReq)
            {
                g_oHasInitEnableReq = true;
                g_oLastEnableReqSeq = osnap.requestEnableSeq;
            }
            else if (osnap.requestEnableSeq != g_oLastEnableReqSeq)
            {
                g_oLastEnableReqSeq = osnap.requestEnableSeq;
                if (osnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_ou.technique.handle != 0 && opticsShaderState == 1u)
                    {
                        runtime->set_technique_state(g_ou.technique, true);
                        opticsShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_oStatusView == nullptr && (presentTick % 30u) == 21u)
        TryOpenOpticsStatusMemory();

    if (g_oStatusView != nullptr)
    {
        HOBridgeStatusV1 ost;
        ost.magic           = HO_STATUS_MAGIC;
        ost.version         = HO_STATUS_VERSION;
        ost.bridgeHeartbeat = ++g_oStatusHeartbeat;
        ost.shaderState     = opticsShaderState;
        ost.effectsEnabled  = effectsOn ? 1u : 0u;
        ost.bridgeVersion   = HS_BRIDGE_VERSION;
        ost.hasUniforms     = (g_ou.active.handle != 0) ? 1u : 0u;
        ost.pad             = 0u;
        std::memcpy(g_oStatusView, &ost, sizeof(HOBridgeStatusV1));
    }

    // --- Channel 4 (SSGI Studio) Status & 1-Click Enable ---
    uint32_t ssgiShaderState = 0;
    if (g_gu.technique.handle != 0)
        ssgiShaderState = runtime->get_technique_state(g_gu.technique) ? 2u : 1u;

    if (g_gShmView != nullptr)
    {
        HGBridgeDataV1 gsnap;
        if (TryReadSeqlock(g_gShmView, gsnap) && gsnap.magic == HG_IPC_MAGIC && gsnap.version == HG_IPC_VERSION)
        {
            if (!g_gHasInitEnableReq)
            {
                g_gHasInitEnableReq = true;
                g_gLastEnableReqSeq = gsnap.requestEnableSeq;
            }
            else if (gsnap.requestEnableSeq != g_gLastEnableReqSeq)
            {
                g_gLastEnableReqSeq = gsnap.requestEnableSeq;
                if (gsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_gu.technique.handle != 0 && ssgiShaderState == 1u)
                    {
                        runtime->set_technique_state(g_gu.technique, true);
                        ssgiShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_gStatusView == nullptr && (presentTick % 30u) == 26u)
        TryOpenSsgiStatusMemory();

    if (g_gStatusView != nullptr)
    {
        HGBridgeStatusV1 gst;
        gst.magic           = HG_STATUS_MAGIC;
        gst.version         = HG_STATUS_VERSION;
        gst.bridgeHeartbeat = ++g_gStatusHeartbeat;
        gst.shaderState     = ssgiShaderState;
        gst.effectsEnabled  = effectsOn ? 1u : 0u;
        gst.bridgeVersion   = HS_BRIDGE_VERSION;
        gst.hasUniforms     = (g_gu.active.handle != 0) ? 1u : 0u;
        gst.pad             = 0u;
        std::memcpy(g_gStatusView, &gst, sizeof(HGBridgeStatusV1));
    }

    // --- Channel 5 (GodRays) Status & 1-Click Enable ---
    uint32_t godRaysShaderState = 0;
    if (g_ru.technique.handle != 0)
        godRaysShaderState = runtime->get_technique_state(g_ru.technique) ? 2u : 1u;

    if (g_rShmView != nullptr)
    {
        HGRBridgeDataV1 rsnap;
        if (TryReadSeqlock(g_rShmView, rsnap) && rsnap.magic == HGR_IPC_MAGIC && rsnap.version == HGR_IPC_VERSION)
        {
            if (!g_rHasInitEnableReq)
            {
                g_rHasInitEnableReq = true;
                g_rLastEnableReqSeq = rsnap.requestEnableSeq;
            }
            else if (rsnap.requestEnableSeq != g_rLastEnableReqSeq)
            {
                g_rLastEnableReqSeq = rsnap.requestEnableSeq;
                if (rsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_ru.technique.handle != 0 && godRaysShaderState == 1u)
                    {
                        runtime->set_technique_state(g_ru.technique, true);
                        godRaysShaderState = 2u;
                    }
                }
            }

            if (!g_hasInitReloadReq)
            {
                g_hasInitReloadReq = true;
                g_lastReloadReqSeq = rsnap.requestReloadSeq;
            }
            else if (rsnap.requestReloadSeq != g_lastReloadReqSeq)
            {
                g_lastReloadReqSeq = rsnap.requestReloadSeq;
                const uint32_t seqLow = rsnap.requestReloadSeq & 0xFFFFu;
                if (seqLow != 0u)
                {
                    const bool forceFull = (rsnap.requestReloadSeq & 0x01000000u) != 0u;
                    uint32_t targetMask = (rsnap.requestReloadSeq >> 16) & 0xFFu;
                    if (targetMask == 0u)
                        targetMask = 0xFFu; // Default: all 8 Lumia core shaders

                    static constexpr const char *kCoreEffectNames[8] = {
                        "Lumia_StudioLight.fx",
                        "Lumia_ColorStudio.fx",
                        "Lumia_OpticsDOF.fx",
                        "Lumia_SSGI_Studio.fx",
                        "Lumia_GodRays.fx",
                        "Lumia_VerticalPreview.fx",
                        "Lumia_StageDepth.fx",
                        "Lumia_Particles.fx",
                    };
                    const bool coreLoaded[8] = {
                        g_u.technique.handle   != 0,
                        g_cu.technique.handle  != 0,
                        g_ou.technique.handle  != 0,
                        g_gu.technique.handle  != 0,
                        g_ru.technique.handle  != 0,
                        g_vu.technique.handle  != 0,
                        g_sdu.technique.handle != 0,
                        g_pu.technique.handle  != 0,
                    };

                    bool needFullReload = forceFull;
                    if (!needFullReload)
                    {
                        for (int i = 0; i < 8; ++i)
                        {
                            if ((targetMask & (1u << i)) != 0u && !coreLoaded[i])
                            {
                                needFullReload = true; // New/unloaded .fx requires full search-path scan
                                break;
                            }
                        }
                    }

                    if (needFullReload)
                    {
                        TriggerCleanFullEffectReload(runtime);
                    }
                    else
                    {
                        // Smart Fast Reload: scoped per-effect pulse preserves shader cache for all 100+ other shaders
                        for (int i = 0; i < 8; ++i)
                        {
                            if ((targetMask & (1u << i)) == 0u || !coreLoaded[i])
                                continue;
                            TriggerCleanScopedEffectReload(runtime, kCoreEffectNames[i]);
                        }
                    }
                }
            }
        }
    }

    if (g_rStatusView == nullptr && (presentTick % 30u) == 28u)
        TryOpenGodRaysStatusMemory();

    if (g_rStatusView != nullptr)
    {
        HGRBridgeStatusV1 rst;
        rst.magic                = HGR_STATUS_MAGIC;
        rst.version              = HGR_STATUS_VERSION;
        rst.bridgeHeartbeat      = ++g_rStatusHeartbeat;
        rst.shaderState          = godRaysShaderState;
        rst.effectsEnabled       = effectsOn ? 1u : 0u;
        rst.bridgeVersion        = HS_BRIDGE_VERSION;
        rst.hasUniforms          = (g_ru.active.handle != 0) ? 1u : 0u;
        rst.reloadCompletedCount = g_reloadCompletedCount.load(std::memory_order_acquire);
        std::memcpy(g_rStatusView, &rst, sizeof(HGRBridgeStatusV1));
    }

    // --- Channel 6 (Vertical Previewer) Status & 1-Click Auto-Enable ---
    uint32_t vpShaderState = 0;
    if (g_vu.technique.handle != 0)
        vpShaderState = runtime->get_technique_state(g_vu.technique) ? 2u : 1u;

    if (g_vShmView != nullptr)
    {
        HVPBridgeDataV1 vsnap;
        if (TryReadSeqlock(g_vShmView, vsnap) && vsnap.magic == HVP_IPC_MAGIC && vsnap.version == HVP_IPC_VERSION)
        {
            if (!g_vHasInitEnableReq)
            {
                g_vHasInitEnableReq = true;
                g_vLastEnableReqSeq = vsnap.requestEnableSeq;
            }
            else if (vsnap.requestEnableSeq != g_vLastEnableReqSeq)
            {
                g_vLastEnableReqSeq = vsnap.requestEnableSeq;
                if (vsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_vu.technique.handle != 0 && vpShaderState == 1u)
                    {
                        runtime->set_technique_state(g_vu.technique, true);
                        vpShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_vStatusView == nullptr && (presentTick % 30u) == 29u)
        TryOpenVertPrevStatusMemory();

    if (g_vStatusView != nullptr)
    {
        HVPBridgeStatusV1 vst;
        vst.magic           = HVP_STATUS_MAGIC;
        vst.version         = HVP_STATUS_VERSION;
        vst.bridgeHeartbeat = ++g_vStatusHeartbeat;
        vst.shaderState     = vpShaderState;
        vst.effectsEnabled  = effectsOn ? 1u : 0u;
        vst.bridgeVersion   = HS_BRIDGE_VERSION;
        vst.hasUniforms     = (g_vu.active.handle != 0) ? 1u : 0u;
        vst.pad             = 0u;
        std::memcpy(g_vStatusView, &vst, sizeof(HVPBridgeStatusV1));
    }

    // --- Channel 7 (Stage Depth) Status & 1-Click Auto-Enable ---
    uint32_t sdShaderState = 0;
    if (g_sdu.technique.handle != 0)
        sdShaderState = runtime->get_technique_state(g_sdu.technique) ? 2u : 1u;

    if (g_sdShmView != nullptr)
    {
        HSDBridgeDataV1 sdsnap;
        if (TryReadSeqlock(g_sdShmView, sdsnap) && sdsnap.magic == HSD_IPC_MAGIC && sdsnap.version == HSD_IPC_VERSION)
        {
            if (!g_sdHasInitEnableReq)
            {
                g_sdHasInitEnableReq = true;
                g_sdLastEnableReqSeq = sdsnap.requestEnableSeq;
            }
            else if (sdsnap.requestEnableSeq != g_sdLastEnableReqSeq)
            {
                g_sdLastEnableReqSeq = sdsnap.requestEnableSeq;
                if (sdsnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_sdu.technique.handle != 0 && sdShaderState == 1u)
                    {
                        runtime->set_technique_state(g_sdu.technique, true);
                        sdShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_sdStatusView == nullptr && (presentTick % 30u) == 27u)
        TryOpenStageDepthStatusMemory();

    if (g_sdStatusView != nullptr)
    {
        uint32_t tw = 0, th = 0, loadedSeq = 0;
        HasStageGpuTexture(tw, th, loadedSeq);

        HSDBridgeStatusV1 sdst;
        sdst.magic           = HSD_STATUS_MAGIC;
        sdst.version         = HSD_STATUS_VERSION;
        sdst.bridgeHeartbeat = ++g_sdStatusHeartbeat;
        sdst.shaderState     = sdShaderState;
        sdst.effectsEnabled  = effectsOn ? 1u : 0u;
        sdst.bridgeVersion   = HS_BRIDGE_VERSION;
        sdst.hasUniforms     = (g_sdu.active.handle != 0) ? 1u : 0u;
        sdst.texWidth        = tw;
        sdst.texHeight       = th;
        sdst.loadedImageSeq  = loadedSeq;
        std::memcpy(g_sdStatusView, &sdst, sizeof(HSDBridgeStatusV1));
    }

    // --- Channel 9 (3D Particles) Status & 1-Click Auto-Enable ---
    uint32_t pShaderState = 0;
    if (g_pu.technique.handle != 0)
        pShaderState = runtime->get_technique_state(g_pu.technique) ? 2u : 1u;

    if (g_pShmView != nullptr)
    {
        HPBBridgeDataV1 psnap;
        if (TryReadSeqlock(g_pShmView, psnap) && psnap.magic == HPB_IPC_MAGIC && psnap.version == HPB_IPC_VERSION)
        {
            if (!g_pHasInitEnableReq)
            {
                g_pHasInitEnableReq = true;
                g_pLastEnableReqSeq = psnap.requestEnableSeq;
            }
            else if (psnap.requestEnableSeq != g_pLastEnableReqSeq)
            {
                g_pLastEnableReqSeq = psnap.requestEnableSeq;
                if (psnap.requestEnableSeq != 0)
                {
                    if (!effectsOn) { runtime->set_effects_state(true); effectsOn = true; }
                    if (g_pu.technique.handle != 0 && pShaderState == 1u)
                    {
                        runtime->set_technique_state(g_pu.technique, true);
                        pShaderState = 2u;
                    }
                }
            }
        }
    }

    if (g_pStatusView == nullptr && (presentTick % 30u) == 25u)
        TryOpenParticlesStatusMemory();

    if (g_pStatusView != nullptr)
    {
        HPBBridgeStatusV1 pst;
        pst.magic           = HPB_STATUS_MAGIC;
        pst.version         = HPB_STATUS_VERSION;
        pst.bridgeHeartbeat = ++g_pStatusHeartbeat;
        pst.shaderState     = pShaderState;
        pst.effectsEnabled  = effectsOn ? 1u : 0u;
        pst.bridgeVersion   = HS_BRIDGE_VERSION;
        pst.hasUniforms     = (g_pu.active.handle != 0) ? 1u : 0u;
        pst.pad             = 0u;
        std::memcpy(g_pStatusView, &pst, sizeof(HPBBridgeStatusV1));
    }
}
