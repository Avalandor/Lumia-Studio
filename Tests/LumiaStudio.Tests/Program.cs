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
// 1. ABI Contract Parity (20 structs, exact byte sizes & header offsets)
// ----------------------------------------------------------------------------
RunTest("ABI: BridgeAbiContract.VerifyAll (20 structs)", () =>
{
    int verified = BridgeAbiContract.VerifyAll();
    Assert(verified == 20, $"Expected 20 verified structs, got {verified}");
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
        Assert(mgr.Profiles.Count >= 7, $"Expected >= 6 built-ins + 1 custom .ies, got {mgr.Profiles.Count}");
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

        string filePath = Path.Combine(tmpDir, "roundtrip_scene.json");
        FullScenePresetDto.SaveToFile(filePath, studioA, ssgiA, grA, colorA, new Vector3(0f, 1f, 0f), Vector3.UnitZ, stageA, partA);

        var studioB = new StudioState();
        var ssgiB = new SsgiState();
        var grB = new GodRaysState();
        var colorB = new ColorState();
        var stageB = new StageDepthState(tmpDir, tmpDir);
        var partB = new ParticlesState();

        bool ok = FullScenePresetDto.LoadFromFile(filePath, studioB, ssgiB, grB, colorB, new Vector3(0f, 1f, 0f), Vector3.UnitZ, stageB, partB);
        Assert(ok, "LoadFromFile should succeed");
        AssertClose(studioB.MasterExposureEV, 0.75, 1e-4, "Loaded MasterExposureEV");
        Assert(studioB.DarkroomEnabled, "Loaded DarkroomEnabled");
        Assert(studioB.Lights.Count == studioA.Lights.Count, "Loaded Light count mismatch");
        AssertClose(ssgiB.Settings.GIIntensity, 1.85, 1e-4, "Loaded SSGI GIIntensity");
        AssertClose(grB.Settings.Intensity, 0.95, 1e-4, "Loaded GodRays Intensity");
        AssertClose(colorB.Current.Exposure, 0.35, 1e-4, "Loaded Color Exposure");
        AssertClose(stageB.DepthPlane, 0.12, 1e-4, "Loaded StageDepth DepthPlane");
        Assert(partB.ParticleType == 2, "Loaded Particles ParticleType");

        // Clipboard share code roundtrip
        string code = FullScenePresetDto.ExportToClipboardCode(studioA, ssgiA, grA, colorA, new Vector3(0f, 1f, 0f), Vector3.UnitZ, stageA, partA);
        Assert(code.StartsWith("LUMIA1:", StringComparison.Ordinal), "Clipboard code must start with LUMIA1:");
        var studioC = new StudioState();
        var ssgiC = new SsgiState();
        var grC = new GodRaysState();
        var colorC = new ColorState();
        bool codeOk = FullScenePresetDto.ImportFromClipboardCode(code, studioC, ssgiC, grC, colorC, new Vector3(0f, 1f, 0f), Vector3.UnitZ);
        Assert(codeOk, "ImportFromClipboardCode should succeed");
        AssertClose(colorC.Current.Contrast, 0.42, 1e-4, "Imported Clipboard Color Contrast");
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

Console.WriteLine();
Console.WriteLine($"Test Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
