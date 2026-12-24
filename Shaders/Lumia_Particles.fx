// ============================================================================
//  Lumia_Particles.fx  (@version v1.3.3)
//  Lumia Studio — 3D Depth-Aware Procedural & Custom PNG Particles (Channel 9)
//  Controlled live via /lumia (Stage & Framing -> Particles)
//  Modes:
//    - Procedural Shapes: Sakura, Snow, Fireflies/Embers, Sparkles, Dust, Rain
//    - Custom PNG Sprite (HS_PARTICLE_TEX): Any transparent PNG (Sakura Petal,
//      Angel Feather, Maple Leaf, Snowflake, Butterfly, Heart Bokeh, or your own!)
//  Features:
//    - 4-Layer 3D Depth Parallax with true character depth occlusion
//    - Per-Layer Optical CoC Bokeh Blur synced with Optics DoF (f-stop & Eye-AF!)
//    - Premultiplied-alpha 8-tap Poisson bokeh (zero dark edge halos!)
//    - GPose Time Freeze & Frame Scrubbing + Vertical GPose (±90°) support
// ============================================================================

#include "ReShade.fxh"

// Live GPU transparent PNG sprite dynamically bound by LumiaStudioBridge (Channel 9)
texture LumiaParticleTex : HS_PARTICLE_TEX;
sampler sLumiaParticleTex
{
    Texture   = LumiaParticleTex;
    AddressU  = CLAMP;
    AddressV  = CLAMP;
    MagFilter = LINEAR;
    MinFilter = LINEAR;
    MipFilter = LINEAR;
};

// ============================================================================
//  BRIDGE UNIFORMS (Channel 9 — LumiaParticles)
// ============================================================================
uniform int    HPB_Active   < hidden = true; > = 0;
uniform float4 HPB_Params0  < hidden = true; > = float4(0.65, 1.0, 1.0, 0.25);     // density, size, speed, windX
uniform float4 HPB_Params1  < hidden = true; > = float4(0.85, 0.45, 0.0, 0.0);     // opacity, glow, timeSec, seedOffset
uniform float4 HPB_Depth0   < hidden = true; > = float4(0.0012, 0.014, 0.00018, 0.75); // depthNear, depthFar, depthSoftness, fgBokeh
uniform float4 HPB_Color0   < hidden = true; > = float4(1.0, 0.78, 0.86, 0.85);    // tintR, tintG, tintB, colorVariation
uniform float4 HPB_Optics0  < hidden = true; > = float4(0.003, 1.0, 0.65, 0.0);    // focusDepth, dofCocScale, bgBokeh, stackShiftU
uniform int4   HPB_ModesInt < hidden = true; > = int4(0, 2, 0, 0);                 // particleType, flags (bit0=Add, bit1=DepthOcc, bit2=UsePng, bit3=SyncDof, bit4=HasGpuTex, bit5=IsOpticalStack), rotMode, stackShiftV_1e5

// ============================================================================
//  PROCEDURAL HASH & ANALYTIC SHAPES (FXC-SAFE)
// ============================================================================
float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float3 Hash23(float2 p)
{
    float n = Hash21(p);
    float m = Hash21(p + float2(19.19, 73.73));
    float k = Hash21(p + float2(41.11, 13.37));
    return float3(n, m, k);
}

float EvalParticleShape(float2 localP, int pType, float angle, float softness, float twinkle)
{
    float s = sin(angle);
    float c = cos(angle);
    float2 rp = float2(localP.x * c - localP.y * s, localP.x * s + localP.y * c);

    if (pType == 0) // Sakura Petal
    {
        float2 q = rp * float2(1.0, 1.45);
        float notch = smoothstep(0.0, 0.28, abs(q.x)) * 0.14 * smoothstep(0.0, 0.5, q.y);
        float d = length(q + float2(0.0, notch)) - 0.34;
        return smoothstep(softness, -0.06, d);
    }
    if (pType == 1) // Soft Snow
    {
        float d = length(rp);
        float core = smoothstep(0.32 + softness, 0.06, d);
        float halo = smoothstep(0.46 + softness, 0.14, d) * 0.45;
        return saturate(core + halo);
    }
    if (pType == 2) // Fireflies / Embers
    {
        float d = length(rp);
        float core = smoothstep(0.18 + softness * 0.5, 0.02, d);
        float glow = exp(-d * d * 18.0) * 0.85;
        return saturate((core + glow) * (0.65 + 0.35 * twinkle));
    }
    if (pType == 3) // Magical Sparkles
    {
        float2 a = abs(rp);
        float crossH = exp(-a.y * 28.0) * exp(-a.x * 4.5);
        float crossV = exp(-a.x * 28.0) * exp(-a.y * 4.5);
        float core   = exp(-dot(rp, rp) * 32.0);
        return saturate((crossH + crossV + core * 1.1) * (0.45 + 0.55 * twinkle));
    }
    if (pType == 4) // Cinematic Dust Motes
    {
        float d = length(rp);
        return smoothstep(0.44 + softness, 0.05, d) * 0.72;
    }

    // pType == 5: Dreamy Rain
    float2 rq = float2(rp.x * 5.8, rp.y * 0.52);
    float dRain = length(rq);
    return smoothstep(0.42 + softness * 0.4, 0.04, dRain) * 0.85;
}

// Premultiplied-alpha 8-tap optical bokeh disc sampler for transparent PNG sprites
// Keeps crisp 1-tap lookup on the focal plane and silky creamy bokeh when out of focus!
float4 SamplePngSpriteBokeh(float2 localP, float angle, float cocRadius)
{
    float s = sin(angle);
    float c = cos(angle);
    float2 rp = float2(localP.x * c - localP.y * s, localP.x * s + localP.y * c);
    float2 uv = rp + 0.5;

    float pad = clamp(cocRadius, 0.0, 0.14);
    if (uv.x < -pad || uv.x > 1.0 + pad || uv.y < -pad || uv.y > 1.0 + pad)
        return float4(0.0, 0.0, 0.0, 0.0);

    if (pad <= 0.008)
    {
        if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
            return float4(0.0, 0.0, 0.0, 0.0);
        return tex2Dlod(sLumiaParticleTex, float4(uv, 0.0, 0.0));
    }

    static const float2 kDisc[8] = {
        float2( 1.000,  0.000),
        float2( 0.707,  0.707),
        float2( 0.000,  1.000),
        float2(-0.707,  0.707),
        float2(-1.000,  0.000),
        float2(-0.707, -0.707),
        float2( 0.000, -1.000),
        float2( 0.707, -0.707)
    };

    float4 center = (uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0)
        ? tex2Dlod(sLumiaParticleTex, float4(uv, 0.0, 0.0))
        : float4(0.0, 0.0, 0.0, 0.0);

    float3 sumRgb = center.rgb * center.a * 0.20;
    float  sumA   = center.a * 0.20;

    [unroll]
    for (int i = 0; i < 8; i++)
    {
        float rScale = ((i & 1) == 0) ? pad : (pad * 0.56);
        float2 suv = uv + kDisc[i] * rScale;
        float inB = step(0.0, suv.x) * step(suv.x, 1.0) * step(0.0, suv.y) * step(suv.y, 1.0);
        float4 tap = tex2Dlod(sLumiaParticleTex, float4(saturate(suv), 0.0, 0.0)) * inB;
        sumRgb += tap.rgb * tap.a * 0.10;
        sumA   += tap.a * 0.10;
    }

    float3 outRgb = (sumA > 0.0005) ? (sumRgb / sumA) : float3(0.0, 0.0, 0.0);
    // Keep crisp opacity near focal plane while letting out-of-focus bokeh edges stay silky soft
    float coreBoost = lerp(1.25, 1.0, saturate(cocRadius * 12.0));
    float solidAlpha = saturate(sumA * coreBoost);
    return float4(outRgb, solidAlpha);
}

float4 PS_LumiaParticles(float4 vpos : SV_Position, float2 texcoord : TEXCOORD) : SV_Target
{
    float4 orig = tex2Dlod(ReShade::BackBuffer, float4(texcoord, 0.0, 0.0));
    [branch]
    if (HPB_Active != 1 || HPB_Params1.x <= 0.001 || HPB_Params0.x <= 0.001)
        return orig;

    float density    = saturate(HPB_Params0.x);
    float sizeScale  = clamp(HPB_Params0.y, 0.25, 3.0);
    float speed      = clamp(HPB_Params0.z, 0.0, 4.0);
    float windX      = clamp(HPB_Params0.w, -2.0, 2.0);

    float opacity    = saturate(HPB_Params1.x);
    float glowBoost  = clamp(HPB_Params1.y, 0.0, 2.5);
    float t          = HPB_Params1.z;
    float tMotion    = t * speed;
    float seedOff    = HPB_Params1.w;

    float depthNear  = clamp(HPB_Depth0.x, 0.0002, 0.5);
    float depthFar   = max(depthNear + 0.005, clamp(HPB_Depth0.y, 0.005, 0.99));
    float depthSoft  = clamp(HPB_Depth0.z, 0.00005, 0.02);
    float fgBokeh    = saturate(HPB_Depth0.w);

    float3 tintCol   = saturate(HPB_Color0.rgb);
    float colVar     = saturate(HPB_Color0.a);

    float focusDepth  = clamp(HPB_Optics0.x, 0.0002, 0.95);
    float dofCocScale = clamp(HPB_Optics0.y, 0.0, 3.0);
    float bgBokeh     = saturate(HPB_Optics0.z);
    float stackShiftU = clamp(HPB_Optics0.w, -0.5, 0.5);

    int pType        = clamp(HPB_ModesInt.x, 0, 5);
    int flags        = HPB_ModesInt.y;
    int rotMode      = clamp(HPB_ModesInt.z, 0, 2);
    float stackShiftV = clamp(float(HPB_ModesInt.w) * 0.00001, -0.5, 0.5);

    bool useAdditive    = (flags & 1) != 0;
    bool depthOcclude   = (flags & 2) != 0;
    bool usePngSprite   = ((flags & 4) != 0) && ((flags & 16) != 0);
    bool syncDof        = (flags & 8) != 0;
    bool isOpticalStack = (flags & 32) != 0;

    float sceneDepth = 1.0;
    float dL = 1.0;
    float dR = 1.0;
    float dU = 1.0;
    float dD = 1.0;
    [branch]
    if (depthOcclude)
    {
        float2 px = ReShade::PixelSize;
        sceneDepth = ReShade::GetLinearizedDepth(texcoord);
        dL = ReShade::GetLinearizedDepth(texcoord + float2(-px.x,  0.0));
        dR = ReShade::GetLinearizedDepth(texcoord + float2( px.x,  0.0));
        dU = ReShade::GetLinearizedDepth(texcoord + float2( 0.0, -px.y));
        dD = ReShade::GetLinearizedDepth(texcoord + float2( 0.0,  px.y));
    }

    float aspect = (rotMode == 0) ? (BUFFER_WIDTH * BUFFER_RCP_HEIGHT) : (BUFFER_HEIGHT * BUFFER_RCP_WIDTH);

    // 4 3D Depth Parallax Layers (0 = Foreground close to lens, 1 = Focal plane, 2-3 = Background)
    static const float kLayerGrid[4]  = { 5.8, 10.0, 15.5, 22.5 };
    static const float kLayerDepth[4] = { 0.08, 0.34, 0.66, 0.95 };
    static const float kLayerAlpha[4] = { 1.00, 1.00, 0.98, 0.94 };

    float3 accColor = float3(0.0, 0.0, 0.0);
    float  accAlpha = 0.0;
    float3 addColor = float3(0.0, 0.0, 0.0);

    [loop]
    for (int L = 0; L < 4; L++)
    {
        float layerFrac  = kLayerDepth[L];
        float layerDepth = lerp(depthNear, depthFar, layerFrac);

        float visMask = 1.0;
        [branch]
        if (depthOcclude)
        {
            float lo = layerDepth - depthSoft * 0.25;
            float hi = layerDepth + depthSoft;
            float m0 = smoothstep(lo, hi, sceneDepth);
            float m1 = smoothstep(lo, hi, dL);
            float m2 = smoothstep(lo, hi, dR);
            float m3 = smoothstep(lo, hi, dU);
            float m4 = smoothstep(lo, hi, dD);
            visMask = m0 * 0.44 + (m1 + m2 + m3 + m4) * 0.14;
        }

        if (visMask > 0.001)
        {
            float2 layerTc = texcoord;
            [branch]
            if (isOpticalStack && syncDof)
            {
                // Thin-lens aperture parallax shift matching StackedDofController's physical camera offset:
                // Zero shift at focusDepth (sharp); foreground & background layers accumulate into true bokeh!
                float parallax = clamp(1.0 - (focusDepth / max(layerDepth, 0.0002)), -2.5, 1.0);
                float sideGain = (layerDepth < focusDepth) ? lerp(0.25, 1.35, fgBokeh) : lerp(0.25, 1.35, bgBokeh);
                layerTc = texcoord - float2(stackShiftU, stackShiftV) * (parallax * sideGain);
            }

            float2 uv = layerTc;
            [branch]
            if (rotMode == 1)
                uv = float2(1.0 - layerTc.y, layerTc.x);
            else if (rotMode == 2)
                uv = float2(layerTc.y, 1.0 - layerTc.x);
            float2 aspectUV = float2(uv.x * aspect, uv.y);

            float gridScale = kLayerGrid[L] / max(sizeScale, 0.25);

            float fallDir = 1.0;
            [branch]
            if (!usePngSprite)
            {
                if (pType == 2) fallDir = -0.35;
                else if (pType == 3) fallDir = -0.10;
                else if (pType == 4) fallDir =  0.08;
                else if (pType == 5) fallDir =  3.40;
            }

            float layerSpeed = (0.35 + (1.0 - layerFrac) * 0.75) * speed;
            float2 drift = float2(-windX * 0.55 * layerSpeed * t, -fallDir * 0.42 * layerSpeed * t);
            if (!usePngSprite && pType == 5)
                drift.x = -windX * 0.90 * layerSpeed * t;

            // Compute realistic per-layer Optical Circle of Confusion (CoC) blur radius!
            float coc = 0.0;
            if (isOpticalStack && syncDof)
            {
                // Multi-frame Optical Stack accumulates true physical bokeh via per-layer aperture parallax
                coc = 0.0;
            }
            else if (syncDof)
            {
                // Thin-lens CoC proportional to |layerDepth - focusDepth| / layerDepth
                float relDiff = abs(layerDepth - focusDepth) / max(layerDepth + 0.001, 0.002);
                float sideWeight = (layerDepth < focusDepth) ? (0.45 + fgBokeh * 0.85) : (0.25 + bgBokeh * 0.65);
                coc = clamp(relDiff * 0.055 * dofCocScale * sideWeight, 0.0, 0.135);
            }
            else
            {
                // Manual foreground/background bokeh falloff
                float fgFactor = saturate(1.0 - layerFrac * 1.6);
                float bgFactor = saturate((layerFrac - 0.45) * 1.6);
                coc = clamp(fgFactor * fgBokeh * 0.11 + bgFactor * bgBokeh * 0.06, 0.0, 0.135);
            }

            // 2x2 neighborhood evaluation guarantees zero grid-box clipping at any sizeScale or bokeh radius
            float2 pGrid    = (aspectUV + float2(seedOff * (0.37 + L * 0.21), seedOff * (0.53 + L * 0.17))) * gridScale + drift;
            float2 baseCell = floor(pGrid - 0.5);
            float  bound    = 0.52 + coc;
            float  wobbleAmt = (!usePngSprite && pType == 5) ? 0.02 : 0.14;
            float  cocBlend  = saturate(coc * 12.0);

            [unroll]
            for (int dy = 0; dy <= 1; dy++)
            {
                [unroll]
                for (int dx = 0; dx <= 1; dx++)
                {
                    float2 cellId = baseCell + float2(float(dx), float(dy));
                    float2 relUv  = pGrid - (cellId + 0.5);
                    float3 rnd    = Hash23(cellId + float2(L * 31.7, L * 17.3));
                    float  spawnMask = step(1.0 - density, rnd.x);

                    if (spawnMask >= 0.5)
                    {
                        float flutterPhase = tMotion * (1.2 + rnd.y * 1.8) + rnd.z * 6.2831;
                        float2 jitter = float2(
                            (rnd.y - 0.5) * 0.42 + sin(flutterPhase) * wobbleAmt,
                            (rnd.z - 0.5) * 0.42 + cos(flutterPhase * 0.85) * (wobbleAmt * 0.75));

                        float pSize = 0.58 + rnd.y * 0.42;
                        float2 localP = (relUv - jitter) / max(pSize, 0.15);

                        if (abs(localP.x) <= bound && abs(localP.y) <= bound)
                        {
                            float angle = (!usePngSprite && pType == 5)
                                ? atan2(windX * 0.63025, 1.0)
                                : (rnd.z * 6.2831 + tMotion * (rnd.y - 0.5) * 1.8);

                            float3 pCol = tintCol;
                            float w = 0.0;

                            [branch]
                            if (usePngSprite)
                            {
                                float4 sp = SamplePngSpriteBokeh(localP, angle, coc);
                                pCol = sp.rgb * lerp(float3(1.0, 1.0, 1.0), tintCol, 0.35) * lerp(1.0, 0.85 + 0.30 * rnd.z, colVar);
                                // Boost near-opaque PNG interiors only near focal plane; preserve soft bokeh alpha when blurred
                                float spriteA = lerp(smoothstep(0.0, 0.88, sp.a), sp.a, cocBlend);
                                w = spriteA * visMask * kLayerAlpha[L];
                            }
                            else
                            {
                                float softness = clamp(0.05 + coc * 2.2, 0.05, 0.32);
                                float twinkle  = 0.5 + 0.5 * sin(tMotion * (2.6 + rnd.y * 4.0) + rnd.z * 12.56);
                                float shape = EvalParticleShape(localP, pType, angle, softness, twinkle);
                                w = shape * visMask * kLayerAlpha[L];

                                pCol = tintCol * lerp(1.0, 0.78 + 0.44 * rnd.z, colVar);
                                if (pType == 0)
                                    pCol = lerp(pCol, float3(1.0, 0.96, 0.98), rnd.y * 0.45 * colVar);
                                else if (pType == 2)
                                    pCol = lerp(pCol, float3(1.0, 0.92, 0.65), rnd.y * 0.50 * colVar);
                            }

                            [branch]
                            if (useAdditive)
                            {
                                addColor += pCol * w;
                                accAlpha  = saturate(accAlpha + w);
                            }
                            else
                            {
                                float remain = saturate(1.0 - accAlpha);
                                accColor += remain * pCol * w;
                                accAlpha += remain * w;
                            }
                        }
                    }
                }
            }
        }
    }

    [branch]
    if (useAdditive)
    {
        if (accAlpha <= 0.0005)
            return orig;
        float3 outRgb = saturate(orig.rgb + addColor * opacity * (1.0 + glowBoost));
        return float4(outRgb, orig.a);
    }

    float finalAlpha = saturate(accAlpha * opacity);
    if (finalAlpha <= 0.0005)
        return orig;

    float3 particleRgb = (accAlpha > 0.0001) ? (accColor / accAlpha) : tintCol;
    particleRgb *= (1.0 + glowBoost * 0.85);

    float3 outRgb = lerp(orig.rgb, saturate(particleRgb), finalAlpha);
    return float4(outRgb, orig.a);
}

technique Lumia_Particles
<
    ui_label = "Lumia 3D Particles (v1.3.3)";
    ui_tooltip = "Depth-aware procedural & custom PNG GPose particles with Optical DoF CoC bokeh driven live by Lumia Studio (/lumia).";
>
{
    pass
    {
        VertexShader = PostProcessVS;
        PixelShader  = PS_LumiaParticles;
    }
}
