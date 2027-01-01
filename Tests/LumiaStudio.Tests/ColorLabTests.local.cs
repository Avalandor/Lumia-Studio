using System.Globalization;
using System.Text;
using LumiaStudio;

internal static partial class LocalDevTestHooks
{
    static partial void RunLocalDevTests(Action<string, Action> runTest, Action<bool, string> assert)
    {
        runTest("ColorLabImporter: Spatial shader mapping (Bloom, ProMist, FilmicSharpen, MXAO/SSDO)", () =>
        {
            const string sampleIni = """
                Techniques=FFKeepUI@KeepUI.fx,BloomAndLensFlares@Bloom.fx,FilmicSharpen@FilmicSharpen.fx,AmbientLight@AmbientLight.fx,MXAO@MartysMods_MXAO.fx,PPFXSSDO@PPFX_SSDO.fx,ADOF@qUINT_dof.fx,LUT@LUT.fx,FFRestoreUI@KeepUI.fx

                [Bloom.fx]
                fBloomAmount=0.450000
                fBloomThreshold=0.650000
                fBloomSaturation=0.800000
                fBloomTint=0.950000,0.880000,0.750000

                [FilmicSharpen.fx]
                Strength=25.000000

                [AmbientLight.fx]
                alInt=0.400000
                alThreshold=0.050000

                [qUINT_dof.fx]
                DOF_FARBLURCURVE=2.000000
                DOF_BLURRADIUS=18.000000
                """;

            var res = ColorLabImporter.TranslateIniContent(sampleIni, "Sample_Spatial.ini", new ColorLabImportOptions
            {
                ImportColorAndTone = false,
                BakeBaseLut        = false,
                ImportEffects      = true,
                ImportOpticsDof    = true,
                Strength           = 1.0f,
            });

            assert(res.Success, $"Spatial TranslateIniContent failed: {res.ErrorMessage}");
            assert(res.Snapshot.BloomIntensity > 0.20f, $"Expected Bloom mapped, got {res.Snapshot.BloomIntensity}");
            assert(res.Snapshot.ProMistStrength > 0.15f, $"Expected AmbientLight -> ProMist mapped, got {res.Snapshot.ProMistStrength}");
            assert(res.Snapshot.AaSharpness > 0.30f, $"Expected FilmicSharpen mapped, got {res.Snapshot.AaSharpness}");
            assert(res.SuggestEnableDof, "Expected ADOF to suggest enabling DoF");
            assert(res.SuggestEnableSsgiAo, "Expected MXAO/SSDO to suggest Lumia SSGI/AO");
            assert(res.HasExternalLut && res.Warnings.Any(w => w.Contains("GPU Live-Bake", StringComparison.OrdinalIgnoreCase)),
                "Expected transparent guidance pointing external LUTs to Composer GPU Live-Bake / LUT Hub");
            assert(MathF.Abs(res.Snapshot.Exposure) < 1e-4f && MathF.Abs(res.Snapshot.Temperature) < 1e-4f,
                "Spatial-only mode (used by GPU Live-Bake) must keep all Lumia color sliders at 0");
        });

        runTest("LutHubLoader: .cube (17³/33³/1D/Domain/Locale), .png Hald CLUT, LRU & GPU Bake IPC", () =>
        {
            static string BuildIdentityCube(int n, string title = "Identity Test")
            {
                var sb = new StringBuilder();
                sb.AppendLine($"# Comment line");
                sb.AppendLine($"TITLE \"{title}\"");
                sb.AppendLine($"LUT_3D_SIZE {n}");
                sb.AppendLine("DOMAIN_MIN 0.0 0.0 0.0");
                sb.AppendLine("DOMAIN_MAX 1.0 1.0 1.0");
                float inv = 1f / (n - 1);
                // Adobe .cube spec: R fastest, then G, then B
                for (int b = 0; b < n; b++)
                    for (int g = 0; g < n; g++)
                        for (int r = 0; r < n; r++)
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0:F6} {1:F6} {2:F6}", r * inv, g * inv, b * inv));
                return sb.ToString();
            }

            // 1. Verify 17^3 and 33^3 Identity .cube -> exact 32^3 strip within <= 1/255 (no channel swap!)
            foreach (int n in new[] { 17, 33 })
            {
                var res = LutHubLoader.TryParseCubeText(BuildIdentityCube(n, $"Id_{n}"));
                assert(res.Success && res.SourceGridSize == n && res.Rgb8Strip.Length == LutHubLoader.StripRgbBytes,
                    $"Identity {n}^3 .cube failed: {res.ErrorMessage}");

                int maxErr = 0;
                for (int b = 0; b < 32; b++)
                {
                    int expB = (int)MathF.Round(b * 255f / 31f);
                    for (int g = 0; g < 32; g++)
                    {
                        int expG = (int)MathF.Round(g * 255f / 31f);
                        for (int r = 0; r < 32; r++)
                        {
                            int expR = (int)MathF.Round(r * 255f / 31f);
                            int idx = (g * 1024 + b * 32 + r) * 3;
                            maxErr = Math.Max(maxErr, Math.Abs(res.Rgb8Strip[idx + 0] - expR));
                            maxErr = Math.Max(maxErr, Math.Abs(res.Rgb8Strip[idx + 1] - expG));
                            maxErr = Math.Max(maxErr, Math.Abs(res.Rgb8Strip[idx + 2] - expB));
                        }
                    }
                }
                assert(maxErr <= 1, $"Identity {n}^3 .cube exceeded 1/255 max error (got {maxErr})");
            }

            // 2. Verify non-standard DOMAIN_MIN / DOMAIN_MAX + 1D .cube (LUT_1D_SIZE)
            const string cube1d = """
                TITLE "Warm Lift 1D"
                LUT_1D_SIZE 4
                DOMAIN_MIN 0.1 0.1 0.1
                DOMAIN_MAX 0.9 0.9 0.9
                0.080 0.040 0.020
                0.380 0.330 0.280
                0.720 0.660 0.600
                1.000 0.960 0.920
                """;
            var res1d = LutHubLoader.TryParseCubeText(cube1d);
            assert(res1d.Success && res1d.Is1D && res1d.SourceGridSize == 4, $"1D .cube parse failed: {res1d.ErrorMessage}");
            // At (0,0,0) -> clamped to DOMAIN_MIN (0.1) -> entry[0] = (0.08, 0.04, 0.02) -> ~(20, 10, 5)
            assert(Math.Abs(res1d.Rgb8Strip[0] - 20) <= 1 && Math.Abs(res1d.Rgb8Strip[1] - 10) <= 1 && Math.Abs(res1d.Rgb8Strip[2] - 5) <= 1,
                $"1D .cube DOMAIN_MIN mismatch: got ({res1d.Rgb8Strip[0]},{res1d.Rgb8Strip[1]},{res1d.Rgb8Strip[2]})");

            // 3. Verify Locale Safety: parsing dot-decimal .cube under comma-decimal thread culture (de-DE)
            var prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var locRes = LutHubLoader.TryParseCubeText(BuildIdentityCube(17, "Locale_DE"));
                assert(locRes.Success && locRes.Title == "Locale_DE", $"Locale de-DE .cube parse failed: {locRes.ErrorMessage}");
                int whiteIdx = (31 * 1024 + 31 * 32 + 31) * 3;
                assert(locRes.Rgb8Strip[whiteIdx] == 255 && locRes.Rgb8Strip[whiteIdx + 1] == 255 && locRes.Rgb8Strip[whiteIdx + 2] == 255,
                    "Locale de-DE white corner must remain (255,255,255)");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
            }

            // 4. Verify Hald CLUT Level 4 (64x64 -> 16^3 -> 32^3 strip) & LRU Cache + IPC
            string tmpDir = Path.Combine(Path.GetTempPath(), $"LumiaLutHubTest_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(Path.Combine(tmpDir, "Film"));
                string cubePath = Path.Combine(tmpDir, "Film", "Portra_Test.cube");
                File.WriteAllText(cubePath, BuildIdentityCube(17, "Portra_Test"));

                // Build identity Hald 4 (64x64, N=16) with warm tint (+12 R, -8 B)
                const int haldSide = 64;
                const int haldN = 16;
                var haldRgb = new byte[haldSide * haldSide * 3];
                for (int b = 0; b < haldN; b++)
                    for (int g = 0; g < haldN; g++)
                        for (int r = 0; r < haldN; r++)
                        {
                            int pix = b * haldN * haldN + g * haldN + r;
                            int idx = pix * 3;
                            haldRgb[idx + 0] = (byte)Math.Clamp((int)MathF.Round(r * 255f / 15f) + 12, 0, 255);
                            haldRgb[idx + 1] = (byte)Math.Clamp((int)MathF.Round(g * 255f / 15f), 0, 255);
                            haldRgb[idx + 2] = (byte)Math.Clamp((int)MathF.Round(b * 255f / 15f) - 8, 0, 255);
                        }
                string haldPath = Path.Combine(tmpDir, "Warm_Hald4.png");
                File.WriteAllBytes(haldPath, LutHubLoader.EncodePngRgb8(haldSide, haldSide, haldRgb));

                var scanned = LutHubLoader.ScanFolders([(tmpDir, "Test")]);
                assert(scanned.Count == 2, $"Expected 2 scanned LUTs, got {scanned.Count}");

                var cache = new LutHubCache(32);
                var haldRes = cache.GetOrLoad(haldPath);
                assert(haldRes.Success && haldRes.FormatBadge == "Hald 4", $"Hald 4 load failed: {haldRes.ErrorMessage}");
                int midIdx = (16 * 1024 + 16 * 32 + 16) * 3;
                assert(haldRes.Rgb8Strip[midIdx + 0] > haldRes.Rgb8Strip[midIdx + 2] + 14,
                    $"Hald 4 warm shift expected R > B + 14, got ({haldRes.Rgb8Strip[midIdx]},{haldRes.Rgb8Strip[midIdx + 1]},{haldRes.Rgb8Strip[midIdx + 2]})");

                var cubeRes = cache.GetOrLoad(cubePath);
                assert(cubeRes.Success && cubeRes.FormatBadge == "17³", $"Cube file cache load failed: {cubeRes.ErrorMessage}");

                // Verify ColorLutBridgeIpc packed strength + TexRev invariance + preset hot-swap
                using (var lutIpc = new ColorLutBridgeIpc())
                {
                    assert(lutIpc.IsReady, $"ColorLutBridgeIpc failed to init: {lutIpc.LastError}");
                    assert(lutIpc.SyncFromBase64Png(cubeRes.PngBase64, wantActive: true, strength: 1.0f), "Initial LUT sync failed");
                    uint rev1 = lutIpc.CurrentTextureRev;
                    uint act1 = lutIpc.CurrentPackedActive;
                    assert(rev1 == 1u && (act1 & 0x80000000u) != 0u && ((act1 >> 1) & 0x3FFu) == 1000u,
                        $"Unexpected packed Active word: 0x{act1:X8}");

                    assert(lutIpc.SyncFromBase64Png(cubeRes.PngBase64, wantActive: true, strength: 0.45f), "Strength-only sync failed");
                    assert(lutIpc.CurrentTextureRev == rev1 && ((lutIpc.CurrentPackedActive >> 1) & 0x3FFu) == 450u,
                        "Strength-only update must keep TexRev constant");

                    assert(lutIpc.SyncFromBase64Png(haldRes.PngBase64, wantActive: true, strength: 1.0f), "Second LUT swap failed");
                    assert(lutIpc.CurrentTextureRev == rev1 + 1u, "LUT swap must increment TextureRev");

                    lutIpc.ClearLut();
                    assert(lutIpc.CurrentPackedActive == 0u, "ClearLut must zero Active word");
                }

                // Verify GPU Live-Bake spatial/adaptive/vignette/depth/UI classifier & IPC lifecycle
                string[] mustPause =
                [
                    "EyeAdaption.fx", "AdaptiveTonemapper.fx", "AdaptiveColorGrading.fx",
                    "AdaptiveFog.fx", "VolumetricFog.fx", "HeightFog.fx", "RetroFog.fx",
                    "Dehaze.fx", "DepthDarkness.fx", "Emphasize.fx", "Halation.fx", "Prism.fx",
                    "TiltShift.fx", "Letterbox.fx", "AspectRatio.fx", "Spotlight.fx",
                    "MagicBorder.fx", "Copyright.fx", "qUINT_bloom.fx", "CinematicDOF.fx",
                    "MXAO 4.0.2 EX.fx", "MartysMods_Launchpad.fx", "KeepUI.fx", "Lumia_ColorStudio.fx",
                ];
                foreach (string fx in mustPause)
                    assert(ColorLabLiveBakeClassifier.ShouldAutoPauseForGpuBake(Path.GetFileNameWithoutExtension(fx), fx),
                        $"GPU Live-Bake classifier must auto-pause '{fx}'");

                string[] mustKeep =
                [
                    "Technicolor2.fx", "LUT.fx", "MultiLUT.fx", "RetroTint.fx", "Levels.fx",
                    "qUINT_lightroom.fx", "PD80_04_Selective_Color.fx", "AliveLUT.fx", "CustomColorCurve.fx",
                ];
                foreach (string fx in mustKeep)
                    assert(!ColorLabLiveBakeClassifier.ShouldAutoPauseForGpuBake(Path.GetFileNameWithoutExtension(fx), fx),
                        $"GPU Live-Bake classifier must keep color shader '{fx}' active on GPU");

                using (var bakeIpc = new ColorLutLiveBakeIpc())
                {
                    assert(bakeIpc.IsReady, $"ColorLutLiveBakeIpc failed to init: {bakeIpc.LastError}");
                    assert(bakeIpc.RequestGpuBake(out uint bSeq, out string bErr) && bSeq == 1u,
                        $"ColorLutLiveBakeIpc.RequestGpuBake failed: {bErr}");
                    assert(!bakeIpc.TryPollCompletion(bSeq, out _),
                        "Pending GPU bake must not report completed before Bridge responds");
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, recursive: true); } catch { }
            }
        });
    }
}
