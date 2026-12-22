using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using LumiaStudio.UI;

namespace LumiaStudio;

public sealed partial class LightingView
{
    // ========================================================================
    //  TAB 1 — 20 STUDIO LIGHTS & 3D GIZMO (VECTOR ICON CONTROLS)
    // ========================================================================
    private void DrawLightsTab()
    {
        if (!_clientState.IsGPosing)
        {
            ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.25f, 1f),
                "Enter /gpose to position and render 3D World-Space Studio Lights.");
            ImGui.Spacing();
        }

        ImGui.PushItemWidth(Math.Max(180f, ImGui.GetContentRegionAvail().X * 0.56f));

        int anchor = _studio.SpawnAnchorMode;
        if (ImGui.Combo("Spawn Anchor", ref anchor, SpawnAnchorModes, SpawnAnchorModes.Length))
            _studio.SpawnAnchorMode = anchor;

        bool showGz = _studio.ShowViewportGizmo;
        if (ImGui.Checkbox("3D ImGuizmo", ref showGz)) _studio.ShowViewportGizmo = showGz;
        ImGui.SameLine();
        bool showWf = _studio.ShowShaderWireframe;
        if (ImGui.Checkbox("Shader Wireframe", ref showWf)) _studio.ShowShaderWireframe = showWf;

        // Clean 8px gap between checkboxes above and uniform 30x25 icon grid
        ImGui.Dummy(new Vector2(0f, 5f));

        // Compact Vector Icon Bar: 3D Gizmo Tools, Quick Rigs & Spawn Lights (uniform 28x25 grid!)
        Vector2 rigBtn = new(28f, 25f);
        Vector2 spBtn  = new(28f, 25f);
        float baseX    = ImGui.GetCursorPosX();
        float iconColX = baseX + MathF.Max(88f, ImGui.CalcTextSize($"Spawn ({StudioState.MaxLights}/{StudioState.MaxLights}):").X + 8f); // Unified left alignment column for all 3 rows!

        // Row 0: 3D Gizmo Mode (Move | Rotate | Scale  |  Whole Object | Edit Points  |  Select All)
        float gzRowY  = ImGui.GetCursorPosY();
        float gzTextY = gzRowY + MathF.Max(0f, (rigBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);
        ImGui.SetCursorPos(new Vector2(baseX, gzTextY));
        ImGui.TextDisabled("3D Gizmo:");

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, gzRowY));
        if (StudioIconButtons.DrawGizmoOpButton("##gz_move", 0, _studio.GizmoOperationMode == 0, rigBtn,
            $"3D Gizmo: Move (Translate)\nClick badge (1-{StudioState.MaxLights}) to select | Alt+Click or Alt+Drag gizmo to duplicate!"))
            _studio.GizmoOperationMode = 0;
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoOpButton("##gz_rot", 1, _studio.GizmoOperationMode == 1, rigBtn,
            "3D Gizmo: Rotate\nSpin/tilt LED Tubes, Spline Curves, Ring/Spot aim, or a selected group in 3D."))
        {
            _studio.GizmoOperationMode = 1;
            _studio.GizmoWholeObject = true;
        }
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoOpButton("##gz_scl", 2, _studio.GizmoOperationMode == 2, rigBtn,
            "3D Gizmo: Scale\nResize Tube/Spline length & arch, Ring/Softbox emitter size, or scale a whole group!"))
        {
            _studio.GizmoOperationMode = 2;
            _studio.GizmoWholeObject = true;
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        {
            Vector2 dp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(2f, rigBtn.Y));
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(dp.X + 1f, dp.Y + 4f),
                new Vector2(dp.X + 1f, dp.Y + rigBtn.Y - 4f),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.38f)), 1.0f);
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoScopeButton("##gz_obj", true, _studio.GizmoWholeObject, rigBtn,
            "Whole-Object Mode (Uniform)\nMove, Rotate, or Scale the entire light (or selected group) as one 3D object."))
            _studio.GizmoWholeObject = true;
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoScopeButton("##gz_pts", false, !_studio.GizmoWholeObject, rigBtn,
            "Edit Points Mode\nDrag individual Tube endpoints (A/B), Spline curve points (P0/P1/P2), or Aim Target."))
        {
            _studio.GizmoWholeObject = false;
            _studio.GizmoOperationMode = 0; // Individual points use Move gizmo
            if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count)
                _studio.SelectSingleLight(_studio.SelectedLightIndex);
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        bool allSelected = _studio.Lights.Count > 1 && _studio.GetEffectiveSelectedIndices().Count == _studio.Lights.Count;
        if (StudioIconButtons.DrawSelectAllLightsButton("##gz_all", allSelected, _studio.Lights.Count > 1, rigBtn,
            allSelected
                ? "Group Selected: All Lights\nClick to return to single light selection (or Shift+Click any light on screen)."
                : "Select All Lights as Group\nMove, Rotate, or Scale your entire rig uniformly! (Tip: Shift+Click on screen to pick specific lights.)"))
        {
            if (allSelected) _studio.SelectSingleLight(Math.Clamp(_studio.SelectedLightIndex, 0, Math.Max(0, _studio.Lights.Count - 1)));
            else _studio.SelectAllLights();
        }

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(gzRowY);
        if (StudioIconButtons.DrawGizmoSpaceButton("##lgt_gz_space", _gizmoLocalSpace, new Vector2(58f, rigBtn.Y),
            _gizmoLocalSpace
                ? "Gizmo Orientation: LOCAL\nMove & Rotate axes follow the selected light's aim orientation.\nClick to switch to World axes."
                : "Gizmo Orientation: WORLD\nMove & Rotate axes stay aligned to World X/Y/Z.\nClick to switch to Local light axes."))
            _gizmoLocalSpace = !_gizmoLocalSpace;

        ImGui.SetCursorPos(new Vector2(baseX, gzRowY + rigBtn.Y + 5f));

        // Row A: Quick Rigs
        float rigRowY  = ImGui.GetCursorPosY();
        float rigTextY = rigRowY + MathF.Max(0f, (rigBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);

        ImGui.SetCursorPos(new Vector2(baseX, rigTextY));
        ImGui.TextDisabled("Quick Rigs:");

        ImGui.SameLine();
        ImGui.SetCursorPos(new Vector2(iconColX, rigRowY));
        if (StudioIconButtons.DrawRigThreePointButton("##rig_3pt", rigBtn, "Quick Rig: Classic 3-Point Studio\nKey Softbox + Fill + Rim aligned to Camera PoV."))
            SnapBuiltInPreset(0);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigRembrandtButton("##rig_rem", rigBtn, "Quick Rig: Dramatic Rembrandt\nHigh-contrast sculptural key + cool fill + warm rim."))
            SnapBuiltInPreset(1);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigClamshellButton("##rig_clam", rigBtn, "Quick Rig: Clamshell Beauty\nSilky overhead key + under-chin fill + dual rims."))
            SnapBuiltInPreset(2);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigGoboButton("##rig_gobo", rigBtn, "Quick Rig: Window Gobo Editorial\nCrisp window-blinds shadow projection + hair rim."))
            SnapBuiltInPreset(3);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigNeonTubesButton("##rig_tubes", rigBtn, "Quick Rig: Dual Neon Tubes\nVisible 3D Amber & Cyan LED bars flanking your character + soft face fill."))
            SnapBuiltInPreset(4);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawRigRingHaloButton("##rig_ring", rigBtn, "Quick Rig: Beauty Ring + Spline Halo\nFront 3D Ring Light catchlight + glowing curved Spline Arch behind subject."))
            SnapBuiltInPreset(5);

        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(rigRowY);
        {
            Vector2 dp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(2f, rigBtn.Y));
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(dp.X + 1f, dp.Y + 4f),
                new Vector2(dp.X + 1f, dp.Y + rigBtn.Y - 4f),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.38f)), 1.0f);
        }
        ImGui.SameLine(0, 6); ImGui.SetCursorPosY(rigRowY);
        if (StudioIconButtons.DrawAlignToCameraButton("##rig_align", _studio.Lights.Count > 0, rigBtn,
            "Align Existing Rig to Active Camera PoV"))
            AlignExistingRigToLiveCamera();

        ImGui.SetCursorPos(new Vector2(baseX, rigRowY + rigBtn.Y + 5f));

        // Row B1 (Non-Visible Studio Lights) + Row B2 (Visible 3D Neon Lights)
        // Single "Lighting:" label vertically centered between both rows, with Clear All aligned to bottom row.
        bool canSpawn = _studio.Lights.Count < StudioState.MaxLights;
        float spRowY = ImGui.GetCursorPosY();
        float neonRowY = spRowY + spBtn.Y + 4f;
        float spRightEdge = baseX + ImGui.GetContentRegionAvail().X;
        float twoRowH = spBtn.Y * 2f + 4f;
        float lightingTextY = spRowY + MathF.Max(0f, (twoRowH - ImGui.GetTextLineHeight()) * 0.5f);

        ImGui.SetCursorPos(new Vector2(baseX, lightingTextY));
        ImGui.TextUnformatted("Lighting:");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Spawn Studio & 3D Neon Lights ({_studio.Lights.Count}/{StudioState.MaxLights})\nTop Row: Non-Visible Studio Lights (Softbox, Spot, Point, Sun, IES)\nBottom Row: Visible 3D Neon Lights (Tube, Ring, Spline, Plane, Spiral, Sphere Orb)");

        // Row B1: Non-Visible Studio Lights (Softbox, Spotlight, Point, Sun, IES)
        ImGui.SetCursorPos(new Vector2(iconColX, spRowY));
        if (StudioIconButtons.DrawSpawnSoftboxButton("##sp_soft", canSpawn, spBtn, "Spawn +Softbox (Area Light)\nNon-visible studio light aiming at subject."))
            SpawnNewLight(0);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnSpotlightButton("##sp_spot", canSpawn, spBtn, "Spawn +Spotlight (Cone + Gobo)\nNon-visible directional cone aiming at subject."))
            SpawnNewLight(1);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnPointLightButton("##sp_point", canSpawn, spBtn, "Spawn +Point Light (Omnidirectional)\nNon-visible 360° point light."))
            SpawnNewLight(2);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnSunLightButton("##sp_sun", canSpawn, spBtn, "Spawn +Directional / Sun Light\nParallel directional rays from Camera PoV."))
            SpawnNewLight(3);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(spRowY);
        if (StudioIconButtons.DrawSpawnIesLightButton("##sp_ies", canSpawn, spBtn, "Spawn +IES Photometric Light\nReal IESNA LM-63 .ies files + 6 built-in studio photometric profiles!"))
            SpawnNewLight(8);

        // Row B2: Visible 3D Neon-Capable Lights (Tube, Ring, Spline, Plane, Spiral) + Far-right Clear All
        ImGui.SetCursorPos(new Vector2(iconColX, neonRowY));
        if (StudioIconButtons.DrawSpawnTubeLightButton("##sp_tube", canSpawn, spBtn, "Spawn +Tube Light (3D LED Bar)\nSupports Visible 3D Neon + elongated reflections."))
            SpawnNewLight(4);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnRingLightButton("##sp_ring", canSpawn, spBtn, "Spawn +Ring Light (3D Halo)\nSupports Visible 3D Neon + circular catchlight."))
            SpawnNewLight(5);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnSplineLightButton("##sp_spline", canSpawn, spBtn, "Spawn +Spline Light (3D Curve)\nSupports Visible 3D Neon (Arch / S-Curve / Halo Loop)."))
            SpawnNewLight(6);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnPlaneLightButton("##sp_plane", canSpawn, spBtn, "Spawn +Plane Light (V-Ray Rect Softbox)\nSupports Visible 3D Panel + rectangular catchlights."))
            SpawnNewLight(7);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnSpiralLightButton("##sp_spiral", canSpawn, spBtn, "Spawn +3D Spiral / Helix Neon\nSupports Visible 3D Neon (Single / Double DNA / Tapered Vortex)."))
            SpawnNewLight(9);
        ImGui.SameLine(0, 4); ImGui.SetCursorPosY(neonRowY);
        if (StudioIconButtons.DrawSpawnSphereLightButton("##sp_sphere", canSpawn, spBtn, "Spawn +Sphere Light (3D Neon Orb)\nOmnidirectional area sphere with Visible 3D Neon (Solid / Hollow Rim / Soft Frosted)."))
            SpawnNewLight(10);

        // Far-right isolated Clear All trash icon aligned with the bottom (3D Neon) row
        ImGui.SameLine(0, 8);
        float clearX = MathF.Max(ImGui.GetCursorPosX(), spRightEdge - rigBtn.X);
        ImGui.SetCursorPos(new Vector2(clearX, neonRowY));
        if (StudioIconButtons.DrawToolTrashButton("##sp_clear", _studio.Lights.Count > 0, rigBtn,
            "Clear All Lights\nRemoves all studio lights (Undoable via Undo button)."))
        {
            PushUndo();
            _studio.ClearAllLights();
        }

        // Clean 10px breathing space between Spawn icons and Light Lister box
        ImGui.SetCursorPos(new Vector2(baseX, neonRowY + spBtn.Y + 10f));

        // Light Lister with Crisp Vector Icons (Power, Solo Star, Duplicate, Delete)
        if (_studio.Lights.Count == 0)
        {
            ImGui.TextDisabled("No lights spawned. Click a Spawn icon or Quick Rig above.");
        }
        else
        {
            if (ImGui.BeginChild("LightLister", new Vector2(0, Math.Min(180, _studio.Lights.Count * 26 + 12)), true))
            {
                int deleteIdx = -1;
                int dupIdx = -1;
                Vector2 miniBtn = new(22f, 20f);

                int shadowAssigned = 0;
                for (int i = 0; i < _studio.Lights.Count; i++)
                {
                    var l = _studio.Lights[i];
                    var col = GizmoPalette[i % GizmoPalette.Length];
                    bool isSel = _studio.IsLightSelected(i);
                    bool effOn = _studio.IsLightEffectivelyEnabled(l);
                    bool getsShadowSlot = false;
                    if (effOn && l.CastShadow)
                    {
                        if (shadowAssigned < BridgeIpc.MaxShadowSlots)
                        {
                            getsShadowSlot = true;
                            shadowAssigned++;
                        }
                    }

                    ImGui.PushID(i);
                    ImGui.ColorButton("##col", col, ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoPicker, new Vector2(10, 20));
                    ImGui.SameLine(0, 4);

                    if (StudioIconButtons.DrawMiniPowerButton("##pwr", l.Enabled, effOn, miniBtn,
                        l.Enabled ? "Light: ON (Click to mute)" : "Light: OFF (Click to enable)"))
                    {
                        PushUndo();
                        l.Enabled = !l.Enabled;
                    }
                    ImGui.SameLine(0, 3);

                    if (StudioIconButtons.DrawMiniSoloButton("##solo", l.Solo, miniBtn,
                        l.Solo ? "Solo: ON (Click to un-solo)\nShift+Click: Multi-Solo" : "Solo Light (Isolate only this light)\nShift+Click: Multi-Solo"))
                    {
                        PushUndo();
                        if (IsShiftHeld())
                        {
                            l.Solo = !l.Solo;
                        }
                        else
                        {
                            bool hadOtherSolos = false;
                            for (int si = 0; si < _studio.Lights.Count; si++)
                            {
                                if (si != i && _studio.Lights[si].Solo)
                                {
                                    _studio.Lights[si].Solo = false;
                                    hadOtherSolos = true;
                                }
                            }
                            l.Solo = hadOtherSolos ? true : !l.Solo;
                        }
                    }
                    ImGui.SameLine(0, 6);

                    float availNameW = MathF.Max(110f, ImGui.GetContentRegionAvail().X - (miniBtn.X * 2f + 10f));
                    string badge = l.Type >= 0 && l.Type < LightTypeBadges.Length ? LightTypeBadges[l.Type] : "LGT";
                    string shadTag = !l.CastShadow ? "" : (effOn && !getsShadowSlot ? " [Sh:Full]" : " [Sh]");
                    if (ImGui.Selectable($"{i + 1}. [{badge}] {l.Name}{shadTag}##sel", isSel, ImGuiSelectableFlags.None, new Vector2(availNameW, 20)))
                    {
                        if (IsAltHeld() && canSpawn)
                            dupIdx = i;
                        else if (IsShiftHeld())
                            _studio.ToggleMultiSelectLight(i);
                        else
                            _studio.SelectSingleLight(i);
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Click: Select | Shift+Click: Group | Alt+Click: Duplicate | Del: Delete\nTip: Hold Alt + Drag on the 3D Gizmo to duplicate while moving/rotating/scaling!");

                    ImGui.SameLine(0, 4);
                    if (StudioIconButtons.DrawMiniDuplicateButton("##dup", canSpawn, miniBtn, "Duplicate Light"))
                        dupIdx = i;

                    ImGui.SameLine(0, 3);
                    if (StudioIconButtons.DrawMiniDeleteButton("##del", miniBtn, "Delete Light (Undoable)"))
                        deleteIdx = i;

                    ImGui.PopID();
                }

                if (dupIdx >= 0) { PushUndo(); _studio.DuplicateLight(dupIdx); }
                if (deleteIdx >= 0) { PushUndo(); _studio.DeleteLight(deleteIdx); }
            }
            ImGui.EndChild();

            // Support Delete key inside Light Lister even when 3D Viewport Gizmo is turned off
            if (!_studio.ShowViewportGizmo && _clientState.IsGPosing && _studio.Lights.Count > 0
                && !ImGui.GetIO().WantTextInput && !ImGui.IsAnyItemActive()
                && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
                && PollDeleteJustPressed())
            {
                PushUndo();
                _studio.DeleteSelectedLights();
            }
        }

        // Selected Light Inspector (all edits Undo-tracked!)
        if (_studio.SelectedLightIndex >= 0 && _studio.SelectedLightIndex < _studio.Lights.Count)
        {
            var light = _studio.Lights[_studio.SelectedLightIndex];
            ImGui.Separator();

            string nameBuf = light.Name;
            if (ImGui.InputText("Light Name", ref nameBuf, 48)) light.Name = nameBuf;

            // Ktisis / Brio-Style 3D Transform Panel (Interactive Trackball Sphere + Color-Coded Pos / Rot / Scale)
            var selGroup = _studio.GetEffectiveSelectedIndices();
            bool isGroupSel = selGroup.Count > 1;
            bool editWhole = _studio.GizmoWholeObject || isGroupSel;

            Vector3 activePos;
            string badgeTxt;
            if (isGroupSel)
            {
                Vector3 sum = Vector3.Zero;
                foreach (int gi in selGroup) sum += StudioState.GetLightPivot(_studio.Lights[gi]);
                activePos = sum / selGroup.Count;
                badgeTxt = $"Group ({selGroup.Count} Lights)";
            }
            else if (!editWhole)
            {
                int hm = ResolveHandleMode(light);
                activePos = hm == 1 ? light.WorldTarget : (hm == 2 ? light.WorldMid : light.WorldPos);
                badgeTxt = hm == 2 ? "Point: Mid P1" : (hm == 1 ? "Point: End / Aim" : "Point: Origin / Start");
            }
            else
            {
                activePos = StudioState.GetLightPivot(light);
                badgeTxt = $"{_studio.SelectedLightIndex + 1}: {light.Name}";
            }

            Vector3 curEuler;
            if (!isGroupSel && StudioState.HasDirectionalOrientation(light))
            {
                // Always display the true 3D World orientation (Pitch / Yaw / Roll) from live light geometry!
                curEuler = TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(light));
                light.GizmoEulerDeg = curEuler;
            }
            else
            {
                curEuler = isGroupSel ? _groupEulerDeg : light.GizmoEulerDeg;
            }
            Vector3 curScale = isGroupSel ? _groupScale3 : light.GizmoScale3;

            Vector3? aimDirWorld = null;
            if (!isGroupSel && light.Type != 2)
            {
                Vector3 rawAim = light.WorldTarget - light.WorldPos;
                if (rawAim.LengthSquared() > 1e-6f)
                    aimDirWorld = Vector3.Normalize(rawAim);
            }

            var tr = _transformWidget.Draw(
                "light_transform",
                activePos,
                curEuler,
                curScale,
                _studio.GizmoOperationMode,
                _cam.HasCamera ? _cam.CamRight : Vector3.UnitX,
                _cam.HasCamera ? _cam.CamUp : Vector3.UnitY,
                _cam.HasCamera ? _cam.CamForward : Vector3.UnitZ,
                badgeTxt,
                _cam.HasCamera,
                aimDirWorld);

            if (tr.BeginUndo) PushUndo();
            if (tr.RequestedGizmoOp >= 0)
            {
                _studio.GizmoOperationMode = tr.RequestedGizmoOp;
                if (tr.RequestedGizmoOp != 0) _studio.GizmoWholeObject = true;
            }

            // Apply Position Delta
            if (tr.PositionDelta.LengthSquared() > 1e-10f)
            {
                if (!editWhole && !isGroupSel)
                {
                    int hm = ResolveHandleMode(light);
                    if (hm == 1) light.WorldTarget += tr.PositionDelta;
                    else if (hm == 2) light.WorldMid += tr.PositionDelta;
                    else light.WorldPos += tr.PositionDelta;
                }
                else
                {
                    foreach (int gi in selGroup)
                    {
                        var gl = _studio.Lights[gi];
                        gl.WorldPos    += tr.PositionDelta;
                        gl.WorldTarget += tr.PositionDelta;
                        gl.WorldMid    += tr.PositionDelta;
                    }
                }
            }

            // Apply Rotation Delta (or Reset Rotation)
            if (tr.ResetRotation)
            {
                Quaternion invQ = (!isGroupSel && StudioState.HasDirectionalOrientation(light))
                    ? Quaternion.Inverse(StudioState.ComputeLightWorldRotation(light))
                    : Quaternion.Inverse(TransformWidget.EulerDegToQuat(curEuler));
                foreach (int gi in selGroup)
                {
                    var gl = _studio.Lights[gi];
                    gl.WorldPos    = activePos + Vector3.Transform(gl.WorldPos - activePos, invQ);
                    gl.WorldTarget = activePos + Vector3.Transform(gl.WorldTarget - activePos, invQ);
                    gl.WorldMid    = activePos + Vector3.Transform(gl.WorldMid - activePos, invQ);
                    if (gl.Type == 7) gl.SpotAngle = 0f;
                    if (!isGroupSel) gl.GizmoEulerDeg = Vector3.Zero;
                }
                if (isGroupSel) _groupEulerDeg = Vector3.Zero;
            }
            else if (tr.RotationChanged)
            {
                foreach (int gi in selGroup)
                {
                    var gl = _studio.Lights[gi];
                    Vector3 oldPlaneU = Vector3.Zero;
                    if (gl.Type == 7)
                        StudioState.GetPlaneWorldBasis(gl.WorldPos, gl.WorldTarget, gl.SpotAngle, out oldPlaneU, out _);

                    gl.WorldPos    = activePos + Vector3.Transform(gl.WorldPos - activePos, tr.RotationDelta);
                    gl.WorldTarget = activePos + Vector3.Transform(gl.WorldTarget - activePos, tr.RotationDelta);
                    gl.WorldMid    = activePos + Vector3.Transform(gl.WorldMid - activePos, tr.RotationDelta);

                    if (gl.Type == 7)
                    {
                        var newPlaneU = Vector3.Transform(oldPlaneU, tr.RotationDelta);
                        gl.SpotAngle = StudioState.ComputePlaneRollDeg(gl.WorldPos, gl.WorldTarget, newPlaneU);
                    }
                }
                if (isGroupSel) _groupEulerDeg = tr.NewEulerDeg;
                else light.GizmoEulerDeg = StudioState.HasDirectionalOrientation(light)
                    ? TransformWidget.QuatToEulerDeg(StudioState.ComputeLightWorldRotation(light))
                    : tr.NewEulerDeg;
            }

            // Apply Scale Ratio (or Reset Scale)
            if (tr.ResetScale)
            {
                Vector3 invS = new(1f / MathF.Max(curScale.X, 0.05f), 1f / MathF.Max(curScale.Y, 0.05f), 1f / MathF.Max(curScale.Z, 0.05f));
                ApplyScaleToSelection(selGroup, activePos, invS);
                if (isGroupSel) _groupScale3 = Vector3.One;
                else light.GizmoScale3 = Vector3.One;
            }
            else if (tr.ScaleChanged)
            {
                ApplyScaleToSelection(selGroup, activePos, tr.ScaleRatio);
                if (isGroupSel) _groupScale3 = tr.NewScale;
                else light.GizmoScale3 = tr.NewScale;
            }

            ImGui.Spacing();

            if (light.Type == 6)
            {
                int dragMode = _studio.GizmoWholeObject ? -1 : Math.Clamp(_studio.GizmoHandleMode, 0, 2);
                if (ImGui.RadioButton("Whole Spline", ref dragMode, -1)) { _studio.GizmoWholeObject = true; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Start P0", ref dragMode, 0)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 0; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Mid P1", ref dragMode, 2)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 2; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton("End P2", ref dragMode, 1)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 1; _studio.GizmoOperationMode = 0; }
            }
            else if (light.Type == 4 || light.Type == 9)
            {
                int dragMode = _studio.GizmoWholeObject ? -1 : (_studio.GizmoHandleMode == 1 ? 1 : 0);
                string wholeLbl = light.Type == 9 ? (light.Gobo == 4 ? "Whole Portal" : "Whole Spiral") : "Whole Tube";
                string ptALbl   = light.Type == 9 ? (light.Gobo == 4 ? "Center" : "Base") : "End A";
                string ptBLbl   = light.Type == 9 ? (light.Gobo == 4 ? "Aim (+)" : "Top") : "End B";
                if (ImGui.RadioButton(wholeLbl, ref dragMode, -1)) { _studio.GizmoWholeObject = true; }
                ImGui.SameLine();
                if (ImGui.RadioButton(ptALbl, ref dragMode, 0)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 0; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton(ptBLbl, ref dragMode, 1)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 1; _studio.GizmoOperationMode = 0; }
            }
            else if (light.Type == 1 || light.Type == 3 || light.Type == 5 || light.Type == 7 || light.Type == 8)
            {
                int dragMode = _studio.GizmoWholeObject ? -1 : (_studio.GizmoHandleMode == 1 ? 1 : 0);
                string wholeLbl = light.Type == 5 ? "Whole Ring" : (light.Type == 7 ? "Whole Plane" : (light.Type == 8 ? "Whole IES" : "Whole Light"));
                if (ImGui.RadioButton(wholeLbl, ref dragMode, -1)) { _studio.GizmoWholeObject = true; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Origin", ref dragMode, 0)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 0; _studio.GizmoOperationMode = 0; }
                ImGui.SameLine();
                if (ImGui.RadioButton("Aim (+)", ref dragMode, 1)) { _studio.GizmoWholeObject = false; _studio.GizmoHandleMode = 1; _studio.GizmoOperationMode = 0; }
            }
            else
            {
                _studio.GizmoWholeObject = true;
                _studio.GizmoHandleMode = 0;
            }

            int type = Math.Clamp(light.Type, 0, LightTypes.Length - 1);
            if (ImGui.Combo("Light Type", ref type, LightTypes, LightTypes.Length))
            {
                PushUndo();
                light.Type = type;
                if (type == 4 && Vector3.Distance(light.WorldPos, light.WorldTarget) < 0.25f)
                    light.WorldTarget = light.WorldPos + new Vector3(0f, 1.5f, 0f);
                if (type == 6 && Vector3.Distance(light.WorldMid, 0.5f * (light.WorldPos + light.WorldTarget)) < 0.05f)
                    light.WorldMid = 0.5f * (light.WorldPos + light.WorldTarget) + new Vector3(0f, 0.85f, 0f);
                if (type == 4 || type == 6) light.Size = Math.Clamp(light.Size, 0.02f, 0.12f);
                if (type == 5) light.Size = Math.Clamp(light.Size, 0.35f, 1.25f);
                if (type == 9)
                {
                    if (Vector3.Distance(light.WorldPos, light.WorldTarget) < 0.35f)
                        light.WorldTarget = light.WorldPos + new Vector3(0f, 2.0f, 0f);
                    light.Size = Math.Clamp(light.Size, 0.25f, 1.50f);
                    light.SpotAngle = Math.Clamp(light.SpotAngle, 0.5f, 8.0f);
                    if (light.SpotAngle > 8.0f) light.SpotAngle = 3.0f;
                    light.SpotSoftness = Math.Clamp(light.SpotSoftness, 0.15f, 2.0f);
                    if (light.VisibleGlow < 0.05f) light.VisibleGlow = 0.95f;
                }
                if (type == 10)
                {
                    light.Size = Math.Clamp(light.Size, 0.05f, 1.00f);
                    light.Gobo = Math.Clamp(light.Gobo, 0, SphereStyleTypes.Length - 1);
                    if (light.VisibleGlow < 0.05f) light.VisibleGlow = 1.00f;
                }
            }

            float kelvin = light.Kelvin;
            if (SliderWithUndo("Color Temp (Kelvin)", ref kelvin, 1800f, 10000f, "%.0f K")) light.Kelvin = kelvin;

            var tint = light.Tint;
            if (ColorEdit3WithUndo("Creative Gel Tint", ref tint)) light.Tint = tint;

            float intensity = light.Intensity;
            if (SliderWithUndo("Intensity", ref intensity, 0f, 10f, "%.2f")) light.Intensity = intensity;

            float size = light.Size;
            if (light.Type == 4 || light.Type == 6)
            {
                if (SliderWithUndo("Tube Radius (m)", ref size, 0.015f, 0.40f, "%.3f m")) light.Size = size;
            }
            else if (light.Type == 5)
            {
                if (SliderWithUndo("Ring Radius (m)", ref size, 0.15f, 2.50f, "%.2f m")) light.Size = size;
                float thick = light.TubeThickness;
                if (SliderWithUndo("Ring Thickness (m)", ref thick, 0.015f, 0.25f, "%.3f m")) light.TubeThickness = thick;
            }
            else if (light.Type == 7)
            {
                if (SliderWithUndo("Plane Width (m)", ref size, 0.12f, 6.00f, "%.2f m")) light.Size = size;
                float ph = light.PlaneHeight;
                if (SliderWithUndo("Plane Height (m)", ref ph, 0.12f, 6.00f, "%.2f m")) light.PlaneHeight = ph;
                float roll = light.SpotAngle;
                if (SliderWithUndo("Plane Roll (Deg)", ref roll, -180f, 180f, "%.1f°")) light.SpotAngle = roll;
                bool dbl = light.Gobo == 1;
                if (ImGui.Checkbox("Double-Sided Emission (Plane)", ref dbl)) { PushUndo(); light.Gobo = dbl ? 1 : 0; }
            }
            else if (light.Type == 9)
            {
                int prevStyle = Math.Clamp(light.Gobo, 0, SpiralStyleTypes.Length - 1);
                int style = prevStyle;
                if (ImGui.Combo("Spiral Style", ref style, SpiralStyleTypes, SpiralStyleTypes.Length))
                {
                    PushUndo();
                    light.Gobo = style;
                    if (style == 2 && light.SpotSoftness > 0.75f)
                        light.SpotSoftness = 0.25f;
                    else if (style == 3)
                    {
                        // Style 3: Spindle / Barrel Coil (pinched tips, full center bulge)
                        light.Size = 0.36f;
                        light.SpotAngle = 6.0f;
                        light.SpotSoftness = 0.14f;
                        light.TubeThickness = 0.038f;
                    }
                    else if (style == 4)
                    {
                        // Style 4: Flat Archimedean Spiral / Portal Disc
                        light.Size = 0.85f;
                        light.SpotAngle = 4.0f;
                        light.SpotSoftness = 0.06f;
                        light.TubeThickness = 0.032f;
                    }
                    else if ((prevStyle == 3 || prevStyle == 4) && (style == 0 || style == 1))
                    {
                        light.Size = 0.65f;
                        light.SpotAngle = 3.0f;
                        light.SpotSoftness = 1.0f;
                        light.TubeThickness = 0.035f;
                    }
                    else if (style != 2 && MathF.Abs(light.SpotSoftness - 0.25f) < 0.05f)
                        light.SpotSoftness = 1.0f;
                }
                if (SliderWithUndo("Spiral Radius (m)", ref size, 0.10f, 3.00f, "%.2f m")) light.Size = size;
                float turns = Math.Clamp(light.SpotAngle, 0.5f, 8.0f);
                if (SliderWithUndo("Spiral Turns", ref turns, 0.5f, 8.0f, "%.1f turns")) light.SpotAngle = turns;
                if (style == 3)
                {
                    float pinch = Math.Clamp(light.SpotSoftness, 0.05f, 0.95f);
                    if (SliderWithUndo("End Pinch Ratio", ref pinch, 0.05f, 0.95f, "%.2fx")) light.SpotSoftness = pinch;
                }
                else if (style == 4)
                {
                    float hole = Math.Clamp(light.SpotSoftness, 0.02f, 0.85f);
                    if (SliderWithUndo("Inner Hole Ratio", ref hole, 0.02f, 0.85f, "%.2fx")) light.SpotSoftness = hole;
                }
                else
                {
                    float taper = Math.Clamp(light.SpotSoftness, 0.05f, 2.50f);
                    if (SliderWithUndo("Top Taper Ratio", ref taper, 0.05f, 2.50f, "%.2fx")) light.SpotSoftness = taper;
                }
                float thick = light.TubeThickness;
                if (SliderWithUndo("Neon Tube Thickness", ref thick, 0.012f, 0.25f, "%.3f m")) light.TubeThickness = thick;
            }
            else if (light.Type == 10)
            {
                int orbStyle = Math.Clamp(light.Gobo, 0, SphereStyleTypes.Length - 1);
                if (ImGui.Combo("Orb Style", ref orbStyle, SphereStyleTypes, SphereStyleTypes.Length))
                {
                    PushUndo();
                    light.Gobo = orbStyle;
                }
                if (SliderWithUndo("Sphere Radius (m)", ref size, 0.03f, 2.50f, "%.2f m")) light.Size = size;
            }
            else
            {
                if (SliderWithUndo("Emitter Size (m)", ref size, 0.05f, 4f, "%.2f m")) light.Size = size;
            }

            float range = light.Range;
            if (SliderWithUndo("Falloff Range (m)", ref range, 1f, 30f, "%.1f m")) light.Range = range;

            if (light.Type == 1)
            {
                float angle = light.SpotAngle;
                if (SliderWithUndo("Cone Angle (Deg)", ref angle, 5f, 85f, "%.1f°")) light.SpotAngle = angle;
                float soft = light.SpotSoftness;
                if (SliderWithUndo("Cone Softness", ref soft, 0.05f, 1f, "%.2f")) light.SpotSoftness = soft;
                int gobo = light.Gobo;
                if (ImGui.Combo("Gobo Pattern", ref gobo, GoboTypes, GoboTypes.Length)) { PushUndo(); light.Gobo = gobo; }
            }
            else if (light.Type == 6)
            {
                int shape = Math.Clamp(light.Gobo, 0, SplineShapeTypes.Length - 1);
                if (ImGui.Combo("Spline Shape", ref shape, SplineShapeTypes, SplineShapeTypes.Length))
                {
                    PushUndo();
                    light.Gobo = shape;
                }
            }
            else if (light.Type == 8)
            {
                DrawIesInspectorSection(light);
            }

            if ((light.Type >= 4 && light.Type <= 7) || light.Type == 9 || light.Type == 10)
            {
                float vGlow = light.VisibleGlow;
                if (SliderWithUndo("Visible 3D Neon (0=Off)", ref vGlow, 0f, 4f, "%.2f"))
                    light.VisibleGlow = vGlow;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("0.00 = Invisible studio light (lighting & reflections only).\n> 0.00 = Renders a glowing depth-occluded 3D neon tube/ring/spline/plane/spiral/orb right in the frame!");
            }

            if (light.Type is 0 or 1 or 2 or 8 or 10)
            {
                float vFog = light.VolumetricFog;
                if (SliderWithUndo("Volumetric Beam (3D Fog)", ref vFog, 0f, 2.5f, "%.2f", 0f))
                    light.VolumetricFog = vFog;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("True 3D raymarched volumetric light beam, shadow tunnel, and 3D Tyndall dust.\nPlace a Spot Light behind/above your character for real 3D backlit shafts occluded by their silhouette!");

                if ((light.Type == 1 || light.Type == 8) && light.VolumetricFog > 0.001f)
                {
                    bool originGlow = light.VisibleGlow > 0.05f;
                    if (ImGui.Checkbox("Show Lamp Origin Glow##lgt_org_glow", ref originGlow))
                    {
                        PushUndo();
                        light.VisibleGlow = originGlow ? 1.0f : 0.0f;
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Renders a bright stage-lamp hotspot & optical glare right at the light's origin (auto-occluded by characters/walls).");
                }
            }

            int activeShadows = _studio.Lights.Count(l => _studio.IsLightEffectivelyEnabled(l) && l.CastShadow);
            bool castShadow = light.CastShadow;
            if (ImGui.Checkbox($"Cast Contact-Hardening Shadows ({Math.Min(activeShadows, BridgeIpc.MaxShadowSlots)}/{BridgeIpc.MaxShadowSlots} Slots)", ref castShadow))
            {
                PushUndo();
                light.CastShadow = castShadow;
            }
            if (light.CastShadow && activeShadows > BridgeIpc.MaxShadowSlots)
            {
                ImGui.TextColored(new Vector4(1.00f, 0.78f, 0.24f, 1f),
                    $"Note: Max {BridgeIpc.MaxShadowSlots} shadow slots active — lights beyond the first {BridgeIpc.MaxShadowSlots} shadow-casters illuminate without shadows.");
            }

            if (light.CastShadow)
            {
                Vector2 shBtn = new(28f, 24f);
                float shBaseX = ImGui.GetCursorPosX();
                float shRowY  = ImGui.GetCursorPosY();
                float shTextY = shRowY + MathF.Max(0f, (shBtn.Y - ImGui.GetTextLineHeight()) * 0.5f);

                bool isHard = light.ShadowSoftness < 0.30f;
                bool isBal  = light.ShadowSoftness >= 0.30f && light.ShadowSoftness <= 1.15f;
                bool isSilk = light.ShadowSoftness > 1.15f;

                ImGui.SetCursorPos(new Vector2(shBaseX, shTextY));
                ImGui.TextDisabled("Shadow Style:");

                ImGui.SameLine(0, 8); ImGui.SetCursorPosY(shRowY);
                if (StudioIconButtons.DrawShadowStyleButton("##sh_hard", 0, isHard, shBtn,
                    "Shadow Style: Hard / Crisp\nRazor-sharp shadow edge (Strength 1.00, Softness 0.12)."))
                { PushUndo(); light.ShadowStrength = 1.0f; light.ShadowSoftness = 0.12f; light.WrapSoftness = 0.12f; }

                ImGui.SameLine(0, 4); ImGui.SetCursorPosY(shRowY);
                if (StudioIconButtons.DrawShadowStyleButton("##sh_bal", 1, isBal, shBtn,
                    "Shadow Style: Balanced\nNatural studio penumbra (Strength 0.90, Softness 0.75)."))
                { PushUndo(); light.ShadowStrength = 0.90f; light.ShadowSoftness = 0.75f; light.WrapSoftness = 0.48f; }

                ImGui.SameLine(0, 4); ImGui.SetCursorPosY(shRowY);
                if (StudioIconButtons.DrawShadowStyleButton("##sh_silk", 2, isSilk, shBtn,
                    "Shadow Style: Silky / Soft\nDiffused softbox penumbra (Strength 0.70, Softness 1.50)."))
                { PushUndo(); light.ShadowStrength = 0.70f; light.ShadowSoftness = 1.50f; light.WrapSoftness = 0.85f; }

                ImGui.SetCursorPos(new Vector2(shBaseX, shRowY + shBtn.Y + 5f));

                float ss = light.ShadowStrength;
                if (SliderWithUndo("Shadow Strength", ref ss, 0f, 1f, "%.2f")) light.ShadowStrength = ss;
                float ssoft = light.ShadowSoftness;
                if (SliderWithUndo("Shadow Softness", ref ssoft, 0f, 2f, "%.2f")) light.ShadowSoftness = ssoft;
            }

            float wrapSoft = light.WrapSoftness;
            if (SliderWithUndo("Terminator Softness", ref wrapSoft, 0f, 1f, "%.2f")) light.WrapSoftness = wrapSoft;

            if (ImGui.TreeNode("Exact Control Point Coordinates"))
            {
                var wp = light.WorldPos;
                string posLabel = light.Type == 4 ? "End A (X, Y, Z)" : (light.Type == 6 ? "Start P0 (X, Y, Z)" : "World Pos (X, Y, Z)");
                if (DragFloat3WithUndo(posLabel, ref wp, 0.02f)) light.WorldPos = wp;
                if (light.Type == 6)
                {
                    var wm = light.WorldMid;
                    if (DragFloat3WithUndo("Mid Bend P1 (X, Y, Z)", ref wm, 0.02f)) light.WorldMid = wm;
                }
                if (light.Type == 1 || light.Type == 3 || light.Type >= 4)
                {
                    var wt = light.WorldTarget;
                    string tgtLabel = light.Type == 4 ? "End B (X, Y, Z)" : (light.Type == 6 ? "End P2 (X, Y, Z)" : "World Target (X, Y, Z)");
                    if (DragFloat3WithUndo(tgtLabel, ref wt, 0.02f)) light.WorldTarget = wt;
                }
                ImGui.TreePop();
            }
        }

        ImGui.PopItemWidth();
    }

    private void DrawIesInspectorSection(StudioLight light)
    {
        var profiles = _iesManager.Profiles;
        if (profiles.Count == 0) return;

        int curIdx = profiles.FindIndex(p => string.Equals(p.Id, light.IesProfileId, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;

        string[] names = profiles.Select(p => p.DisplayName).ToArray();
        if (ImGui.Combo("IES Profile", ref curIdx, names, names.Length))
        {
            PushUndo();
            light.IesProfileId = profiles[curIdx].Id;
        }

        if (ImGui.Button("Open IES Folder"))
        {
            SafeShellHelper.TryOpenDirectory(_iesManager.IesDirectory, createIfMissing: true, out _);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Drop any standard IESNA LM-63 (.ies) file into this folder, then click Refresh .IES!");

        ImGui.SameLine(0, 6);
        if (ImGui.Button("Refresh .IES"))
            _iesManager.RefreshProfiles();

        // Live Photometric Polar Beam Curve Preview (shows exact candela distribution 0..180 deg)
        var prof = profiles[curIdx];
        float prevW = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
        float prevH = 74f;
        Vector2 pMin = ImGui.GetCursorScreenPos();
        Vector2 pMax = new(pMin.X + prevW, pMin.Y + prevH);
        ImGui.Dummy(new Vector2(prevW, prevH));
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.10f, 0.11f, 0.14f, 0.95f)), 4f);
        dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.32f, 0.34f, 0.40f, 0.55f)), 4f);

        Vector2 origin = new(pMin.X + prevW * 0.5f, pMin.Y + 12f);
        float maxRad = prevH - 18f;
        uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.22f));
        dl.AddLine(new Vector2(origin.X, pMin.Y + 4f), new Vector2(origin.X, pMax.Y - 4f), gridCol, 1f);
        dl.AddLine(new Vector2(pMin.X + 8f, origin.Y), new Vector2(pMax.X - 8f, origin.Y), gridCol, 1f);
        dl.AddCircle(origin, maxRad * 0.5f, gridCol, 24, 1f);
        dl.AddCircle(origin, maxRad, gridCol, 32, 1f);

        uint beamCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.78f, 0.30f, 0.95f));
        uint fillCol = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.78f, 0.30f, 0.18f));
        Vector2 prevR = origin, prevL = origin;
        for (int k = 0; k < IesProfileManager.SampleCount; k++)
        {
            float ang = (k / (float)(IesProfileManager.SampleCount - 1)) * MathF.PI; // 0 = straight down
            float rad = prof.PolarLut32[k] * maxRad;
            Vector2 ptR = origin + new Vector2( MathF.Sin(ang) * rad, MathF.Cos(ang) * rad);
            Vector2 ptL = origin + new Vector2(-MathF.Sin(ang) * rad, MathF.Cos(ang) * rad);
            if (k > 0)
            {
                dl.AddTriangleFilled(origin, prevR, ptR, fillCol);
                dl.AddTriangleFilled(origin, prevL, ptL, fillCol);
                dl.AddLine(prevR, ptR, beamCol, 1.7f);
                dl.AddLine(prevL, ptL, beamCol, 1.7f);
            }
            prevR = ptR;
            prevL = ptL;
        }
        dl.AddCircleFilled(origin, 2.6f, beamCol, 10);
        dl.AddText(pMin + new Vector2(7f, 5f), ImGui.ColorConvertFloat4ToU32(new Vector4(0.70f, 0.74f, 0.82f, 0.85f)),
            prof.IsCustomFile ? "Custom .IES Polar Curve" : "Built-in IES Polar Curve");
    }

    private void ApplyScaleToSelection(List<int> selGroup, Vector3 pivot, Vector3 ratio)
    {
        int changedAxes = (MathF.Abs(ratio.X - 1f) > 1e-4f ? 1 : 0)
                        + (MathF.Abs(ratio.Y - 1f) > 1e-4f ? 1 : 0)
                        + (MathF.Abs(ratio.Z - 1f) > 1e-4f ? 1 : 0);
        float uRatio = changedAxes == 1 ? (ratio.X * ratio.Y * ratio.Z) : MathF.Cbrt(MathF.Max(ratio.X * ratio.Y * ratio.Z, 1e-5f));

        foreach (int gi in selGroup)
        {
            if (gi < 0 || gi >= _studio.Lights.Count) continue;
            var gl = _studio.Lights[gi];
            if (selGroup.Count == 1 && (gl.Type == 4 || gl.Type == 6 || gl.Type == 9))
            {
                gl.WorldPos    = pivot + (gl.WorldPos - pivot) * ratio;
                gl.WorldTarget = pivot + (gl.WorldTarget - pivot) * ratio;
                gl.WorldMid    = pivot + (gl.WorldMid - pivot) * ratio;
            }
            else if (selGroup.Count == 1 && gl.Type == 7)
            {
                gl.Size        = Math.Clamp(gl.Size * ratio.X, 0.12f, 6.00f);
                gl.PlaneHeight = Math.Clamp(gl.PlaneHeight * ratio.Y, 0.12f, 6.00f);
            }
            else if (selGroup.Count == 1)
            {
                float minSz = gl.Type == 5 ? 0.15f : (gl.Type == 10 ? 0.03f : 0.05f);
                float maxSz = (gl.Type == 5 || gl.Type == 10) ? 2.50f : 4.00f;
                gl.Size = Math.Clamp(gl.Size * uRatio, minSz, maxSz);
            }
            else
            {
                gl.WorldPos    = pivot + (gl.WorldPos - pivot) * ratio;
                gl.WorldTarget = pivot + (gl.WorldTarget - pivot) * ratio;
                gl.WorldMid    = pivot + (gl.WorldMid - pivot) * ratio;
                if (gl.Type != 4 && gl.Type != 6)
                    gl.Size = Math.Clamp(gl.Size * uRatio, gl.Type == 5 ? 0.15f : (gl.Type == 10 ? 0.03f : 0.05f), (gl.Type == 5 || gl.Type == 10) ? 2.50f : 4.00f);
            }
        }
    }
}
