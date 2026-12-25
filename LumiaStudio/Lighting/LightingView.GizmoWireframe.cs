using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio;

public sealed partial class LightingView
{
    private static readonly Vector3[] WireframeGizmoPalette =
    [
        new(1.00f, 0.78f, 0.15f), // 0: Gold
        new(0.15f, 0.85f, 1.00f), // 1: Cyan
        new(1.00f, 0.25f, 0.85f), // 2: Magenta
        new(0.35f, 1.00f, 0.40f), // 3: Lime
        new(1.00f, 0.48f, 0.15f), // 4: Orange
        new(0.62f, 0.40f, 1.00f), // 5: Violet
        new(0.20f, 1.00f, 0.80f), // 6: Mint
        new(1.00f, 0.35f, 0.45f), // 7: Coral
        new(0.95f, 0.92f, 0.35f), // 8: Lemon
        new(0.45f, 0.72f, 1.00f), // 9: Sky
        new(1.00f, 0.60f, 0.80f), // 10: Rose
        new(0.65f, 1.00f, 0.55f), // 11: Pistachio
    ];

    /// <summary>
    /// Renders crisp 3D light wireframe gizmos for all 11 light types on CPU via ImGui BackgroundDrawList
    /// (0% GPU cost, sharper vectors at 4K/8K, and removes ~350 lines of per-pixel ray loops from Lumia_StudioLight.fx).
    /// </summary>
    private void DrawViewportLightWireframes(ImDrawListPtr dl, Vector2 vpPos, Vector2 vpSize)
    {
        if (!float.IsFinite(_cam.FovRad) || !float.IsFinite(_cam.Aspect)) return;
        float tanHalf = MathF.Tan(_cam.FovRad * 0.5f);
        float aspect = MathF.Max(_cam.Aspect, 0.1f);
        if (!float.IsFinite(tanHalf) || tanHalf <= 1e-4f) return;

        bool TryClipAndProject(Vector3 viewA, Vector3 viewB, out Vector2 sA, out Vector2 sB)
        {
            if (!float.IsFinite(viewA.X) || !float.IsFinite(viewA.Y) || !float.IsFinite(viewA.Z) ||
                !float.IsFinite(viewB.X) || !float.IsFinite(viewB.Y) || !float.IsFinite(viewB.Z))
            {
                sA = sB = Vector2.Zero;
                return false;
            }

            const float zNear = 0.12f;
            if (viewA.Z <= zNear && viewB.Z <= zNear)
            {
                sA = sB = Vector2.Zero;
                return false;
            }
            if (viewA.Z < zNear)
            {
                float t = (zNear - viewA.Z) / MathF.Max(viewB.Z - viewA.Z, 1e-4f);
                viewA = Vector3.Lerp(viewA, viewB, t);
            }
            else if (viewB.Z < zNear)
            {
                float t = (zNear - viewB.Z) / MathF.Max(viewA.Z - viewB.Z, 1e-4f);
                viewB = Vector3.Lerp(viewB, viewA, t);
            }

            float invA = 1f / (tanHalf * viewA.Z);
            float invB = 1f / (tanHalf * viewB.Z);
            sA = new Vector2(
                vpPos.X + ((viewA.X * (invA / aspect)) * 0.5f + 0.5f) * vpSize.X,
                vpPos.Y + ((-viewA.Y * invA) * 0.5f + 0.5f) * vpSize.Y);
            sB = new Vector2(
                vpPos.X + ((viewB.X * (invB / aspect)) * 0.5f + 0.5f) * vpSize.X,
                vpPos.Y + ((-viewB.Y * invB) * 0.5f + 0.5f) * vpSize.Y);
            return float.IsFinite(sA.X) && float.IsFinite(sA.Y)
                && float.IsFinite(sB.X) && float.IsFinite(sB.Y);
        }

        void AddSegView(Vector3 vA, Vector3 vB, uint col, float thickness)
        {
            if (TryClipAndProject(vA, vB, out var sA, out var sB))
                dl.AddLine(sA, sB, col, thickness);
        }

        static void BuildChordBasis(Vector3 axis, out Vector3 u, out Vector3 v)
        {
            if (!float.IsFinite(axis.X) || !float.IsFinite(axis.Y) || !float.IsFinite(axis.Z) || axis.LengthSquared() <= 1e-12f)
            {
                u = Vector3.UnitX;
                v = Vector3.UnitY;
                return;
            }
            Vector3 upRef = MathF.Abs(axis.Y) > 0.95f ? Vector3.UnitX : Vector3.UnitY;
            Vector3 cross = Vector3.Cross(upRef, axis);
            float lenSq = cross.LengthSquared();
            u = lenSq > 1e-12f ? cross / MathF.Sqrt(lenSq) : Vector3.UnitX;
            v = Vector3.Cross(axis, u);
        }

        static Vector3 EvalSpline(Vector3 p0, Vector3 p1, Vector3 p2, int shapeMode, float t)
        {
            if (shapeMode == 1)
            {
                Vector3 mid = 0.5f * (p0 + p2);
                Vector3 bend = p1 - mid;
                Vector3 c1 = Vector3.Lerp(p0, p2, 0.25f) + bend * 1.15f;
                Vector3 c2 = Vector3.Lerp(p0, p2, 0.75f) - bend * 1.15f;
                float omt = 1f - t;
                float omt2 = omt * omt;
                float t2 = t * t;
                return (omt2 * omt) * p0 + (3f * omt2 * t) * c1 + (3f * omt * t2) * c2 + (t2 * t) * p2;
            }
            if (shapeMode == 2)
            {
                Vector3 ctr = 0.5f * (p0 + p2);
                Vector3 majorAx = 0.5f * (p2 - p0);
                Vector3 minorAx = p1 - ctr;
                float ang = t * (MathF.PI * 2f);
                return ctr + majorAx * MathF.Cos(ang) + minorAx * MathF.Sin(ang);
            }
            float omt0 = 1f - t;
            return (omt0 * omt0) * p0 + (2f * omt0 * t) * p1 + (t * t) * p2;
        }

        static Vector3 EvalHelix(
            Vector3 p0, Vector3 axis, float h, Vector3 u, Vector3 v,
            float r0, float taper, float omega, float phase, int styleMode, float s)
        {
            float r, zFrac;
            if (styleMode == 3)
            {
                float pinch = Math.Clamp(taper, 0.05f, 0.95f);
                r = r0 * pinch + r0 * (1f - pinch) * MathF.Sin(MathF.PI * s);
                zFrac = s;
            }
            else if (styleMode == 4)
            {
                float hole = Math.Clamp(taper, 0.02f, 0.85f);
                r = r0 * (hole + (1f - hole) * s);
                zFrac = 0f;
            }
            else
            {
                r = r0 * (1f + (taper - 1f) * s);
                zFrac = s;
            }
            float a = omega * s + phase;
            return p0 + axis * (zFrac * h) + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r;
        }

        for (int idx = 0; idx < _studio.Lights.Count; idx++)
        {
            var l = _studio.Lights[idx];
            if (!_studio.IsLightEffectivelyEnabled(l)) continue;

            bool isSelected = _studio.IsLightSelected(idx);
            Vector3 ringRgb = WireframeGizmoPalette[idx % WireframeGizmoPalette.Length];
            float alphaMult = isSelected ? 1.0f : 0.42f;
            float wireThick = isSelected ? 1.65f : 1.15f;
            float axisThick = isSelected ? 2.15f : 1.45f;

            uint wireCol = ImGui.ColorConvertFloat4ToU32(new Vector4(ringRgb, 0.68f * alphaMult));
            uint axisCol = ImGui.ColorConvertFloat4ToU32(new Vector4(
                ringRgb.X * 0.65f + 0.35f,
                ringRgb.Y * 0.65f + 0.35f,
                ringRgb.Z * 0.65f + 0.35f,
                0.88f * alphaMult));

            Vector3 lightPos = _cam.WorldToShaderView(l.WorldPos);
            Vector3 targetPos = _cam.WorldToShaderView(l.WorldTarget);

            switch (l.Type)
            {
                case 0: // Softbox aim tick
                {
                    Vector3 d = targetPos - lightPos;
                    float len = d.Length();
                    if (len > 1e-4f)
                    {
                        Vector3 dir = d / len;
                        AddSegView(lightPos, lightPos + dir * MathF.Min(len * 0.35f, 0.90f), wireCol, wireThick);
                    }
                    break;
                }
                case 1: // Spotlight cone + target crosshair
                {
                    Vector3 diff = targetPos - lightPos;
                    float distT = diff.Length();
                    Vector3 spotDir = distT > 1e-4f ? diff / distT : Vector3.UnitZ;
                    BuildChordBasis(spotDir, out var right, out var up);

                    AddSegView(lightPos, targetPos, axisCol, axisThick * 0.9f);

                    float coneLen = Math.Clamp(distT * 0.55f, 0.25f, 2.2f);
                    float coneRad = coneLen * MathF.Tan(Math.Clamp(l.SpotAngle, 5f, 78f) * (MathF.PI / 180f));
                    Vector3 coneCtr = lightPos + spotDir * coneLen;

                    Span<Vector3> rim = stackalloc Vector3[8];
                    const float c45 = 0.70710678f;
                    rim[0] = coneCtr + right * coneRad;
                    rim[1] = coneCtr + (right * c45 + up * c45) * coneRad;
                    rim[2] = coneCtr + up * coneRad;
                    rim[3] = coneCtr + (-right * c45 + up * c45) * coneRad;
                    rim[4] = coneCtr - right * coneRad;
                    rim[5] = coneCtr + (-right * c45 - up * c45) * coneRad;
                    rim[6] = coneCtr - up * coneRad;
                    rim[7] = coneCtr + (right * c45 - up * c45) * coneRad;

                    AddSegView(lightPos, rim[0], wireCol, wireThick);
                    AddSegView(lightPos, rim[2], wireCol, wireThick);
                    AddSegView(lightPos, rim[4], wireCol, wireThick);
                    AddSegView(lightPos, rim[6], wireCol, wireThick);
                    for (int k = 0; k < 8; k++)
                        AddSegView(rim[k], rim[(k + 1) & 7], wireCol, wireThick);

                    if (TryProjectWorldToScreen(l.WorldTarget, vpPos, vpSize, out var tSp))
                    {
                        dl.AddLine(tSp - new Vector2(8f, 0f), tSp + new Vector2(8f, 0f), axisCol, axisThick * 0.85f);
                        dl.AddLine(tSp - new Vector2(0f, 8f), tSp + new Vector2(0f, 8f), axisCol, axisThick * 0.85f);
                    }
                    break;
                }
                case 3: // Directional / Sun arrow
                {
                    Vector3 diff = targetPos - lightPos;
                    float len = diff.Length();
                    Vector3 travelDir = len > 1e-4f ? diff / len : new Vector3(0f, -1f, 0f);
                    BuildChordBasis(travelDir, out var right, out var up);

                    const float arrowLen = 0.85f;
                    Vector3 tipPos = lightPos + travelDir * arrowLen;
                    float headLen = arrowLen * 0.25f;
                    Vector3 headBase = tipPos - travelDir * headLen;

                    AddSegView(lightPos, tipPos, axisCol, axisThick);
                    AddSegView(tipPos, headBase + right * (headLen * 0.55f), wireCol, wireThick);
                    AddSegView(tipPos, headBase - right * (headLen * 0.55f), wireCol, wireThick);
                    AddSegView(tipPos, headBase + up * (headLen * 0.55f), wireCol, wireThick);
                    AddSegView(tipPos, headBase - up * (headLen * 0.55f), wireCol, wireThick);
                    break;
                }
                case 4: // Tube Light A -> B
                {
                    AddSegView(lightPos, targetPos, axisCol, axisThick * 1.15f);
                    break;
                }
                case 5: // Ring Light 16-segment 3D circle + aim vector
                {
                    Vector3 diff = targetPos - lightPos;
                    Vector3 ringN = diff.LengthSquared() > 1e-6f ? Vector3.Normalize(diff) : Vector3.UnitZ;
                    float ringR = Math.Clamp(l.Size, 0.12f, 3.00f);
                    BuildChordBasis(ringN, out var uR, out var vR);

                    Vector3 prevP = lightPos + uR * ringR;
                    for (int ri = 1; ri <= 16; ri++)
                    {
                        float ang = (ri / 16f) * (MathF.PI * 2f);
                        Vector3 curP = lightPos + (uR * MathF.Cos(ang) + vR * MathF.Sin(ang)) * ringR;
                        AddSegView(prevP, curP, axisCol, axisThick);
                        prevP = curP;
                    }
                    AddSegView(lightPos, lightPos + ringN * MathF.Min(ringR * 0.75f, 0.65f), wireCol, wireThick);
                    break;
                }
                case 6: // 3D Curved Spline + control hull
                {
                    Vector3 midPos = _cam.WorldToShaderView(l.WorldMid);
                    Vector3 prevP = EvalSpline(lightPos, midPos, targetPos, l.Gobo, 0f);
                    for (int si = 1; si <= 16; si++)
                    {
                        Vector3 curP = EvalSpline(lightPos, midPos, targetPos, l.Gobo, si / 16f);
                        AddSegView(prevP, curP, axisCol, axisThick * 1.1f);
                        prevP = curP;
                    }
                    AddSegView(lightPos, midPos, wireCol, wireThick * 0.85f);
                    AddSegView(midPos, targetPos, wireCol, wireThick * 0.85f);
                    break;
                }
                case 7: // V-Ray Plane Light oriented 3D rectangle + diagonal cross + aim vector
                {
                    Vector3 diff = targetPos - lightPos;
                    Vector3 planeN = diff.LengthSquared() > 1e-6f ? Vector3.Normalize(diff) : Vector3.UnitZ;
                    float halfW = Math.Clamp(l.Size * 0.5f, 0.06f, 4.00f);
                    float halfH = Math.Clamp((l.PlaneHeight > 0.02f ? l.PlaneHeight : l.Size) * 0.5f, 0.06f, 4.00f);
                    BuildChordBasis(planeN, out var u0, out var v0);
                    float rRad = l.SpotAngle * (MathF.PI / 180f);
                    float cr = MathF.Cos(rRad);
                    float sr = MathF.Sin(rRad);
                    Vector3 uP = u0 * cr + v0 * sr;
                    Vector3 vP = -u0 * sr + v0 * cr;

                    Vector3 c0 = lightPos - uP * halfW - vP * halfH;
                    Vector3 c1 = lightPos + uP * halfW - vP * halfH;
                    Vector3 c2 = lightPos + uP * halfW + vP * halfH;
                    Vector3 c3 = lightPos - uP * halfW + vP * halfH;

                    AddSegView(c0, c1, axisCol, axisThick);
                    AddSegView(c1, c2, axisCol, axisThick);
                    AddSegView(c2, c3, axisCol, axisThick);
                    AddSegView(c3, c0, axisCol, axisThick);
                    AddSegView(c0, c2, wireCol, wireThick * 0.8f);
                    AddSegView(c1, c3, wireCol, wireThick * 0.8f);
                    AddSegView(lightPos, lightPos + planeN * MathF.Min(MathF.Max(halfW, halfH) * 0.75f, 0.85f), axisCol, axisThick * 0.9f);
                    break;
                }
                case 8: // IES Photometric Light aim axis + emitter diamond
                {
                    Vector3 diff = targetPos - lightPos;
                    float distT = diff.Length();
                    Vector3 aimDir = distT > 1e-4f ? diff / distT : Vector3.UnitZ;
                    BuildChordBasis(aimDir, out var uI, out var vI);

                    AddSegView(lightPos, targetPos, axisCol, axisThick * 0.9f);
                    float coneLen = Math.Clamp(distT * 0.45f, 0.25f, 1.4f);
                    float coneRad = coneLen * 0.48f;
                    Vector3 cCtr = lightPos + aimDir * coneLen;
                    Vector3 r0 = cCtr + uI * coneRad;
                    Vector3 r1 = cCtr + vI * coneRad;
                    Vector3 r2 = cCtr - uI * coneRad;
                    Vector3 r3 = cCtr - vI * coneRad;
                    AddSegView(lightPos, r0, wireCol, wireThick);
                    AddSegView(lightPos, r1, wireCol, wireThick);
                    AddSegView(lightPos, r2, wireCol, wireThick);
                    AddSegView(lightPos, r3, wireCol, wireThick);
                    AddSegView(r0, r1, wireCol, wireThick);
                    AddSegView(r1, r2, wireCol, wireThick);
                    AddSegView(r2, r3, wireCol, wireThick);
                    AddSegView(r3, r0, wireCol, wireThick);
                    break;
                }
                case 9: // 3D Spiral / Helix wireframe
                {
                    Vector3 av = targetPos - lightPos;
                    float h = MathF.Max(av.Length(), 0.10f);
                    Vector3 ax = av.LengthSquared() > 1e-6f ? Vector3.Normalize(av) : Vector3.UnitY;
                    BuildChordBasis(ax, out var uH, out var vH);

                    float r0 = Math.Clamp(l.Size, 0.08f, 3.5f);
                    float turns = Math.Clamp(l.SpotAngle, 0.5f, 8.0f);
                    float taper = Math.Clamp(l.SpotSoftness, 0.05f, 2.5f);
                    float omega = MathF.PI * 2f * turns;

                    AddSegView(lightPos, targetPos, wireCol, wireThick * 0.85f);
                    int strands = l.Gobo == 1 ? 2 : 1;
                    for (int st = 0; st < strands; st++)
                    {
                        float ph = st == 1 ? MathF.PI : 0f;
                        Vector3 prevP = EvalHelix(lightPos, ax, h, uH, vH, r0, taper, omega, ph, l.Gobo, 0f);
                        for (int hi = 1; hi <= 40; hi++)
                        {
                            Vector3 curP = EvalHelix(lightPos, ax, h, uH, vH, r0, taper, omega, ph, l.Gobo, hi / 40f);
                            AddSegView(prevP, curP, axisCol, axisThick);
                            prevP = curP;
                        }
                    }
                    break;
                }
                case 10: // 3D Sphere / Neon Orb (3 orthogonal great circles)
                {
                    float sphereR = Math.Clamp(l.Size, 0.03f, 2.50f);
                    ReadOnlySpan<Vector3> axesA = [Vector3.UnitX, Vector3.UnitX, Vector3.UnitY];
                    ReadOnlySpan<Vector3> axesB = [Vector3.UnitY, Vector3.UnitZ, Vector3.UnitZ];
                    for (int rIdx = 0; rIdx < 3; rIdx++)
                    {
                        Vector3 aU = axesA[rIdx];
                        Vector3 aV = axesB[rIdx];
                        Vector3 prevS = lightPos + aU * sphereR;
                        for (int si = 1; si <= 24; si++)
                        {
                            float ang = (si / 24f) * (MathF.PI * 2f);
                            Vector3 curS = lightPos + (aU * MathF.Cos(ang) + aV * MathF.Sin(ang)) * sphereR;
                            AddSegView(prevS, curS, wireCol, wireThick * 0.95f);
                            prevS = curS;
                        }
                    }
                    break;
                }
            }
        }
    }
}
