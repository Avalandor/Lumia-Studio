using System.IO.MemoryMappedFiles;
using System.Numerics;
using LumiaStudio;
using LumiaStudio.Optics;

int passed = 0;
int failed = 0;

void RunTest(string name, Action body)
{
    try
    {
        body();
        passed++;
        Console.WriteLine($"  [PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.Error.WriteLine($"  [FAIL] {name}: {ex.Message}");
    }
}

void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

void AssertClose(double actual, double expected, double tol, string label)
{
    if (Math.Abs(actual - expected) > tol)
        throw new Exception($"{label}: expected {expected} +/- {tol}, got {actual}");
}

Console.WriteLine("=== Lumia Studio Automated Unit & ABI Test Suite ===");

// ----------------------------------------------------------------------------
// 1. ABI Contract Parity (28 structs, exact byte sizes & header offsets)
// ----------------------------------------------------------------------------
RunTest("ABI: BridgeAbiContract.VerifyAll (28 structs)", () =>
{
    int verified = BridgeAbiContract.VerifyAll();
    Assert(verified == 28, $"Expected 28 verified structs, got {verified}");
});

// ----------------------------------------------------------------------------
// 2. BridgeChannelBase Seqlock & MMF Lifecycle
// ----------------------------------------------------------------------------
RunTest("IPC: ParticlesBridgeIpc Seqlock publish + Dispose Active=0", () =>
{
    using var ipc = new ParticlesBridgeIpc();
    Assert(ipc.IsReady, "ParticlesBridgeIpc should initialize MMF cleanly.");

    var state = new ParticlesState
    {
        Density = 0.72f,
        Size = 1.40f,
        ParticleType = 3,
        AdditiveBlend = true,
        DepthOcclude = true,
        UsePngSprite = false,
        SyncWithOpticsDof = true,
    };

    ipc.Publish(active: true, state, rotMode: 1, focusDepth: 0.15f, dofCocScale: 1.25f, requestEnableSeq: 42u);

    using (var mmf = MemoryMappedFile.OpenExisting(ParticlesBridgeIpc.IpcName, MemoryMappedFileRights.Read))
    using (var view = mmf.CreateViewAccessor(0, BridgeAbiContract.HPBBridgeDataV1Size, MemoryMappedFileAccess.Read))
    {
        view.Read(0, out HPBBridgeDataV1 snap);
        Assert(snap.Magic == ParticlesBridgeIpc.IpcMagic, "Magic mismatch");
        Assert(snap.Version == ParticlesBridgeIpc.IpcVersion, "Version mismatch");
        Assert((snap.Sequence & 1u) == 0u && snap.Sequence >= 2u, $"Expected even sequence >= 2, got {snap.Sequence}");
        Assert(snap.Active == 1u, $"Expected Active=1, got {snap.Active}");
        Assert(snap.RequestEnableSeq == 42u, $"Expected RequestEnableSeq=42, got {snap.RequestEnableSeq}");
        unsafe
        {
            AssertClose(snap.Params0[0], 0.72, 1e-4, "Density");
            AssertClose(snap.Params0[1], 1.40, 1e-4, "Size");
            Assert(snap.ModesInt[0] == 3, $"ParticleType expected 3, got {snap.ModesInt[0]}");
            Assert(snap.ModesInt[1] == (1 | 2 | 8), $"Flags bitmask mismatch: {snap.ModesInt[1]}");
        }
    }

    ipc.Dispose();

    // Verify clean shutdown frame wrote even sequence & Active=0
    using (var mmf = MemoryMappedFile.CreateOrOpen(ParticlesBridgeIpc.IpcName, BridgeAbiContract.HPBBridgeDataV1Size, MemoryMappedFileAccess.ReadWrite))
    using (var view = mmf.CreateViewAccessor(0, BridgeAbiContract.HPBBridgeDataV1Size, MemoryMappedFileAccess.Read))
    {
        view.Read(0, out HPBBridgeDataV1 offSnap);
        Assert(offSnap.Active == 0u, $"Expected Active=0 after Dispose, got {offSnap.Active}");
        Assert((offSnap.Sequence & 1u) == 0u, $"Expected even sequence after Dispose, got {offSnap.Sequence}");
    }
});

// ----------------------------------------------------------------------------
// 3. SplineMath (Fritsch-Carlson Monotone PCHIP)
// ----------------------------------------------------------------------------
RunTest("SplineMath: Identity curve maps linearly with 0 error", () =>
{
    var pts = SplineMath.CreateIdentityPoints();
    Span<float> lut = stackalloc float[SplineMath.CurveLutSamples];
    SplineMath.BakeChannel(pts, lut);

    AssertClose(lut[0], 0.0, 1e-5, "lut[0]");
    AssertClose(lut[32], 0.5, 1e-4, "lut[32]");
    AssertClose(lut[64], 1.0, 1e-5, "lut[64]");
});

RunTest("SplineMath: Monotone PCHIP guarantees zero overshoot on flat plateau", () =>
{
    var pts = new List<Vector2>
    {
        new(0.0f, 0.0f),
        new(0.25f, 0.5f),
        new(0.75f, 0.5f),
        new(1.0f, 1.0f),
    };
    Span<float> lut = stackalloc float[SplineMath.CurveLutSamples];
    SplineMath.BakeChannel(pts, lut);

    for (int i = 0; i < lut.Length; i++)
    {
        Assert(float.IsFinite(lut[i]) && lut[i] >= 0f && lut[i] <= 1f, $"Out of range at [{i}]: {lut[i]}");
        if (i > 0)
            Assert(lut[i] >= lut[i - 1] - 1e-5f, $"Monotonicity violated at [{i}]: {lut[i - 1]} -> {lut[i]}");
    }
    // Plateau region [0.25..0.75] => indices [16..48] must remain flat at 0.5 with zero overshoot
    for (int i = 16; i <= 48; i++)
        AssertClose(lut[i], 0.5, 1e-4, $"Plateau lut[{i}]");
});

// ----------------------------------------------------------------------------
// 4. ApertureSampler (Physical Thin-Lens Optical Stack)
// ----------------------------------------------------------------------------
RunTest("ApertureSampler: Deterministic bounded samples & anamorphic stretch", () =>
{
    var s1 = new ApertureSampler(blades: 7, rotationDeg: 15.0, curvature: 0.35, edgeBright: 0.25, anamorphic: 2.0);
    var s2 = new ApertureSampler(blades: 7, rotationDeg: 15.0, curvature: 0.35, edgeBright: 0.25, anamorphic: 2.0);

    double maxAbsAx = 0, maxAbsAy = 0;
    double radius = ApertureSampler.ComputeApertureRadiusMeters(85f, 1.4f, 0.50f);
    Assert(radius > 0.025 && radius < 0.035, $"Unexpected 85mm f/1.4 radius: {radius}");

    for (int i = 0; i < 64; i++)
    {
        s1.SamplePoint(i, 64, out double x1, out double y1);
        s2.SamplePoint(i, 64, out double x2, out double y2);
        AssertClose(x1, x2, 1e-12, $"Deterministic X[{i}]");
        AssertClose(y1, y2, 1e-12, $"Deterministic Y[{i}]");
        Assert(double.IsFinite(x1) && double.IsFinite(y1), $"Non-finite sample at {i}");
        Assert(Math.Abs(x1) <= 1.05 && Math.Abs(y1) <= 1.05, $"Sample outside unit aperture at {i}: ({x1},{y1})");

        s1.ComputeCameraOffset(x1, y1, radius, out float ax, out float ay);
        maxAbsAx = Math.Max(maxAbsAx, Math.Abs(ax));
        maxAbsAy = Math.Max(maxAbsAy, Math.Abs(ay));
    }
    // With Anamorphic = 2.0, horizontal camera offset span is compressed 2x relative to vertical
    Assert(maxAbsAy > maxAbsAx * 1.6, $"Expected anamorphic camera offset squeeze (maxAy={maxAbsAy:F5}, maxAx={maxAbsAx:F5})");
});

// ----------------------------------------------------------------------------
// 5. SafeShellHelper (Filename sanitization & path traversal containment)
// ----------------------------------------------------------------------------
RunTest("SafeShellHelper: Sanitizes reserved Windows names & blocks traversal", () =>
{
    Assert(SafeShellHelper.SanitizePresetName("CON", "Fallback") == "_CON", "CON must be safely prefixed to _CON");
    Assert(SafeShellHelper.SanitizePresetName("..", "Fallback") == "Fallback", "'..' must map to fallback");
    Assert(SafeShellHelper.SanitizePresetName("   ", "Fallback") == "Fallback", "Whitespace must map to fallback");
    Assert(SafeShellHelper.SanitizePresetName("evil:name*?", "Fallback") is { Length: > 0 } clean && !clean.Contains(':') && !clean.Contains('*'),
        "Invalid filename characters must be scrubbed");

    string baseDir = Path.Combine(Path.GetTempPath(), "LumiaTestContainment");
    Assert(SafeShellHelper.TryResolveContainedPath(baseDir, "portrait_01.json", out string okPath)
        && okPath.StartsWith(Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase),
        "Valid filename should resolve inside baseDir");

    Assert(!SafeShellHelper.TryResolveContainedPath(baseDir, "..\\outside.json", out _),
        "Parent traversal '..\\' must be rejected");
    Assert(!SafeShellHelper.TryResolveContainedPath(baseDir, @"C:\Windows\System32\cmd.exe", out _),
        "Absolute path escape must be rejected");
});

// ----------------------------------------------------------------------------
// 6. IesProfileManager (Built-in profiles + IESNA LM-63 parser)
// ----------------------------------------------------------------------------
RunTest("IesProfileManager: Built-in profiles & LM-63 .ies parsing", () =>
{
    string tmpDir = Path.Combine(Path.GetTempPath(), $"LumiaIesTest_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
        string iesPath = Path.Combine(tmpDir, "test_spot.ies");
        File.WriteAllText(iesPath, """
            IESNA:LM-63-2002
            [TEST] Lumia Unit Test Spot
            TILT=NONE
            1 1000 1.0 5 1 1 2 0.1 0.1 0.0
            1.0 1.0 10.0
            0 30 60 90 180
            0
            1000 750 300 50 0
            """);

        Assert(IesProfileManager.TryParseIesFile(iesPath, out float[] lut), "LM-63 sample should parse cleanly");
        Assert(lut.Length == 32, $"Expected 32 LUT samples, got {lut.Length}");
        AssertClose(lut[0], 1.0, 1e-4, "Peak nadir intensity should normalize to 1.0");
        AssertClose(lut[31], 0.0, 1e-4, "180-deg zenith should be 0.0");
        Assert(lut[0] >= lut[8] && lut[8] >= lut[16], "Spot falloff should decrease with angle");

        using var mgr = new IesProfileManager(tmpDir);
        Assert(mgr.Profiles.Count >= 11, $"Expected >= 10 built-ins + 1 custom .ies, got {mgr.Profiles.Count}");
    }
    finally
    {
        try { Directory.Delete(tmpDir, recursive: true); } catch { }
    }
});

// ----------------------------------------------------------------------------
// 7. LightingHistory (Undo / Redo stack + capacity cap)
// ----------------------------------------------------------------------------
RunTest("LightingHistory: Undo/Redo restores state & clears redo on new push", () =>
{
    var studio = new StudioState();
    var ssgi = new SsgiState();
    var godRays = new GodRaysState();
    var history = new LightingHistory();

    studio.MasterExposureEV = 0.0f;
    ssgi.Settings.GIIntensity = 1.0f;
    history.PushUndo(studio, ssgi, godRays);

    studio.MasterExposureEV = 1.5f;
    ssgi.Settings.GIIntensity = 2.2f;
    Assert(history.CanUndo && !history.CanRedo, "Expected CanUndo=true, CanRedo=false");

    history.Undo(studio, ssgi, godRays);
    AssertClose(studio.MasterExposureEV, 0.0, 1e-4, "Undo ExposureEV");
    AssertClose(ssgi.Settings.GIIntensity, 1.0, 1e-4, "Undo GIIntensity");
    Assert(history.CanRedo, "Expected CanRedo=true after Undo");

    history.Redo(studio, ssgi, godRays);
    AssertClose(studio.MasterExposureEV, 1.5, 1e-4, "Redo ExposureEV");
    AssertClose(ssgi.Settings.GIIntensity, 2.2, 1e-4, "Redo GIIntensity");

    // Push a new change -> Redo stack must clear
    history.Undo(studio, ssgi, godRays);
    history.PushUndo(studio, ssgi, godRays);
    Assert(!history.CanRedo, "Expected CanRedo=false after new PushUndo");
});

// ----------------------------------------------------------------------------
// 8. FullScenePresetDto (JSON File + Clipboard Code Roundtrip)
// ----------------------------------------------------------------------------
RunTest("FullScenePresetDto: Save/Load JSON + Clipboard Code roundtrip", () =>
{
    string tmpDir = Path.Combine(Path.GetTempPath(), $"LumiaSceneTest_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
        var studioA = new StudioState();
        studioA.ApplyBuiltInPreset(new Vector3(0f, 1f, 0f), Vector3.UnitZ, 0);
        studioA.MasterExposureEV = 0.75f;
        studioA.DarkroomEnabled = true;
        studioA.SceneDimming = 0.62f;
        var ssgiA = new SsgiState { Enabled = true };
        ssgiA.Settings.GIIntensity = 1.85f;
        var grA = new GodRaysState { Enabled = true };
        grA.Settings.Intensity = 0.95f;
        var colorA = new ColorState { GradingEnabled = true };
        colorA.Current.Exposure = 0.35f;
        colorA.Current.Contrast = 0.42f;
        var stageA = new StageDepthState(tmpDir, tmpDir) { Enabled = true, DepthPlane = 0.12f, Opacity = 0.88f };
        var partA = new ParticlesState { Enabled = true, Density = 0.64f, ParticleType = 2 };
        var vfA = new ViewfinderPresetDto
        {
            Style = 4, Opacity = 0.92f, Scale = 1.15f, ShowGrid = true, ShowDateStamp = true, CustomCameraLabel = "LUMIA-X"
        };
        var stA = new StickersPresetDto
        {
            AboveViewfinder = false,
            Layers = [new StickerLayerPresetDto { Enabled = true, FileName = @"..\..\secret\13_Sakura_Blossom_Cluster.png", PosX = 0.25f, PosY = 0.75f, Scale = 0.40f, Opacity = 0.90f, RotationDeg = 15f }]
        };

        string filePath = Path.Combine(tmpDir, "roundtrip_scene.json");
        FullScenePresetDto.SaveToFile(filePath, studioA, ssgiA, grA, colorA, new Vector3(0f, 1f, 0f), Vector3.UnitZ, stageA, partA,
            viewfinderEnabled: true, viewfinder: vfA, stickersEnabled: true, stickers: stA);

        var studioB = new StudioState();
        var ssgiB = new SsgiState();
        var grB = new GodRaysState();
        var colorB = new ColorState();
        var stageB = new StageDepthState(tmpDir, tmpDir);
        var partB = new ParticlesState();
        bool vfEnabledB = false;
        ViewfinderPresetDto? vfB = null;
        bool stEnabledB = false;
        StickersPresetDto? stB = null;

        bool ok = FullScenePresetDto.LoadFromFile(filePath, studioB, ssgiB, grB, colorB, new Vector3(0f, 1f, 0f), Vector3.UnitZ, stageB, partB,
            (en, v) => { vfEnabledB = en; vfB = v; },
            (en, s) => { stEnabledB = en; stB = s; });
        Assert(ok, "LoadFromFile should succeed");
        AssertClose(studioB.MasterExposureEV, 0.75, 1e-4, "Loaded MasterExposureEV");
        Assert(studioB.DarkroomEnabled, "Loaded DarkroomEnabled");
        Assert(studioB.Lights.Count == studioA.Lights.Count, "Loaded Light count mismatch");
        AssertClose(ssgiB.Settings.GIIntensity, 1.85, 1e-4, "Loaded SSGI GIIntensity");
        AssertClose(grB.Settings.Intensity, 0.95, 1e-4, "Loaded GodRays Intensity");
        AssertClose(colorB.Current.Exposure, 0.35, 1e-4, "Loaded Color Exposure");
        AssertClose(stageB.DepthPlane, 0.12, 1e-4, "Loaded StageDepth DepthPlane");
        Assert(partB.ParticleType == 2, "Loaded Particles ParticleType");
        Assert(vfEnabledB && vfB != null && vfB.Style == 4 && vfB.CustomCameraLabel == "LUMIA-X", "Loaded Viewfinder mismatch");
        Assert(stEnabledB && stB != null && !stB.AboveViewfinder && stB.Layers.Count == 1, "Loaded Stickers mismatch");
        Assert(stB!.Layers[0].FileName == "13_Sakura_Blossom_Cluster.png", $"Sticker FileName must strip path: {stB.Layers[0].FileName}");

        // Clipboard share code roundtrip
        string code = FullScenePresetDto.ExportToClipboardCode(studioA, ssgiA, grA, colorA, new Vector3(0f, 1f, 0f), Vector3.UnitZ, stageA, partA,
            viewfinderEnabled: true, viewfinder: vfA, stickersEnabled: true, stickers: stA);
        Assert(code.StartsWith("LUMIA1:", StringComparison.Ordinal), "Clipboard code must start with LUMIA1:");
        var studioC = new StudioState();
        var ssgiC = new SsgiState();
        var grC = new GodRaysState();
        var colorC = new ColorState();
        bool vfEnabledC = false;
        StickersPresetDto? stC = null;
        bool codeOk = FullScenePresetDto.ImportFromClipboardCode(code, studioC, ssgiC, grC, colorC, new Vector3(0f, 1f, 0f), Vector3.UnitZ,
            onApplyViewfinder: (en, _) => vfEnabledC = en,
            onApplyStickers: (_, s) => stC = s);
        Assert(codeOk, "ImportFromClipboardCode should succeed");
        AssertClose(colorC.Current.Contrast, 0.42, 1e-4, "Imported Clipboard Color Contrast");
        Assert(vfEnabledC && stC != null && stC.Layers.Count == 1, "Imported Clipboard Viewfinder/Stickers mismatch");
    }
    finally
    {
        try { Directory.Delete(tmpDir, recursive: true); } catch { }
    }
});

// ----------------------------------------------------------------------------
// 9. SupportReportBuilder (Privacy Redaction & Diagnostic Formatting)
// ----------------------------------------------------------------------------
RunTest("SupportReportBuilder: Redacts Windows user profile & formats channels", () =>
{
    string redacted = SupportReportBuilder.RedactUserPath(
        @"C:\Users\SecretPlayer\AppData\Roaming\XIVLauncher\pluginConfigs",
        @"C:\Users\SecretPlayer");
    Assert(redacted == @"<USER>\AppData\Roaming\XIVLauncher\pluginConfigs", $"Unexpected redaction: {redacted}");

    var report = SupportReportBuilder.Build(new SupportReportInput(
        PluginVersion: "1.0.0",
        BridgeVersionFormatted: "v1.0.0",
        BridgeLoaderState: "Ready",
        BridgeLoaderDetail: "Loaded OK",
        ReShadeBasePath: @"D:\FFXIV\game",
        ShaderTargetDir: @"D:\FFXIV\game\reshade-shaders\Shaders",
        ShadersInstalled: 8,
        ShadersTotal: 8,
        AnyMissingOrOutdated: false,
        HasDuplicateOrMisplaced: false,
        InGpose: true,
        HasCamera: true,
        CameraBasisSource: "LiveGame",
        CameraFovDeg: 45.0f,
        CameraRollDeg: 0.0f,
        EngineV2Alive: true,
        SwapchainWidth: 3840,
        SwapchainHeight: 2160,
        SwapchainFormat: "R10G10B10A2_UNORM",
        PreUiState: "Active",
        GBufferState: "Active",
        PreTonemapState: "Active",
        Channels:
        [
            new SupportChannelReport("Ch1 StudioLight", "ShaderEnabled", true, 0, null),
            new SupportChannelReport("Ch9 Particles", "BridgeNotInstalled", true, 2, "OpenStatus: FileNotFoundException - Missing"),
        ]));

    Assert(report.Contains("Lumia Studio Support / Diagnostic Report", StringComparison.Ordinal), "Missing header");
    Assert(report.Contains("3840x2160 (R10G10B10A2_UNORM)", StringComparison.Ordinal), "Missing swapchain info");
    Assert(report.Contains("Ch1 StudioLight", StringComparison.Ordinal), "Missing Ch1 row");
    Assert(report.Contains("Errors: 2 (last: OpenStatus:", StringComparison.Ordinal), "Missing IPC error detail");
});

// ----------------------------------------------------------------------------
// 10. UserPresetStore (Subfolder Grouping, Move, Containment & Folder Colors)
// ----------------------------------------------------------------------------
RunTest("UserPresetStore: Create/Scan/Move/Delete groups & hex color roundtrip", () =>
{
    string tmpDir = Path.Combine(Path.GetTempPath(), $"LumiaGroupTest_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
        Assert(UserPresetStore.TryCreateGroup(tmpDir, "Portraits", out string grpA, out _), "Create Portraits group");
        Assert(grpA == "Portraits", $"Expected Portraits, got {grpA}");
        Assert(UserPresetStore.TryCreateGroup(tmpDir, "Outdoor", out string grpB, out _), "Create Outdoor group");

        Assert(UserPresetStore.TryResolveSavePath(tmpDir, null, "RootLook", "Fallback", out string rootPath, out string sg0, out string sn0), "Resolve root save");
        Assert(string.IsNullOrEmpty(sg0) && sn0 == "RootLook", "Root group/name mismatch");
        File.WriteAllText(rootPath, "{}");

        Assert(UserPresetStore.TryResolveSavePath(tmpDir, "Portraits", "StudioA", "Fallback", out string grpPath, out string sg1, out string sn1), "Resolve grouped save");
        Assert(sg1 == "Portraits" && sn1 == "StudioA", "Grouped save mismatch");
        File.WriteAllText(grpPath, "{}");

        var snap = UserPresetStore.Scan(tmpDir);
        Assert(snap.Groups.Count == 2, $"Expected 2 groups (including empty Outdoor), got {snap.Groups.Count}");
        Assert(snap.Entries.Count == 2, $"Expected 2 entries, got {snap.Entries.Count}");
        Assert(snap.Entries.Any(e => e.RelativeKey == "RootLook" && e.Group == string.Empty), "Missing RootLook");
        Assert(snap.Entries.Any(e => e.RelativeKey == "Portraits/StudioA" && e.Group == "Portraits"), "Missing Portraits/StudioA");

        // Move root preset into Outdoor
        Assert(UserPresetStore.TryMoveToGroup(tmpDir, rootPath, "Outdoor", out string movedPath, out _), "Move to Outdoor");
        Assert(UserPresetStore.GetRelativeKey(tmpDir, movedPath) == "Outdoor/RootLook", "RelativeKey after move");

        // Move back to Ungrouped
        Assert(UserPresetStore.TryMoveToGroup(tmpDir, movedPath, null, out string backPath, out _), "Move back to Ungrouped");
        Assert(UserPresetStore.GetRelativeKey(tmpDir, backPath) == "RootLook", "RelativeKey after return");

        // Outdoor is now empty -> delete should succeed; Portraits has StudioA -> delete must refuse
        Assert(UserPresetStore.TryDeleteEmptyGroup(tmpDir, "Outdoor", out _), "Delete empty Outdoor should succeed");
        Assert(!UserPresetStore.TryDeleteEmptyGroup(tmpDir, "Portraits", out _), "Delete non-empty Portraits must fail");

        // Hex color roundtrip
        var sample = new Vector3(0.98f, 0.66f, 0.82f);
        string hex = UserPresetStore.FormatHexColor(sample);
        Assert(UserPresetStore.TryParseHexColor(hex, out var parsed), $"Hex parse failed for {hex}");
        AssertClose(parsed.X, sample.X, 0.01, "Hex R");
        AssertClose(parsed.Y, sample.Y, 0.01, "Hex G");
        AssertClose(parsed.Z, sample.Z, 0.01, "Hex B");
    }
    finally
    {
        try { Directory.Delete(tmpDir, recursive: true); } catch { }
    }
});

// ----------------------------------------------------------------------------
// 11. StarterLooks Catalog (Seasonal Presets + Valid CameraIds)
// ----------------------------------------------------------------------------
RunTest("StarterLooks: 35 Color Grade Looks (incl. 4 Seasons x 5) & valid CameraIds", () =>
{
    var camCat = new CameraCatalog();
    Assert(StarterLooks.ColorGradeCount == 35, $"Expected 35 Color Grade Looks, got {StarterLooks.ColorGradeCount}");
    foreach (string season in new[] { "Spring", "Summer", "Autumn", "Winter" })
    {
        int count = StarterLooks.All.Count(r => string.Equals(r.Brand, season, StringComparison.OrdinalIgnoreCase));
        Assert(count == 5, $"Expected 5 presets for {season}, got {count}");
    }
    var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var recipe in StarterLooks.All)
    {
        string key = $"[{recipe.Brand}] {recipe.Name}";
        Assert(seenKeys.Add(key), $"Duplicate StarterLook key: {key}");
        var cam = camCat.GetById(recipe.CameraId);
        Assert(string.Equals(cam.Id, recipe.CameraId, StringComparison.OrdinalIgnoreCase),
            $"StarterLook '{key}' references unknown CameraId '{recipe.CameraId}'");
    }
});

// ----------------------------------------------------------------------------
// 12. StageDepth IPC v2 (Optical Bokeh & Edge Light Wrap) + Preset Roundtrip
// ----------------------------------------------------------------------------
RunTest("IPC & Preset: StageDepthBridgeIpc v2 Bokeh/Wrap publish + DTO roundtrip", () =>
{
    using var ipc = new StageDepthBridgeIpc();
    Assert(ipc.IsReady, "StageDepthBridgeIpc should initialize MMF cleanly.");

    var s = new StageDepthState(string.Empty, string.Empty)
    {
        Enabled = true,
        BlurRadius = 6.5f,
        BokehHighlight = 0.72f,
        LightWrapStrength = 0.54f,
        LightWrapRadius = 0.60f,
        ShowLightWrapPreview = true,
    };

    ipc.Publish(active: true, s, effectiveRotRad: 0f, requestEnableSeq: 7u);

    using (var mmf = MemoryMappedFile.OpenExisting(StageDepthBridgeIpc.IpcName, MemoryMappedFileRights.Read))
    using (var view = mmf.CreateViewAccessor(0, BridgeAbiContract.HSDBridgeDataV1Size, MemoryMappedFileAccess.Read))
    {
        view.Read(0, out HSDBridgeDataV1 snap);
        Assert(snap.Magic == StageDepthBridgeIpc.IpcMagic, "StageDepth Magic mismatch");
        Assert(snap.Version == StageDepthBridgeIpc.IpcVersion, "StageDepth Version mismatch");
        Assert((snap.Sequence & 1u) == 0u && snap.Sequence >= 2u, $"Expected even sequence >= 2, got {snap.Sequence}");
        unsafe
        {
            AssertClose(snap.Color1[1], 6.5, 1e-4, "BlurRadius");
            AssertClose(snap.Wrap0[0], 0.54, 1e-4, "LightWrapStrength");
            AssertClose(snap.Wrap0[1], 0.60, 1e-4, "LightWrapRadius");
            AssertClose(snap.Wrap0[2], 0.72, 1e-4, "BokehHighlight");
            AssertClose(snap.Wrap0[3], 1.00, 1e-4, "ShowLightWrapPreview");
        }
    }

    var dto = StageDepthPresetDto.FromState(s);
    var restored = new StageDepthState(string.Empty, string.Empty);
    dto.ApplyTo(restored);
    AssertClose(restored.BlurRadius, 6.5, 1e-4, "DTO BlurRadius");
    AssertClose(restored.BokehHighlight, 0.72, 1e-4, "DTO BokehHighlight");
    AssertClose(restored.LightWrapStrength, 0.54, 1e-4, "DTO LightWrapStrength");
    AssertClose(restored.LightWrapRadius, 0.60, 1e-4, "DTO LightWrapRadius");
});

// ----------------------------------------------------------------------------
// 13. GodRays Mist IPC v2 + Color Optical Finish (Pro-Mist / Streak) IPC v5
// ----------------------------------------------------------------------------
RunTest("IPC & Preset: GodRays Mist v2 + Color Optical Finish v5 seqlock & JSON roundtrip", () =>
{
    using var grIpc = new GodRaysBridgeIpc();
    Assert(grIpc.IsReady, "GodRaysBridgeIpc should initialize MMF cleanly.");
    var gr = new GodRaysState { Enabled = true };
    gr.Settings.MistDensity = 0.58f;
    gr.Settings.MistStartMeters = 6.5f;
    gr.Settings.MistRangeMeters = 42.0f;
    gr.Settings.MistHeightFade = 0.45f;
    gr.Settings.MistSkyProtect = 0.60f;
    gr.Settings.MistSunScatter = 0.72f;
    gr.Settings.MistTint = new Vector3(0.92f, 0.80f, 0.64f);

    grIpc.Publish(gr, active: true, directionalMode: true, new Vector2(0.5f, -0.5f), effectiveIntensity: 0f, enableReqSeq: 1u);
    using (var mmf = MemoryMappedFile.OpenExisting(GodRaysBridgeIpc.IpcName, MemoryMappedFileRights.Read))
    using (var view = mmf.CreateViewAccessor(0, BridgeAbiContract.HGRBridgeDataV1Size, MemoryMappedFileAccess.Read))
    {
        view.Read(0, out HGRBridgeDataV1 snap);
        Assert(snap.Magic == GodRaysBridgeIpc.IpcMagic, "GodRays Magic mismatch");
        Assert(snap.Version == GodRaysBridgeIpc.IpcVersion, "GodRays Version mismatch");
        unsafe
        {
            AssertClose(snap.Mist0[0], 0.58, 1e-4, "MistDensity");
            AssertClose(snap.Mist0[1], 6.50, 1e-4, "MistStartMeters");
            AssertClose(snap.Mist0[2], 42.0, 1e-4, "MistRangeMeters");
            AssertClose(snap.Mist1[3], 0.60, 1e-4, "MistSkyProtect");
            Assert(snap.FlagsInt[3] == 720, $"SunScatter expected 720, got {snap.FlagsInt[3]}");
        }
    }

    var cs = new ColorState();
    cs.Current.ProMistStrength = 0.42f;
    cs.Current.ProMistSpread = 1.25f;
    cs.Current.StreakStrength = 0.68f;
    cs.Current.StreakLength = 1.40f;
    cs.Current.StreakThreshold = 0.74f;
    cs.Current.StreakTint = new Vector3(1.00f, 0.76f, 0.42f);
    cs.Current.LeakStyle = 3;
    cs.Current.LeakIntensity = 0.52f;
    cs.Current.LeakAngle = 137.5f;
    cs.Current.LeakSpread = 0.64f;

    using var colIpc = new ColorBridgeIpc();
    cs.Current.StreakAngle = 32.5f;
    cs.Current.StreakFollowRoll = true;
    Assert(colIpc.IsReady, "ColorBridgeIpc should initialize MMF cleanly.");
    colIpc.Publish(cs, active: true, requestEnableSeq: 0u, trackedSubjectMeters: 3.0f, effectiveStreakAngleDeg: -57.5f);
    using (var mmf = MemoryMappedFile.OpenExisting(ColorBridgeIpc.IpcMapName, MemoryMappedFileRights.Read))
    using (var view = mmf.CreateViewAccessor(0, BridgeAbiContract.HCBridgeDataV1Size, MemoryMappedFileAccess.Read))
    {
        view.Read(0, out HCBridgeDataV1 cSnap);
        Assert(cSnap.Magic == ColorBridgeIpc.IpcMagic, "Color Magic mismatch");
        Assert(cSnap.Version == ColorBridgeIpc.IpcVersion, "Color Version mismatch");
        unsafe
        {
            AssertClose(cSnap.Leak0[0], 0.52,  1e-4, "LeakIntensity");
            AssertClose(cSnap.Leak0[1], 3.00,  1e-4, "LeakStyle");
            AssertClose(cSnap.Leak0[2], 137.5, 1e-4, "LeakAngle");
            AssertClose(cSnap.Leak0[3], 0.64,  1e-4, "LeakSpread");
            AssertClose(cSnap.UserHSL[23], -57.5, 1e-4, "Packed StreakAngle (UserHSL[5].w)");
        }
    }

    var cloned = cs.Current.DeepClone();
    AssertClose(cloned.ProMistStrength, 0.42, 1e-4, "Clone ProMistStrength");
    AssertClose(cloned.ProMistSpread, 1.25, 1e-4, "Clone ProMistSpread");
    AssertClose(cloned.StreakStrength, 0.68, 1e-4, "Clone StreakStrength");
    AssertClose(cloned.StreakLength, 1.40, 1e-4, "Clone StreakLength");
    AssertClose(cloned.StreakThreshold, 0.74, 1e-4, "Clone StreakThreshold");
    AssertClose(cloned.StreakAngle, 32.5, 1e-4, "Clone StreakAngle");
    Assert(cloned.StreakFollowRoll, "Clone StreakFollowRoll");
    AssertClose(cloned.StreakTint.X, 1.00, 1e-4, "Clone StreakTint.X");
    Assert(cloned.LeakStyle == 3, "Clone LeakStyle");
    AssertClose(cloned.LeakIntensity, 0.52, 1e-4, "Clone LeakIntensity");
    AssertClose(cloned.LeakAngle, 137.5, 1e-4, "Clone LeakAngle");
    AssertClose(cloned.LeakSpread, 0.64, 1e-4, "Clone LeakSpread");
});

// ----------------------------------------------------------------------------
// 14. Optics DoF Swirly Vintage Bokeh (Zero-ABI-Break Bit Packing + Roundtrip)
// ----------------------------------------------------------------------------
RunTest("IPC & Preset: OpticsBridgeIpc Swirly Bokeh bit-packing & JSON roundtrip", () =>
{
    using var optIpc = new OpticsBridgeIpc();
    Assert(optIpc.IsReady, "OpticsBridgeIpc should initialize MMF cleanly.");

    var opt = new OpticsDofSettings
    {
        SwirlStrength = 0.85f,
        SwirlSafeZone = 0.25f,
        CatEye = 0.60f,
        EdgeBright = 0.40f,
        PortraitAutoBlur = true,
        PortraitFNumber = 2.8f,
        PortraitSubjectZone = 1.25f,
        PortraitBgFalloff = 0.80f,
        PortraitBlurForeground = true,
    };

    AssertClose(OpticsDofSettings.ComputePortraitBlurStrength(1.4f),  1.0,   1e-4, "Depth Control f/1.4 -> 100%");
    AssertClose(OpticsDofSettings.ComputePortraitBlurStrength(16.0f), 0.0,   1e-4, "Depth Control f/16 -> 0%");
    float expectedF28 = OpticsDofSettings.ComputePortraitBlurStrength(2.8f);
    Assert(expectedF28 > 0.40f && expectedF28 < 0.50f, $"Depth Control f/2.8 should be ~0.45, got {expectedF28}");

    optIpc.Publish(opt, active: true, effectiveFocalMm: 58f, new Vector2(0.5f, 0.45f), debugMode: 0, requestEnableSeq: 0u, stackMode: 1u, stackEpoch: 1234u);

    using (var mmf = MemoryMappedFile.OpenExisting(OpticsBridgeIpc.IpcMapName, MemoryMappedFileRights.Read))
    using (var view = mmf.CreateViewAccessor(0, BridgeAbiContract.HOBridgeDataV1Size, MemoryMappedFileAccess.Read))
    {
        view.Read(0, out HOBridgeDataV1 snap);
        Assert(snap.Magic == OpticsBridgeIpc.IpcMagic, "Optics Magic mismatch");
        Assert(snap.Version == OpticsBridgeIpc.IpcVersion, "Optics Version mismatch");
        unsafe
        {
            int raw = snap.BokehInt[3];
            Assert(raw >= 0, $"BokehInt[3] bit 31 must stay 0 for FXC safety, got {raw}");
            uint u = (uint)raw;
            Assert((u & 3u) == 1u, "StackMode unpack mismatch");
            Assert(((u >> 4) & 0x3FFFu) == 1234u, "StackEpoch unpack mismatch");
            Assert(((u >> 18) & 0x7Fu) == 85u, "SwirlStrength unpack mismatch");
            Assert(((u >> 25) & 0x3Fu) == 15u, "SwirlSafeZone unpack mismatch");

            uint pFlags = snap.Pad0;
            Assert((pFlags & 0xFFFFu) == 800u, "PortraitBgFalloff mm mismatch");
            Assert((pFlags & (1u << 16)) != 0u, "PortraitBlurForeground bit mismatch");
            Assert((pFlags & (1u << 17)) != 0u, "PortraitApplyToStack bit mismatch");
            uint pStrQ = (pFlags >> 18) & 0xFFu;
            Assert(pStrQ >= 1u && pStrQ <= 201u, $"PortraitBlurStrength quantized out of range: {pStrQ}");
            AssertClose((pStrQ - 1u) * 0.005, expectedF28, 0.006, "PortraitBlurStrength unpack mismatch");
            AssertClose(snap.Focus0[3], 1.25, 1e-4, "PortraitSubjectZone mismatch");
        }
    }

    var cs = new ColorState();
    cs.Current.Optics.SwirlStrength = 0.95f;
    cs.Current.Optics.SwirlSafeZone = 0.22f;
    cs.Current.Optics.PortraitFNumber = 4.0f;
    var cloned = cs.Current.DeepClone();
    AssertClose(cloned.Optics.SwirlStrength, 0.95, 1e-4, "Clone SwirlStrength");
    AssertClose(cloned.Optics.SwirlSafeZone, 0.22, 1e-4, "Clone SwirlSafeZone");
    AssertClose(cloned.Optics.PortraitFNumber, 4.0, 1e-4, "Clone PortraitFNumber");
});

// ----------------------------------------------------------------------------
// 15. Social Live Viewfinder Preset (Instagram/TikTok Live + Avatar + 10 Chats)
// ----------------------------------------------------------------------------
RunTest("Preset: ViewfinderPresetDto Social Live Broadcast (IG/TikTok + Avatar + Chat) sanitize", () =>
{
    var dto = new ViewfinderPresetDto
    {
        Style = 9, // Twitch
        CaptureMode = 1, // Creator PoV
        CustomCameraLabel = "heles_chan",
        LiveViewers = "2.8K",
        LiveLikes = "15.2K",
        LiveAvatarFile = @"..\..\evil\heles_avatar.png",
        LiveMaxComments = 12, // should clamp to 10
        LiveComments = Enumerable.Range(1, 12).Select(i => new LiveChatEntry { Username = $"u{i}", Message = $"msg{i}" }).ToList(),
    };

    var clean = dto.CloneSanitized();
    Assert(clean.Style == 9, $"Expected style 9, got {clean.Style}");
    Assert(clean.CaptureMode == 1, $"Expected Creator PoV (1), got {clean.CaptureMode}");
    Assert(clean.LiveAvatarFile == "heles_avatar.png", $"Avatar path traversal not stripped: {clean.LiveAvatarFile}");
    Assert(clean.LiveMaxComments == 10, $"Expected LiveMaxComments clamped to 10, got {clean.LiveMaxComments}");
    Assert(clean.LiveComments != null && clean.LiveComments.Count == 10, "Expected LiveComments capped at 10");
    Assert(ViewfinderRenderer.StyleNames.Length == 12, $"Expected 12 Overlay styles, got {ViewfinderRenderer.StyleNames.Length}");

    var feedDto = new ViewfinderPresetDto
    {
        Style = 11, // TikTok FYP
        SocialCaption = new string('A', 200),
        SocialAudio = new string('B', 120),
        SocialComments = " 1,747 ",
        SocialBookmarks = " 90.1K ",
        SocialShares = " 85.8K ",
    };
    var cleanFeed = feedDto.CloneSanitized();
    Assert(cleanFeed.Style == 11, $"Expected style 11 (TikTok FYP), got {cleanFeed.Style}");
    Assert(cleanFeed.SocialCaption.Length == 160, $"Expected caption capped at 160, got {cleanFeed.SocialCaption.Length}");
    Assert(cleanFeed.SocialAudio.Length == 80, $"Expected audio capped at 80, got {cleanFeed.SocialAudio.Length}");
    Assert(cleanFeed.SocialComments == "1,747" && cleanFeed.SocialBookmarks == "90.1K" && cleanFeed.SocialShares == "85.8K", "Expected trimmed social feed counters");

    // Avatar circular crop clamping & aspect-preserving square UV math (9:16 portrait, 2x zoom, top pan)
    var cropDto = new ViewfinderPresetDto
    {
        LiveAvatarCropZoom = 9.0f,       // should clamp to 4.0
        LiveAvatarCropOffsetX = -2.0f,   // should clamp to -0.5
        LiveAvatarCropOffsetY = 2.0f,    // should clamp to +0.5
    }.CloneSanitized();
    AssertClose(cropDto.LiveAvatarCropZoom, 4.0, 1e-4, "LiveAvatarCropZoom clamp");
    AssertClose(cropDto.LiveAvatarCropOffsetX, -0.5, 1e-4, "LiveAvatarCropOffsetX clamp");
    AssertClose(cropDto.LiveAvatarCropOffsetY,  0.5, 1e-4, "LiveAvatarCropOffsetY clamp");

    ViewfinderRenderer.ComputeAvatarCropUvRect(1080f, 1920f, zoom: 2.0f, offsetX: -0.9f, offsetY: -0.9f,
        out float u0, out float v0, out float u1, out float v1, out float cox, out float coy);
    Assert(u0 >= 0f && u1 <= 1f && v0 >= 0f && v1 <= 1f, "Avatar crop UV must stay inside [0..1]");
    AssertClose((u1 - u0) * 1080.0, (v1 - v0) * 1920.0, 0.5, "Avatar crop pixel box must stay 1:1 square");
    AssertClose((u1 - u0) * 1080.0, 540.0, 0.5, "2x zoom on 1080x1920 should produce 540x540 crop");
    AssertClose(u0, 0.0, 1e-4, "Clamped left edge should be u0=0");
    AssertClose(v0, 0.0, 1e-4, "Clamped top edge should be v0=0");
    Assert(cox <= 0f && coy <= 0f, "Clamped top-left offsets should stay negative");
});

// ----------------------------------------------------------------------------
// 16. Sphere Light (Type 10 — 3D Neon Orb) Spawn & Omnidirectional Properties
// ----------------------------------------------------------------------------
RunTest("StudioState: Type 10 Sphere Light (3D Neon Orb) spawn defaults & omnidirectional rotation", () =>
{
    var studio = new StudioState();
    bool ok = studio.SpawnLight(10, new Vector3(0f, 1.2f, 0f), Vector3.UnitZ);
    Assert(ok && studio.Lights.Count == 1, "Expected Type 10 Sphere Light to spawn");
    var orb = studio.Lights[0];
    Assert(orb.Type == 10, $"Expected Type 10, got {orb.Type}");
    Assert(orb.VisibleGlow >= 0.95f, $"Expected VisibleGlow >= 0.95 by default, got {orb.VisibleGlow}");
    AssertClose(orb.Size, 0.22, 1e-3, "Default Sphere Neon radius");
    Assert(!StudioState.HasDirectionalOrientation(orb), "Sphere Light must be omnidirectional");
    Assert(StudioState.ComputeLightWorldRotation(orb) == Quaternion.Identity, "Sphere Light rotation must stay Identity");

    // Verify VolumetricFog clone & StudioPresetDto roundtrip (including Type 10 Sphere & Type 1 Spot)
    orb.VolumetricFog = 1.25f;
    var orbCopy = orb.Clone("Orb Copy", Vector3.Zero);
    AssertClose(orbCopy.VolumetricFog, 1.25, 1e-4, "Cloned VolumetricFog");

    var dto = studio.ExportPresetDto(Vector3.Zero, Vector3.UnitZ);
    var studio2 = new StudioState();
    Assert(studio2.ImportPresetDto(dto, Vector3.Zero, Vector3.UnitZ), "ImportPresetDto should preserve Type 10 + VolumetricFog");
    Assert(studio2.Lights.Count == 1 && studio2.Lights[0].Type == 10, "Imported Sphere Light must retain Type 10");
    AssertClose(studio2.Lights[0].VolumetricFog, 1.25, 1e-4, "Imported VolumetricFog");
});

// ----------------------------------------------------------------------------
// 17. GodRays Portrait / Vertical Previewer UV, Angle & Viewport Rect Mapping
// ----------------------------------------------------------------------------
RunTest("GodRaysState: Portrait UV, Angle & Vertical Previewer screen mapping roundtrip", () =>
{
    // rotMode 1 (+90° CW): portrait Top (0.5, 0.0) -> buffer Left (0.0, 0.5)
    var topRot1 = GodRaysState.PortraitUvToBufferUv(new Vector2(0.50f, 0.00f), 1);
    AssertClose(topRot1.X, 0.00, 1e-5, "+90 CW Top -> buffer X=0");
    AssertClose(topRot1.Y, 0.50, 1e-5, "+90 CW Top -> buffer Y=0.5");

    // rotMode 2 (-90° CCW): portrait Top (0.5, 0.0) -> buffer Right (1.0, 0.5)
    var topRot2 = GodRaysState.PortraitUvToBufferUv(new Vector2(0.50f, 0.00f), 2);
    AssertClose(topRot2.X, 1.00, 1e-5, "-90 CCW Top -> buffer X=1");
    AssertClose(topRot2.Y, 0.50, 1e-5, "-90 CCW Top -> buffer Y=0.5");

    // Bidirectional UV & Angle roundtrips across all 3 rotation modes
    var sampleUv = new Vector2(0.23f, 0.14f);
    for (int rot = 0; rot <= 2; rot++)
    {
        var buf = GodRaysState.PortraitUvToBufferUv(sampleUv, rot);
        var back = GodRaysState.BufferUvToPortraitUv(buf, rot);
        AssertClose(back.X, sampleUv.X, 1e-5, $"UV roundtrip X (rot={rot})");
        AssertClose(back.Y, sampleUv.Y, 1e-5, $"UV roundtrip Y (rot={rot})");

        float bufAng = GodRaysState.PortraitAngleToBufferAngle(315f, rot);
        float backAng = GodRaysState.BufferAngleToPortraitAngle(bufAng, rot);
        AssertClose(backAng, 315.0, 1e-4, $"Angle roundtrip (rot={rot})");
    }

    AssertClose(GodRaysState.PortraitAngleToBufferAngle(0f, 1), 270.0, 1e-4, "+90 CW Top angle -> 270");
    AssertClose(GodRaysState.PortraitAngleToBufferAngle(0f, 2),  90.0, 1e-4, "-90 CCW Top angle -> 90");

    // Vertical Previewer screen <-> portrait UV mapping roundtrip (16:9 viewport, 4:5 crop)
    var map = GodRaysState.ComputeVerticalPreviewMapping(1920f, 1080f, rotMode: 1, reqAspect: 0.8f, previewScale: 0.90f, offsetX: 0.15f);
    var scr = map.PortraitUvToScreenPos(sampleUv, Vector2.Zero, new Vector2(1920f, 1080f));
    var backUv = map.ScreenPosToPortraitUv(scr, Vector2.Zero, new Vector2(1920f, 1080f));
    AssertClose(backUv.X, sampleUv.X, 1e-5, "VerticalPreview screen roundtrip X");
    AssertClose(backUv.Y, sampleUv.Y, 1e-5, "VerticalPreview screen roundtrip Y");
});

// ----------------------------------------------------------------------------
// 18. Preset Composer (Mix & Match Ordering, Conflict Cleanup & Safe Copy)
// ----------------------------------------------------------------------------
RunTest("PresetComposer: Combines Lumia modules in optimal order & cleans conflicts safely", () =>
{
    string sampleIni = string.Join("\n", [
        "PreprocessorDefinitions=",
        "Techniques=KeepUI@KeepUI.fx,MartysMods_Launchpad@MartysMods_LAUNCHPAD.fx,MartysMods_MXAO@MartysMods_MXAO.fx,LUT@LUT.fx,Bloom@qUINT_bloom.fx,ADOF@qUINT_dof.fx,VerticalPreviewer@VerticalPreviewer.fx",
        "TechniqueSorting=KeepUI@KeepUI.fx,MartysMods_Launchpad@MartysMods_LAUNCHPAD.fx,MartysMods_MXAO@MartysMods_MXAO.fx,LUT@LUT.fx,Bloom@qUINT_bloom.fx,ADOF@qUINT_dof.fx,VerticalPreviewer@VerticalPreviewer.fx",
        "",
        "[LUT.fx]",
        "fLUT_AmountChroma=0.850000",
    ]);

    var opts = new PresetComposeOptions
    {
        IncludeLighting = true,
        IncludeSsgi = false,
        IncludeStageDepth = false,
        IncludeGodRays = false,
        IncludeParticles = false,
        IncludeOpticsDof = true,
        IncludeColorStudio = false,
        IncludeVerticalPreview = true,
        DisableConflictingExternal = true,
        NativePreUiEnabled = true,
        SaveAsSafeCopy = true,
    };

    string composed = PresetComposer.ComposePresetContent(sampleIni, opts, out var summary);
    Assert(summary.AddedLumiaCount == 3, $"Expected 3 Lumia modules, got {summary.AddedLumiaCount}");
    Assert(summary.PreservedExternalCount == 4, $"Expected 4 external shaders (Launchpad + MXAO + LUT + Bloom), got {summary.PreservedExternalCount}");
    Assert(summary.RemovedConflictCount == 3, $"Expected 3 conflicts cleaned (KeepUI + ADOF + VerticalPreviewer), got {summary.RemovedConflictCount}");

    string techLine = composed.Split('\n').First(l => l.StartsWith("Techniques=", StringComparison.Ordinal))["Techniques=".Length..];
    string[] order = techLine.Split(',');
    Assert(order[0] == "MartysMods_Launchpad@MartysMods_LAUNCHPAD.fx", $"Launchpad must be #1, got {order[0]}");
    Assert(order[1] == PresetComposer.TechStudioLight, $"StudioLight must be #2 after Launchpad, got {order[1]}");
    Assert(order[2] == "MartysMods_MXAO@MartysMods_MXAO.fx", $"MXAO must be before OpticsDOF, got {order[2]}");
    Assert(order[3] == PresetComposer.TechOpticsDof, $"OpticsDOF must be after MXAO, got {order[3]}");
    Assert(order[^1] == PresetComposer.TechVerticalPreview, $"VerticalPreview must be last, got {order[^1]}");
    Assert(order.Contains("LUT@LUT.fx") && order.Contains("Bloom@qUINT_bloom.fx"), "External LUT & Bloom must be preserved");
    Assert(composed.Contains("fLUT_AmountChroma=0.850000", StringComparison.Ordinal), "External shader parameters must remain untouched");
});

// ----------------------------------------------------------------------------
// 19. ReShadeComposerIpc Command Publish & Seqlock Verification
// ----------------------------------------------------------------------------
RunTest("IPC: ReShadeComposerIpc v2 SPSC ring buffers preserve rapid commands", () =>
{
    using var ipc = new ReShadeComposerIpc();
    Assert(ipc.IsReady, "ReShadeComposerIpc should initialize MMF cleanly.");

    uint seq1 = ipc.RequestSetPreset(@"C:\FFXIV\reshade-presets\MyLook.ini");
    uint seq2 = ipc.RequestAutoSortLumia();
    uint seq3 = ipc.RequestReorderTechnique(12, 0);
    uint seq4 = ipc.RequestUndoOrder();
    uint seq5 = ipc.RequestRedoOrder();
    uint seq6 = ipc.RequestSetTechniqueState("ChromaticAberration", 4, true, "Prism.fx");
    Assert(seq1 == 1u && seq2 == 2u && seq3 == 3u && seq4 == 4u && seq5 == 5u && seq6 == 6u,
        $"Expected sequential cmdSeq 1..6, got {seq1},{seq2},{seq3},{seq4},{seq5},{seq6}");

    using var verifyMmf = MemoryMappedFile.OpenExisting(ReShadeComposerIpc.CmdMapName, MemoryMappedFileRights.Read);
    using var verifyView = verifyMmf.CreateViewAccessor(0, BridgeAbiContract.HCompCmdQueueV2Size, MemoryMappedFileAccess.Read);
    unsafe
    {
        byte* raw = null;
        verifyView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
        try
        {
            HCompCmdQueueV2* q = (HCompCmdQueueV2*)(raw + verifyView.PointerOffset);
            Assert(q->Magic == ReShadeComposerIpc.CmdMagic, "Composer CmdQueue magic mismatch.");
            Assert(q->Version == ReShadeComposerIpc.CmdVersion, "Composer CmdQueue version mismatch.");
            Assert(q->Capacity == ReShadeComposerIpc.CmdQueueCapacity, "Composer CmdQueue capacity mismatch.");
            Assert(q->WriteIdx == 6u, $"Expected WriteIdx=6, got {q->WriteIdx}");

            HCompCmdSlotV2* slots = (HCompCmdSlotV2*)q->Slots;
            Assert(slots[0].CmdSeq == 1u && slots[0].CmdType == ReShadeComposerIpc.CmdSetPreset, "Slot 0 overwritten or invalid.");
            Assert(slots[1].CmdSeq == 2u && slots[1].CmdType == ReShadeComposerIpc.CmdAutoSort, "Slot 1 overwritten or invalid.");
            Assert(slots[2].CmdSeq == 3u && slots[2].CmdType == ReShadeComposerIpc.CmdReorderTech && slots[2].Arg0 == 12 && slots[2].Arg1 == 0, "Slot 2 invalid.");
            Assert(slots[3].CmdSeq == 4u && slots[3].CmdType == ReShadeComposerIpc.CmdUndoOrder, "Slot 3 invalid.");
            Assert(slots[4].CmdSeq == 5u && slots[4].CmdType == ReShadeComposerIpc.CmdRedoOrder, "Slot 4 invalid.");
            Assert(slots[5].CmdSeq == 6u && slots[5].CmdType == ReShadeComposerIpc.CmdSetTech && slots[5].Arg0 == 4 && slots[5].Arg1 == 1, "Slot 5 invalid.");
        }
        finally
        {
            if (raw != null) verifyView.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    uint pseq1 = ipc.RequestInspectEffect("Bloom.fx");
    uint pseq2 = ipc.RequestSetUniformFloat("Bloom.fx", "fBloomIntensity", 1, 0.75f);
    uint pseq3 = ipc.RequestSetPerformanceMode(false);
    Assert(pseq1 == 1u && pseq2 == 2u && pseq3 == 3u, "Param cmdSeq mismatch.");

    using var pMmf = MemoryMappedFile.OpenExisting(ReShadeComposerIpc.ParamCmdMapName, MemoryMappedFileRights.Read);
    using var pView = pMmf.CreateViewAccessor(0, BridgeAbiContract.HCompParamCmdQueueV2Size, MemoryMappedFileAccess.Read);
    unsafe
    {
        byte* raw = null;
        pView.SafeMemoryMappedViewHandle.AcquirePointer(ref raw);
        try
        {
            HCompParamCmdQueueV2* pq = (HCompParamCmdQueueV2*)(raw + pView.PointerOffset);
            Assert(pq->Magic == ReShadeComposerIpc.PCmdMagic && pq->Version == ReShadeComposerIpc.PCmdVersion, "Param CmdQueue header mismatch.");
            Assert(pq->WriteIdx == 3u, $"Expected Param WriteIdx=3, got {pq->WriteIdx}");

            HCompParamCmdSlotV2* pslots = (HCompParamCmdSlotV2*)pq->Slots;
            Assert(pslots[0].CmdType == ReShadeComposerIpc.PCmdInspectEffect, "Param slot 0 mismatch.");
            Assert(pslots[1].CmdType == ReShadeComposerIpc.PCmdSetUniform && pslots[1].ValueType == 1u, "Param slot 1 mismatch.");
            Assert(pslots[2].CmdType == ReShadeComposerIpc.PCmdSetPerfMode && pslots[2].Arg0 == 0, "Param slot 2 mismatch.");
        }
        finally
        {
            if (raw != null) pView.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }
});

RunTest("PresetComposer: Missing TechniqueSorting preserves externals & unified optical rank", () =>
{
    string srcIni = """
        PreprocessorDefinitions=TEST=1
        Techniques=FFKeepUI@KeepUI.fx,MartysMods_DOF@MartysMods_DEPTHOFFIELD.fx,Bloom@qUINT_bloom.fx,LUT@LUT.fx,FFRestoreUI@KeepUI.fx
        [LUT.fx]
        fLUT_AmountChroma=0.800000
        """;

    var opts = new PresetComposeOptions
    {
        IncludeSsgi = true,
        IncludeLighting = true,
        IncludeOpticsDof = true,
        IncludeColorStudio = true,
        IncludeVerticalPreview = true,
        IncludeGodRays = false,
        IncludeStageDepth = false,
        IncludeParticles = false,
        DisableConflictingExternal = true,
        NativePreUiEnabled = false, // Keep FFKeepUI / FFRestoreUI to verify their -10 / 90 ranks
    };

    string composed = PresetComposer.ComposePresetContent(srcIni, opts, out var summary);
    Assert(summary.RemovedConflictCount == 1, $"Expected MartysMods_DOF conflict removed (1), got {summary.RemovedConflictCount}");
    Assert(summary.PreservedExternalCount == 4, $"Expected 4 preserved externals, got {summary.PreservedExternalCount}");

    string? techLine = composed.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Techniques=", StringComparison.Ordinal));
    string? sortLine = composed.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("TechniqueSorting=", StringComparison.Ordinal));
    Assert(techLine != null && sortLine != null, "Both Techniques= and TechniqueSorting= must be present.");

    // Missing TechniqueSorting= must NOT drop external Bloom/LUT/KeepUI!
    Assert(sortLine!.Contains("Bloom@qUINT_bloom.fx") && sortLine.Contains("LUT@LUT.fx"),
        $"Fallback TechniqueSorting dropped external shaders: {sortLine}");

    // Optical rank check: KeepUI (-10) < SSGI (1) < StudioLight (2) < OpticsDOF (8) < ColorStudio (9) < Bloom/LUT (50) < RestoreUI (90) < VerticalPreview (100)
    int iKeep   = techLine!.IndexOf("FFKeepUI@KeepUI.fx", StringComparison.Ordinal);
    int iSsgi   = techLine.IndexOf("Lumia_SSGI_Studio", StringComparison.Ordinal);
    int iLight  = techLine.IndexOf("Lumia_StudioLight", StringComparison.Ordinal);
    int iDof    = techLine.IndexOf("Lumia_OpticsDOF", StringComparison.Ordinal);
    int iColor  = techLine.IndexOf("Lumia_ColorStudio", StringComparison.Ordinal);
    int iBloom  = techLine.IndexOf("Bloom@qUINT_bloom.fx", StringComparison.Ordinal);
    int iRest   = techLine.IndexOf("FFRestoreUI@KeepUI.fx", StringComparison.Ordinal);
    int iVert   = techLine.IndexOf("Lumia_VerticalPreview", StringComparison.Ordinal);
    Assert(iKeep >= 0 && iKeep < iSsgi && iSsgi < iLight && iLight < iDof && iDof < iColor && iColor < iBloom && iBloom < iRest && iRest < iVert,
        $"Unexpected optical pipeline order: {techLine}");

    // Verify expanded DoF detection + AA/GI ranks
    Assert(PresetComposer.IsExternalDof("MartysMods_DOF@MartysMods_DEPTHOFFIELD.fx"), "MartysMods_DOF must be detected");
    Assert(PresetComposer.IsExternalDof("FocalDOF@FocalDOF.fx"), "FocalDOF must be detected");
    Assert(PresetComposer.IsExternalDof("RingDOF@DOF.fx"), "DOF.fx must be detected");
    Assert(PresetComposer.ComputeSortRank("ZN_SDIL@ZN_GI.fx") == 3, "ZN_GI must rank 3");
    Assert(PresetComposer.ComputeSortRank("HQAA@HQAA.fx") == 7, "HQAA must rank 7");
    Assert(PresetComposer.ComputeSortRank("TAA@TAA.fx") == 7, "TAA must rank 7");
});

RunTest("PresetComposer: SafeCopy on *_Lumia.ini creates .bak, atomic write, and prefers newer INI", () =>
{
    string tmpDir = Path.Combine(Path.GetTempPath(), $"LumiaCompTest_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
        string existingLumia = Path.Combine(tmpDir, "MyLook_Lumia.ini");
        File.WriteAllText(existingLumia, "Techniques=Bloom@qUINT_bloom.fx\nTechniqueSorting=Bloom@qUINT_bloom.fx,ADOF@qUINT_dof.fx\n");

        var opts = new PresetComposeOptions { SaveAsSafeCopy = true, IncludeOpticsDof = true, DisableConflictingExternal = true };
        bool ok = PresetComposer.TryComposePresetFile(existingLumia, opts, out string outPath, out _, out string msg);
        Assert(ok, $"TryComposePresetFile failed: {msg}");
        Assert(string.Equals(outPath, existingLumia, StringComparison.OrdinalIgnoreCase), "Existing *_Lumia.ini should update in place.");
        Assert(File.Exists(existingLumia + ".bak"), "Overwriting *_Lumia.ini must still create a .bak backup.");
        Assert(!File.Exists(existingLumia + ".tmp"), "Atomic write must not leave .tmp file behind.");

        string written = File.ReadAllText(outPath);
        string? sortLine = written.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("TechniqueSorting=", StringComparison.Ordinal));
        Assert(sortLine != null && sortLine.Contains("ADOF@qUINT_dof.fx"), "Conflicting external shader should remain in TechniqueSorting=.");

        // TryDetectActivePresetPath should pick newer GShade.ini over older ReShade.ini
        string presetOld = Path.Combine(tmpDir, "old.ini");
        string presetNew = Path.Combine(tmpDir, "new.ini");
        File.WriteAllText(presetOld, "Techniques=\n");
        File.WriteAllText(presetNew, "Techniques=\n");

        string rsIni = Path.Combine(tmpDir, "ReShade.ini");
        string gsIni = Path.Combine(tmpDir, "GShade.ini");
        File.WriteAllText(rsIni, "[GENERAL]\nPresetPath=old.ini\n");
        File.WriteAllText(gsIni, "[GENERAL]\nPresetPath=new.ini\n");
        File.SetLastWriteTimeUtc(rsIni, DateTime.UtcNow.AddMinutes(-10));
        File.SetLastWriteTimeUtc(gsIni, DateTime.UtcNow);

        bool detected = PresetComposer.TryDetectActivePresetPath(tmpDir, out string detPath, out string srcIni);
        Assert(detected && srcIni == "GShade.ini" && detPath.EndsWith("new.ini", StringComparison.OrdinalIgnoreCase),
            $"Expected newer GShade.ini -> new.ini, got {srcIni} -> {detPath}");
    }
    finally
    {
        try { Directory.Delete(tmpDir, recursive: true); } catch { }
    }
});

RunTest("StageDepth: Optical Stack parallax shift bypasses manual blur and sets edge-clamp metadata", () =>
{
    var s = new StageDepthState(string.Empty, string.Empty)
    {
        OffsetX = 0.10f,
        OffsetY = -0.05f,
        BlurRadius = 4.5f,
        InvertMask = false,
        DebugMask = false
    };

    // Normal mode (not stacking): preserve user Offset and BlurRadius, bit 3 cleared
    var live = StageDepthBridgeIpc.ComputeEffectiveStackParams(s, 0.025f, -0.015f, isOpticalStack: false);
    AssertClose(live.OffsetX, 0.10, 1e-5, "Live OffsetX must remain unshifted");
    AssertClose(live.OffsetY, -0.05, 1e-5, "Live OffsetY must remain unshifted");
    AssertClose(live.BlurRadius, 4.5, 1e-5, "Live BlurRadius must be preserved");
    AssertClose(live.StackMargin, 0.0, 1e-5, "Live StackMargin must be 0");
    Assert((live.Flags & 8) == 0, "Live flags bit 3 must be 0");

    // Optical Stack mode (Behind Character): shift Offset, bypass manual BlurRadius to prevent double blur, set bit 3 & margin
    var stack = StageDepthBridgeIpc.ComputeEffectiveStackParams(s, 0.025f, -0.015f, isOpticalStack: true);
    AssertClose(stack.OffsetX, 0.125, 1e-5, "Stack OffsetX must include stackShiftU");
    AssertClose(stack.OffsetY, -0.065, 1e-5, "Stack OffsetY must include stackShiftV");
    AssertClose(stack.BlurRadius, 0.0, 1e-5, "Stack BlurRadius must be bypassed to 0");
    AssertClose(stack.StackMargin, 0.025, 1e-5, "StackMargin must match max(|shiftU|, |shiftV|)");
    Assert((stack.Flags & 8) == 8, "Stack flags bit 3 (IsOpticalStack) must be set");

    // InvertMask foreground overlay: do not shift backdrop or bypass blur during stack
    s.InvertMask = true;
    var fg = StageDepthBridgeIpc.ComputeEffectiveStackParams(s, 0.025f, -0.015f, isOpticalStack: true);
    AssertClose(fg.OffsetX, 0.10, 1e-5, "Foreground InvertMask OffsetX must stay unshifted");
    AssertClose(fg.BlurRadius, 4.5, 1e-5, "Foreground InvertMask BlurRadius must be preserved");
    Assert((fg.Flags & 1) == 1 && (fg.Flags & 8) == 0, "InvertMask must keep bit 0 set and bit 3 cleared");
});

LocalDevTestHooks.Invoke(RunTest, Assert);

Console.WriteLine();
Console.WriteLine($"Test Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

internal static partial class LocalDevTestHooks
{
    public static void Invoke(Action<string, Action> runTest, Action<bool, string> assert)
        => RunLocalDevTests(runTest, assert);

    static partial void RunLocalDevTests(Action<string, Action> runTest, Action<bool, string> assert);
}
