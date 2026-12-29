#pragma once

// ============================================================================
//  PER-FRAME UPDATE: CHANNELS 6, 7 & 9 (VERTPREV, STAGE DEPTH & PARTICLES)
// ============================================================================
static void UpdateVertPrevChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_vu.resolved || (g_vu.active.handle == 0 && (frameTick % 60u) == 56u))
        ResolveVertPrevUniforms(runtime);

    if (g_vu.active.handle == 0)
        return;

    if (g_vShmView == nullptr)
    {
        if ((frameTick % 60u) != 29u || !TryOpenVertPrevSharedMemory())
        {
            SetInt1(runtime, g_vu.active, 0);
            return;
        }
    }

    HVPBridgeDataV1 snap;
    if (TryReadSeqlock(g_vShmView, snap))
    {
        g_lastVertPrevSnap = snap;
        g_hasLastVertPrevSnap = true;
    }
    else if (g_hasLastVertPrevSnap)
    {
        snap = g_lastVertPrevSnap;
    }
    else
    {
        SetInt1(runtime, g_vu.active, 0);
        return;
    }

    if (snap.magic != HVP_IPC_MAGIC || snap.version != HVP_IPC_VERSION)
    {
        SetInt1(runtime, g_vu.active, 0);
        return;
    }

    if (snap.sequence != g_vLastSeq)
    {
        g_vLastSeq = snap.sequence;
        g_vStaleFrames = 0;
    }
    else if (g_vStaleFrames < 1000)
    {
        ++g_vStaleFrames;
    }

    const int32_t vpActive = (g_vStaleFrames < 90 && snap.active == 1u) ? 1 : 0;
    SetInt1(runtime, g_vu.active, vpActive);

    if (vpActive != 1)
        return;

    SetFloat4(runtime, g_vu.params0,
        SafeFloat(snap.params0[0], 0.0f, 3.0f, 0.0f),
        SafeFloat(snap.params0[1], -1.0f, 1.0f, 0.0f),
        SafeFloat(snap.params0[2], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.params0[3], 0.0f, 1.0f, 0.65f));
    SetFloat4(runtime, g_vu.params1,
        SafeFloat(snap.params1[0], 0.0f, 1.0f, 0.45f),
        SafeFloat(snap.params1[1], 0.45f, 1.0f, 1.0f),
        0.0f, 0.0f);
    SetInt4(runtime, g_vu.modesInt,
        SafeInt(snap.modesInt[0], 0, 2),
        SafeInt(snap.modesInt[1], 0, 6),
        SafeInt(snap.modesInt[2], 0, 1),
        0);
}

static void UpdateStageDepthChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_sdu.resolved || (g_sdu.active.handle == 0 && (frameTick % 60u) == 58u))
        ResolveStageDepthUniforms(runtime);

    if (g_sdu.active.handle == 0)
        return;

    if (g_sdShmView == nullptr)
    {
        if ((frameTick % 60u) != 31u || !TryOpenStageDepthSharedMemory())
        {
            SetInt1(runtime, g_sdu.active, 0);
            return;
        }
    }

    HSDBridgeDataV1 snap;
    if (TryReadSeqlock(g_sdShmView, snap))
    {
        g_lastStageDepthSnap = snap;
        g_hasLastStageDepthSnap = true;
    }
    else if (g_hasLastStageDepthSnap)
    {
        snap = g_lastStageDepthSnap;
    }
    else
    {
        SetInt1(runtime, g_sdu.active, 0);
        return;
    }

    if (snap.magic != HSD_IPC_MAGIC || snap.version != HSD_IPC_VERSION)
    {
        SetInt1(runtime, g_sdu.active, 0);
        return;
    }

    if (snap.sequence != g_sdLastSeq)
    {
        g_sdLastSeq = snap.sequence;
        g_sdStaleFrames = 0;
    }
    else if (g_sdStaleFrames < 1000)
    {
        ++g_sdStaleFrames;
    }

    const int32_t sdActive = (g_sdStaleFrames < 90 && snap.active == 1u) ? 1 : 0;
    SetInt1(runtime, g_sdu.active, sdActive);

    const int32_t backdropMode = SafeInt(snap.modesInt[0], 0, 1);
    snap.imagePathW[259] = L'\0';
    SyncStageTextureForChannel7(runtime, snap.imageSeq, snap.imagePathW, sdActive == 1, backdropMode == 0);

    if (sdActive != 1)
        return;

    uint32_t texW = 0, texH = 0, loadedSeq = 0;
    const bool hasTex = HasStageGpuTexture(texW, texH, loadedSeq);
    const float texAspect = (hasTex && texH > 0) ? (static_cast<float>(texW) / static_cast<float>(texH)) : 1.777778f;

    int32_t flags = (snap.modesInt[3] & 11); // bits 0..1 + bit 3 (IsOpticalStack); bit 2 reserved for HasGpuTex
    if (hasTex)
        flags |= 4; // bit 2 = HasGpuTex

    SetFloat4(runtime, g_sdu.depth0,
        SafeFloat(snap.depth0[0], 0.0f, 1.0f, 0.08f),
        SafeFloat(snap.depth0[1], 0.00015f, 0.25f, 0.005f),
        SafeFloat(snap.depth0[2], 0.0f, 1.0f, 1.0f),
        SafeFloat(snap.depth0[3], -3.0f, 3.0f, 0.0f));
    SetFloat4(runtime, g_sdu.transform0,
        SafeFloat(snap.transform0[0], 0.05f, 5.0f, 1.0f),
        SafeFloat(snap.transform0[1], -1.0f, 1.0f, 0.0f),
        SafeFloat(snap.transform0[2], -1.0f, 1.0f, 0.0f),
        SafeFloat(snap.transform0[3], -6.2832f, 6.2832f, 0.0f));
    SetFloat4(runtime, g_sdu.color0,
        SafeFloat(snap.color0[0], 0.0f, 1.0f, 0.14f),
        SafeFloat(snap.color0[1], 0.0f, 1.0f, 0.15f),
        SafeFloat(snap.color0[2], 0.0f, 1.0f, 0.17f),
        SafeFloat(snap.color0[3], 0.0f, 1.0f, 0.35f));
    SetFloat4(runtime, g_sdu.color1,
        texAspect,
        SafeFloat(snap.color1[1], 0.0f, 10.0f, 0.0f),
        SafeFloat(snap.color1[2], 0.0f, 1.0f, 0.25f),
        SafeFloat(snap.color1[3], 0.0f, 0.5f, 0.0f));
    SetFloat4(runtime, g_sdu.wrap0,
        SafeFloat(snap.wrap0[0], 0.0f, 1.0f, 0.0f),
        SafeFloat(snap.wrap0[1], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.wrap0[2], 0.0f, 1.0f, 0.35f),
        SafeFloat(snap.wrap0[3], 0.0f, 1.0f, 0.0f));
    SetInt4(runtime, g_sdu.modesInt,
        backdropMode,
        SafeInt(snap.modesInt[1], 0, 2),
        SafeInt(snap.modesInt[2], 0, 4),
        flags);
}

static void UpdateParticlesChannel(effect_runtime *runtime, uint32_t frameTick)
{
    if (!g_pu.resolved || (g_pu.active.handle == 0 && (frameTick % 60u) == 59u))
        ResolveParticlesUniforms(runtime);

    if (g_pu.active.handle == 0)
        return;

    if (g_pShmView == nullptr)
    {
        if ((frameTick % 60u) != 33u || !TryOpenParticlesSharedMemory())
        {
            SetInt1(runtime, g_pu.active, 0);
            return;
        }
    }

    HPBBridgeDataV1 snap;
    if (TryReadSeqlock(g_pShmView, snap))
    {
        g_lastParticlesSnap = snap;
        g_hasLastParticlesSnap = true;
    }
    else if (g_hasLastParticlesSnap)
    {
        snap = g_lastParticlesSnap;
    }
    else
    {
        SetInt1(runtime, g_pu.active, 0);
        return;
    }

    if (snap.magic != HPB_IPC_MAGIC || snap.version != HPB_IPC_VERSION)
    {
        SetInt1(runtime, g_pu.active, 0);
        return;
    }

    if (snap.sequence != g_pLastSeq)
    {
        g_pLastSeq = snap.sequence;
        g_pStaleFrames = 0;
    }
    else if (g_pStaleFrames < 1000)
    {
        ++g_pStaleFrames;
    }

    const int32_t pActive = (g_pStaleFrames < 90 && snap.active == 1u) ? 1 : 0;
    SetInt1(runtime, g_pu.active, pActive);

    const bool wantPng = (snap.modesInt[1] & 4) != 0;
    snap.imagePathW[259] = L'\0';
    SyncParticleTextureForChannel9(runtime, snap.imageSeq, snap.imagePathW, pActive == 1, wantPng);

    if (pActive != 1)
        return;

    int32_t flags = (snap.modesInt[1] & 47); // bits 0..3 + bit 5 (IsOpticalStack); bit 4 reserved for HasParticleGpuTex
    if (HasParticleGpuTexture())
        flags |= 16; // bit 4 = HasParticleGpuTex

    SetFloat4(runtime, g_pu.params0,
        SafeFloat(snap.params0[0], 0.0f, 1.0f, 0.65f),
        SafeFloat(snap.params0[1], 0.25f, 3.0f, 1.0f),
        SafeFloat(snap.params0[2], 0.0f, 4.0f, 1.0f),
        SafeFloat(snap.params0[3], -2.0f, 2.0f, 0.25f));
    SetFloat4(runtime, g_pu.params1,
        SafeFloat(snap.params1[0], 0.0f, 1.0f, 0.85f),
        SafeFloat(snap.params1[1], 0.0f, 2.5f, 0.45f),
        SafeFloat(snap.params1[2], -100000.0f, 100000.0f, 0.0f),
        SafeFloat(snap.params1[3], -100.0f, 100.0f, 0.0f));
    SetFloat4(runtime, g_pu.depth0,
        SafeFloat(snap.depth0[0], 0.0002f, 0.5f, 0.002f),
        SafeFloat(snap.depth0[1], 0.005f, 0.99f, 0.14f),
        SafeFloat(snap.depth0[2], 0.0005f, 0.1f, 0.004f),
        SafeFloat(snap.depth0[3], 0.0f, 1.0f, 0.85f));
    SetFloat4(runtime, g_pu.color0,
        SafeFloat(snap.color0[0], 0.0f, 1.0f, 1.0f),
        SafeFloat(snap.color0[1], 0.0f, 1.0f, 0.78f),
        SafeFloat(snap.color0[2], 0.0f, 1.0f, 0.86f),
        SafeFloat(snap.color0[3], 0.0f, 1.0f, 0.85f));
    SetFloat4(runtime, g_pu.optics0,
        SafeFloat(snap.optics0[0], 0.0002f, 0.95f, 0.003f),
        SafeFloat(snap.optics0[1], 0.0f, 3.0f, 1.0f),
        SafeFloat(snap.optics0[2], 0.0f, 1.0f, 0.65f),
        SafeFloat(snap.optics0[3], -0.5f, 0.5f, 0.0f));
    SetInt4(runtime, g_pu.modesInt,
        SafeInt(snap.modesInt[0], 0, 5),
        flags,
        SafeInt(snap.modesInt[2], 0, 2),
        SafeInt(snap.modesInt[3], -50000, 50000));
}
