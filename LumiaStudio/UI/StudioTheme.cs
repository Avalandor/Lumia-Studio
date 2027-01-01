using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LumiaStudio.UI;

/// <summary>
/// Scoped Glass / Soft Accent theme and lightweight ImDrawList widgets for Lumia Studio.
/// All style pushes are strictly scoped via IDisposable so other Dalamud plugins are never affected.
/// </summary>
public static partial class StudioTheme
{
    public sealed class StudioPalette
    {
        public string Name { get; init; } = string.Empty;
        public bool IsLight { get; init; }
        public Vector3 WinBg { get; init; }
        public Vector3 ChildBg { get; init; }
        public Vector3 PopupBg { get; init; }
        public Vector3 TitleBg { get; init; }
        public Vector3 FrameBg { get; init; }
        public Vector3 ButtonBg { get; init; }
        public Vector3 CardTop { get; init; }
        public Vector3 CardBot { get; init; }
        public Vector4 Text { get; init; }
        public Vector4 TextDisabled { get; init; }
        public Vector4 Border { get; init; }
        public Vector4 AccentHub { get; init; }
        public Vector4 AccentLighting { get; init; }
        public Vector4 AccentColor { get; init; }
        public Vector4 AccentSettings { get; init; }
        public Vector4 AccentStage { get; init; }
        public Vector4 AccentComposer { get; init; }
    }

    public static readonly StudioPalette[] Palettes =
    [
        // 0: Obsidian Glass (Default)
        new StudioPalette
        {
            Name = "Obsidian Glass", IsLight = false,
            WinBg = new(0.072f, 0.082f, 0.110f), ChildBg = new(0.105f, 0.118f, 0.156f), PopupBg = new(0.085f, 0.096f, 0.130f),
            TitleBg = new(0.064f, 0.073f, 0.098f), FrameBg = new(0.135f, 0.150f, 0.198f), ButtonBg = new(0.150f, 0.168f, 0.222f),
            CardTop = new(0.112f, 0.124f, 0.164f), CardBot = new(0.082f, 0.090f, 0.120f),
            Text = new(0.94f, 0.96f, 0.99f, 1.00f), TextDisabled = new(0.58f, 0.63f, 0.73f, 0.92f),
            Border = new(0.72f, 0.82f, 1.00f, 0.15f),
            AccentHub = new(0.64f, 0.74f, 1.00f, 1f), AccentLighting = new(1.00f, 0.78f, 0.30f, 1f),
            AccentColor = new(0.28f, 0.92f, 0.64f, 1f), AccentSettings = new(0.40f, 0.86f, 1.00f, 1f),
            AccentStage = new(0.72f, 0.54f, 1.00f, 1f), AccentComposer = new(0.96f, 0.62f, 0.34f, 1f),
        },
        // 1: Sakura Dusk
        new StudioPalette
        {
            Name = "Sakura Dusk", IsLight = false,
            WinBg = new(0.118f, 0.078f, 0.110f), ChildBg = new(0.162f, 0.108f, 0.152f), PopupBg = new(0.135f, 0.088f, 0.126f),
            TitleBg = new(0.102f, 0.066f, 0.096f), FrameBg = new(0.205f, 0.135f, 0.192f), ButtonBg = new(0.228f, 0.150f, 0.212f),
            CardTop = new(0.180f, 0.118f, 0.168f), CardBot = new(0.128f, 0.084f, 0.120f),
            Text = new(0.99f, 0.95f, 0.97f, 1.00f), TextDisabled = new(0.76f, 0.63f, 0.72f, 0.92f),
            Border = new(1.00f, 0.70f, 0.85f, 0.22f),
            AccentHub = new(1.00f, 0.64f, 0.82f, 1f), AccentLighting = new(1.00f, 0.81f, 0.44f, 1f),
            AccentColor = new(1.00f, 0.56f, 0.78f, 1f), AccentSettings = new(0.86f, 0.72f, 1.00f, 1f),
            AccentStage = new(0.83f, 0.62f, 1.00f, 1f), AccentComposer = new(1.00f, 0.62f, 0.50f, 1f),
        },
        // 2: Nordic Frost
        new StudioPalette
        {
            Name = "Nordic Frost", IsLight = false,
            WinBg = new(0.094f, 0.118f, 0.156f), ChildBg = new(0.130f, 0.162f, 0.212f), PopupBg = new(0.108f, 0.135f, 0.180f),
            TitleBg = new(0.082f, 0.104f, 0.138f), FrameBg = new(0.168f, 0.205f, 0.268f), ButtonBg = new(0.186f, 0.228f, 0.294f),
            CardTop = new(0.145f, 0.180f, 0.236f), CardBot = new(0.104f, 0.130f, 0.172f),
            Text = new(0.93f, 0.94f, 0.96f, 1.00f), TextDisabled = new(0.62f, 0.69f, 0.78f, 0.92f),
            Border = new(0.53f, 0.75f, 0.82f, 0.22f),
            AccentHub = new(0.53f, 0.75f, 0.82f, 1f), AccentLighting = new(0.92f, 0.80f, 0.55f, 1f),
            AccentColor = new(0.56f, 0.74f, 0.73f, 1f), AccentSettings = new(0.51f, 0.63f, 0.76f, 1f),
            AccentStage = new(0.71f, 0.56f, 0.68f, 1f), AccentComposer = new(0.82f, 0.53f, 0.44f, 1f),
        },
        // 3: Leica Carbon
        new StudioPalette
        {
            Name = "Leica Carbon", IsLight = false,
            WinBg = new(0.068f, 0.068f, 0.075f), ChildBg = new(0.102f, 0.102f, 0.114f), PopupBg = new(0.082f, 0.082f, 0.092f),
            TitleBg = new(0.056f, 0.056f, 0.062f), FrameBg = new(0.138f, 0.138f, 0.154f), ButtonBg = new(0.158f, 0.158f, 0.174f),
            CardTop = new(0.118f, 0.118f, 0.132f), CardBot = new(0.080f, 0.080f, 0.090f),
            Text = new(0.96f, 0.96f, 0.95f, 1.00f), TextDisabled = new(0.62f, 0.62f, 0.66f, 0.92f),
            Border = new(1.00f, 1.00f, 1.00f, 0.13f),
            AccentHub = new(0.92f, 0.28f, 0.28f, 1f), AccentLighting = new(0.91f, 0.73f, 0.33f, 1f),
            AccentColor = new(0.94f, 0.30f, 0.30f, 1f), AccentSettings = new(0.84f, 0.84f, 0.87f, 1f),
            AccentStage = new(0.82f, 0.76f, 0.96f, 1f), AccentComposer = new(0.98f, 0.46f, 0.16f, 1f),
        },
        // 4: Matcha Velvet
        new StudioPalette
        {
            Name = "Matcha Velvet", IsLight = false,
            WinBg = new(0.070f, 0.102f, 0.086f), ChildBg = new(0.102f, 0.146f, 0.124f), PopupBg = new(0.082f, 0.118f, 0.100f),
            TitleBg = new(0.060f, 0.088f, 0.074f), FrameBg = new(0.132f, 0.186f, 0.158f), ButtonBg = new(0.148f, 0.208f, 0.176f),
            CardTop = new(0.114f, 0.162f, 0.138f), CardBot = new(0.080f, 0.114f, 0.098f),
            Text = new(0.94f, 0.98f, 0.95f, 1.00f), TextDisabled = new(0.60f, 0.72f, 0.65f, 0.92f),
            Border = new(0.53f, 0.94f, 0.67f, 0.18f),
            AccentHub = new(0.50f, 0.92f, 0.70f, 1f), AccentLighting = new(0.94f, 0.81f, 0.40f, 1f),
            AccentColor = new(0.43f, 0.91f, 0.72f, 1f), AccentSettings = new(0.62f, 0.94f, 0.82f, 1f),
            AccentStage = new(0.68f, 0.90f, 0.78f, 1f), AccentComposer = new(0.95f, 0.65f, 0.40f, 1f),
        },
        // 5: Daylight Paper (Warm Porcelain Studio — soft on eyes, crisp card depth & saturated ink icons)
        new StudioPalette
        {
            Name = "Daylight Paper", IsLight = true,
            WinBg = new(0.925f, 0.937f, 0.957f), ChildBg = new(0.965f, 0.973f, 0.984f), PopupBg = new(0.980f, 0.984f, 0.992f),
            TitleBg = new(0.882f, 0.902f, 0.937f), FrameBg = new(0.886f, 0.906f, 0.941f), ButtonBg = new(0.894f, 0.914f, 0.949f),
            CardTop = new(1.000f, 1.000f, 1.000f), CardBot = new(0.949f, 0.961f, 0.980f),
            Text = new(0.086f, 0.125f, 0.196f, 1.00f), TextDisabled = new(0.360f, 0.420f, 0.510f, 0.96f),
            Border = new(0.118f, 0.176f, 0.290f, 0.22f),
            AccentHub = new(0.137f, 0.345f, 0.780f, 1f), AccentLighting = new(0.761f, 0.455f, 0.000f, 1f),
            AccentColor = new(0.039f, 0.529f, 0.329f, 1f), AccentSettings = new(0.043f, 0.490f, 0.659f, 1f),
            AccentStage = new(0.427f, 0.231f, 0.839f, 1f), AccentComposer = new(0.760f, 0.340f, 0.080f, 1f),
        },
        // 6: Eorzean Starlight (Crimson Velvet & Starlight Gold — Dark Festive)
        new StudioPalette
        {
            Name = "Eorzean Starlight", IsLight = false,
            WinBg = new(0.086f, 0.055f, 0.071f), ChildBg = new(0.125f, 0.078f, 0.102f), PopupBg = new(0.102f, 0.064f, 0.084f),
            TitleBg = new(0.071f, 0.039f, 0.055f), FrameBg = new(0.161f, 0.102f, 0.133f), ButtonBg = new(0.180f, 0.118f, 0.149f),
            CardTop = new(0.149f, 0.094f, 0.125f), CardBot = new(0.106f, 0.067f, 0.086f),
            Text = new(0.984f, 0.957f, 0.941f, 1.00f), TextDisabled = new(0.650f, 0.530f, 0.560f, 0.94f),
            Border = new(0.965f, 0.776f, 0.361f, 0.24f),
            AccentHub = new(0.910f, 0.282f, 0.333f, 1f), AccentLighting = new(0.965f, 0.776f, 0.361f, 1f),
            AccentColor = new(0.247f, 0.816f, 0.545f, 1f), AccentSettings = new(0.965f, 0.776f, 0.361f, 1f),
            AccentStage = new(0.941f, 0.443f, 0.471f, 1f), AccentComposer = new(0.950f, 0.620f, 0.300f, 1f),
        },
        // 7: Starlight Snow (Frosted Snow & Holly Berry — Light Festive)
        new StudioPalette
        {
            Name = "Starlight Snow", IsLight = true,
            WinBg = new(0.937f, 0.949f, 0.965f), ChildBg = new(0.976f, 0.980f, 0.988f), PopupBg = new(0.988f, 0.990f, 0.995f),
            TitleBg = new(0.894f, 0.914f, 0.945f), FrameBg = new(0.894f, 0.914f, 0.945f), ButtonBg = new(0.910f, 0.929f, 0.957f),
            CardTop = new(1.000f, 1.000f, 1.000f), CardBot = new(0.949f, 0.961f, 0.980f),
            Text = new(0.110f, 0.102f, 0.141f, 1.00f), TextDisabled = new(0.420f, 0.415f, 0.485f, 0.96f),
            Border = new(0.541f, 0.110f, 0.173f, 0.20f),
            AccentHub = new(0.722f, 0.114f, 0.196f, 1f), AccentLighting = new(0.722f, 0.463f, 0.024f, 1f),
            AccentColor = new(0.055f, 0.420f, 0.278f, 1f), AccentSettings = new(0.620f, 0.140f, 0.240f, 1f),
            AccentStage = new(0.612f, 0.145f, 0.259f, 1f), AccentComposer = new(0.740f, 0.360f, 0.060f, 1f),
        },
        // 8: Everkeep Midnight (Queen Sphene — Dark Cyber-Regal Indigo + Electrope Cyan & Crown Gold)
        new StudioPalette
        {
            Name = "Everkeep Midnight", IsLight = false,
            WinBg = new(0.051f, 0.071f, 0.129f), ChildBg = new(0.075f, 0.102f, 0.180f), PopupBg = new(0.062f, 0.086f, 0.152f),
            TitleBg = new(0.039f, 0.055f, 0.106f), FrameBg = new(0.102f, 0.141f, 0.239f), ButtonBg = new(0.118f, 0.165f, 0.275f),
            CardTop = new(0.094f, 0.133f, 0.227f), CardBot = new(0.063f, 0.090f, 0.161f),
            Text = new(0.949f, 0.965f, 0.988f, 1.00f), TextDisabled = new(0.482f, 0.557f, 0.678f, 0.94f),
            Border = new(0.173f, 0.902f, 0.847f, 0.24f),
            AccentHub = new(0.173f, 0.902f, 0.847f, 1f), AccentLighting = new(0.922f, 0.788f, 0.459f, 1f),
            AccentColor = new(0.306f, 0.910f, 0.722f, 1f), AccentSettings = new(0.173f, 0.902f, 0.847f, 1f),
            AccentStage = new(0.647f, 0.549f, 1.000f, 1f), AccentComposer = new(0.922f, 0.788f, 0.459f, 1f),
        },
        // 9: Royal Sphene Pearl (Queen Sphene — Light Regal Porcelain + Alexandrian Turquoise & Gold)
        new StudioPalette
        {
            Name = "Royal Sphene Pearl", IsLight = true,
            WinBg = new(0.937f, 0.953f, 0.973f), ChildBg = new(0.976f, 0.984f, 0.996f), PopupBg = new(0.988f, 0.992f, 0.998f),
            TitleBg = new(0.890f, 0.918f, 0.953f), FrameBg = new(0.894f, 0.925f, 0.957f), ButtonBg = new(0.906f, 0.937f, 0.969f),
            CardTop = new(1.000f, 1.000f, 1.000f), CardBot = new(0.945f, 0.965f, 0.980f),
            Text = new(0.086f, 0.125f, 0.188f, 1.00f), TextDisabled = new(0.390f, 0.460f, 0.555f, 0.96f),
            Border = new(0.035f, 0.529f, 0.588f, 0.22f),
            AccentHub = new(0.035f, 0.529f, 0.588f, 1f), AccentLighting = new(0.678f, 0.482f, 0.078f, 1f),
            AccentColor = new(0.055f, 0.498f, 0.384f, 1f), AccentSettings = new(0.035f, 0.529f, 0.588f, 1f),
            AccentStage = new(0.431f, 0.294f, 0.769f, 1f), AccentComposer = new(0.678f, 0.482f, 0.078f, 1f),
        },
        // 10: Living Memory Dusk (Queen Sphene — Dark Twilight Violet-Indigo + Champagne Crown Gold)
        new StudioPalette
        {
            Name = "Living Memory Dusk", IsLight = false,
            WinBg = new(0.071f, 0.059f, 0.129f), ChildBg = new(0.102f, 0.086f, 0.188f), PopupBg = new(0.086f, 0.071f, 0.157f),
            TitleBg = new(0.055f, 0.043f, 0.102f), FrameBg = new(0.137f, 0.118f, 0.251f), ButtonBg = new(0.157f, 0.133f, 0.282f),
            CardTop = new(0.129f, 0.110f, 0.235f), CardBot = new(0.086f, 0.071f, 0.161f),
            Text = new(0.973f, 0.961f, 0.988f, 1.00f), TextDisabled = new(0.561f, 0.518f, 0.682f, 0.94f),
            Border = new(0.925f, 0.784f, 0.447f, 0.24f),
            AccentHub = new(0.925f, 0.784f, 0.447f, 1f), AccentLighting = new(0.953f, 0.824f, 0.494f, 1f),
            AccentColor = new(0.212f, 0.886f, 0.835f, 1f), AccentSettings = new(0.925f, 0.784f, 0.447f, 1f),
            AccentStage = new(0.710f, 0.573f, 1.000f, 1f), AccentComposer = new(0.925f, 0.784f, 0.447f, 1f),
        },
        // 11: Alexandrian Gold (Radiant Golden Glow — Obsidian-Bronze & Molten Champagne Gold)
        new StudioPalette
        {
            Name = "Alexandrian Gold", IsLight = false,
            WinBg = new(0.082f, 0.067f, 0.039f), ChildBg = new(0.122f, 0.098f, 0.059f), PopupBg = new(0.102f, 0.082f, 0.047f),
            TitleBg = new(0.063f, 0.051f, 0.027f), FrameBg = new(0.169f, 0.133f, 0.078f), ButtonBg = new(0.196f, 0.157f, 0.090f),
            CardTop = new(0.157f, 0.125f, 0.071f), CardBot = new(0.106f, 0.082f, 0.043f),
            Text = new(0.992f, 0.969f, 0.918f, 1.00f), TextDisabled = new(0.655f, 0.580f, 0.439f, 0.94f),
            Border = new(0.965f, 0.784f, 0.318f, 0.28f),
            AccentHub = new(0.965f, 0.784f, 0.318f, 1f), AccentLighting = new(1.000f, 0.878f, 0.478f, 1f),
            AccentColor = new(0.243f, 0.859f, 0.788f, 1f), AccentSettings = new(0.965f, 0.784f, 0.318f, 1f),
            AccentStage = new(0.941f, 0.659f, 0.294f, 1f), AccentComposer = new(0.965f, 0.784f, 0.318f, 1f),
        },
        // 12: Sharlayan Aurora (Dark — Northern Night Navy, Aurora Emerald-Mint & Noumenon Gold)
        new StudioPalette
        {
            Name = "Sharlayan Aurora", IsLight = false,
            WinBg = new(0.035f, 0.067f, 0.106f), ChildBg = new(0.059f, 0.106f, 0.161f), PopupBg = new(0.047f, 0.086f, 0.133f),
            TitleBg = new(0.024f, 0.047f, 0.078f), FrameBg = new(0.086f, 0.149f, 0.220f), ButtonBg = new(0.106f, 0.176f, 0.255f),
            CardTop = new(0.082f, 0.145f, 0.212f), CardBot = new(0.047f, 0.086f, 0.133f),
            Text = new(0.929f, 0.957f, 0.973f, 1.00f), TextDisabled = new(0.557f, 0.643f, 0.722f, 0.94f),
            Border = new(0.329f, 0.855f, 0.769f, 0.24f),
            AccentHub = new(0.227f, 0.898f, 0.722f, 1f), AccentLighting = new(0.922f, 0.796f, 0.478f, 1f),
            AccentColor = new(0.659f, 0.533f, 1.000f, 1f), AccentSettings = new(0.227f, 0.898f, 0.722f, 1f),
            AccentStage = new(0.306f, 0.847f, 0.965f, 1f), AccentComposer = new(0.404f, 0.941f, 0.831f, 1f),
        },
        // 13: Labyrinthos Astral (Dark — Deep Astral Indigo, Borealis Violet & Aurora Emerald)
        new StudioPalette
        {
            Name = "Labyrinthos Astral", IsLight = false,
            WinBg = new(0.051f, 0.059f, 0.118f), ChildBg = new(0.082f, 0.094f, 0.176f), PopupBg = new(0.067f, 0.075f, 0.145f),
            TitleBg = new(0.039f, 0.043f, 0.090f), FrameBg = new(0.118f, 0.137f, 0.251f), ButtonBg = new(0.141f, 0.161f, 0.286f),
            CardTop = new(0.110f, 0.125f, 0.231f), CardBot = new(0.067f, 0.078f, 0.149f),
            Text = new(0.941f, 0.933f, 0.980f, 1.00f), TextDisabled = new(0.600f, 0.588f, 0.722f, 0.94f),
            Border = new(0.690f, 0.549f, 1.000f, 0.26f),
            AccentHub = new(0.690f, 0.549f, 1.000f, 1f), AccentLighting = new(0.949f, 0.816f, 0.471f, 1f),
            AccentColor = new(0.235f, 0.902f, 0.745f, 1f), AccentSettings = new(0.690f, 0.549f, 1.000f, 1f),
            AccentStage = new(0.455f, 0.725f, 1.000f, 1f), AccentComposer = new(0.361f, 0.882f, 0.902f, 1f),
        },
        // 14: Sharlayan Marble (Light — Warm Classical Limestone Ivory, Scholar Aurora Teal & Brass)
        new StudioPalette
        {
            Name = "Sharlayan Marble", IsLight = true,
            WinBg = new(0.957f, 0.949f, 0.925f), ChildBg = new(0.980f, 0.973f, 0.957f), PopupBg = new(0.992f, 0.988f, 0.976f),
            TitleBg = new(0.914f, 0.902f, 0.867f), FrameBg = new(0.918f, 0.898f, 0.855f), ButtonBg = new(0.933f, 0.918f, 0.882f),
            CardTop = new(1.000f, 0.996f, 0.988f), CardBot = new(0.953f, 0.941f, 0.914f),
            Text = new(0.114f, 0.153f, 0.200f, 1.00f), TextDisabled = new(0.361f, 0.412f, 0.471f, 0.96f),
            Border = new(0.059f, 0.494f, 0.455f, 0.26f),
            AccentHub = new(0.059f, 0.494f, 0.455f, 1f), AccentLighting = new(0.678f, 0.482f, 0.078f, 1f),
            AccentColor = new(0.424f, 0.306f, 0.769f, 1f), AccentSettings = new(0.059f, 0.494f, 0.455f, 1f),
            AccentStage = new(0.114f, 0.424f, 0.659f, 1f), AccentComposer = new(0.114f, 0.490f, 0.361f, 1f),
        },
        // 15: Tuliyollal Sunlit (Light — Warm Tural Sandstone Cream, Lagoon Teal & Fiesta Coral)
        new StudioPalette
        {
            Name = "Tuliyollal Sunlit", IsLight = true,
            WinBg = new(0.973f, 0.949f, 0.906f), ChildBg = new(0.992f, 0.976f, 0.949f), PopupBg = new(0.996f, 0.988f, 0.969f),
            TitleBg = new(0.937f, 0.902f, 0.839f), FrameBg = new(0.937f, 0.898f, 0.831f), ButtonBg = new(0.953f, 0.918f, 0.859f),
            CardTop = new(1.000f, 0.992f, 0.976f), CardBot = new(0.965f, 0.937f, 0.886f),
            Text = new(0.169f, 0.125f, 0.094f, 1.00f), TextDisabled = new(0.431f, 0.353f, 0.294f, 0.96f),
            Border = new(0.051f, 0.541f, 0.518f, 0.26f),
            AccentHub = new(0.051f, 0.541f, 0.518f, 1f), AccentLighting = new(0.788f, 0.482f, 0.047f, 1f),
            AccentColor = new(0.800f, 0.267f, 0.200f, 1f), AccentSettings = new(0.051f, 0.541f, 0.518f, 1f),
            AccentStage = new(0.098f, 0.529f, 0.369f, 1f), AccentComposer = new(0.788f, 0.482f, 0.047f, 1f),
        },
        // 16: Tuliyollal Sunset (Dark — Tropical Terracotta Dusk, Sunburst Gold & Lagoon Teal)
        new StudioPalette
        {
            Name = "Tuliyollal Sunset", IsLight = false,
            WinBg = new(0.086f, 0.063f, 0.055f), ChildBg = new(0.129f, 0.094f, 0.082f), PopupBg = new(0.106f, 0.078f, 0.067f),
            TitleBg = new(0.067f, 0.047f, 0.039f), FrameBg = new(0.184f, 0.133f, 0.114f), ButtonBg = new(0.212f, 0.153f, 0.129f),
            CardTop = new(0.169f, 0.122f, 0.102f), CardBot = new(0.106f, 0.078f, 0.067f),
            Text = new(0.980f, 0.949f, 0.910f, 1.00f), TextDisabled = new(0.702f, 0.608f, 0.545f, 0.94f),
            Border = new(0.969f, 0.702f, 0.243f, 0.26f),
            AccentHub = new(0.969f, 0.702f, 0.243f, 1f), AccentLighting = new(1.000f, 0.471f, 0.353f, 1f),
            AccentColor = new(0.173f, 0.878f, 0.831f, 1f), AccentSettings = new(0.969f, 0.702f, 0.243f, 1f),
            AccentStage = new(0.298f, 0.878f, 0.608f, 1f), AccentComposer = new(0.969f, 0.702f, 0.243f, 1f),
        },
        // 17: Solution Nine (Dark — Pitch Electrope Carbon, Arcadion Neon Magenta & High-Voltage Cyan)
        new StudioPalette
        {
            Name = "Solution Nine", IsLight = false,
            WinBg = new(0.031f, 0.035f, 0.063f), ChildBg = new(0.063f, 0.071f, 0.118f), PopupBg = new(0.047f, 0.055f, 0.094f),
            TitleBg = new(0.024f, 0.027f, 0.047f), FrameBg = new(0.094f, 0.106f, 0.180f), ButtonBg = new(0.114f, 0.129f, 0.216f),
            CardTop = new(0.090f, 0.102f, 0.173f), CardBot = new(0.051f, 0.059f, 0.102f),
            Text = new(0.949f, 0.957f, 0.988f, 1.00f), TextDisabled = new(0.545f, 0.573f, 0.698f, 0.94f),
            Border = new(0.949f, 0.282f, 0.659f, 0.28f),
            AccentHub = new(0.949f, 0.282f, 0.659f, 1f), AccentLighting = new(0.961f, 0.878f, 0.259f, 1f),
            AccentColor = new(0.118f, 0.910f, 1.000f, 1f), AccentSettings = new(0.949f, 0.282f, 0.659f, 1f),
            AccentStage = new(0.631f, 0.400f, 1.000f, 1f), AccentComposer = new(0.118f, 0.910f, 1.000f, 1f),
        },
        // 18: Elpis Blossom (Light — Soft Petal Ivory, Elpis Rose & Laurel Gold)
        new StudioPalette
        {
            Name = "Elpis Blossom", IsLight = true,
            WinBg = new(0.980f, 0.949f, 0.961f), ChildBg = new(1.000f, 0.976f, 0.984f), PopupBg = new(1.000f, 0.988f, 0.992f),
            TitleBg = new(0.949f, 0.898f, 0.918f), FrameBg = new(0.949f, 0.894f, 0.914f), ButtonBg = new(0.965f, 0.918f, 0.933f),
            CardTop = new(1.000f, 0.992f, 0.996f), CardBot = new(0.973f, 0.937f, 0.953f),
            Text = new(0.169f, 0.106f, 0.141f, 1.00f), TextDisabled = new(0.431f, 0.322f, 0.376f, 0.96f),
            Border = new(0.761f, 0.231f, 0.431f, 0.24f),
            AccentHub = new(0.761f, 0.231f, 0.431f, 1f), AccentLighting = new(0.710f, 0.490f, 0.078f, 1f),
            AccentColor = new(0.137f, 0.435f, 0.722f, 1f), AccentSettings = new(0.761f, 0.231f, 0.431f, 1f),
            AccentStage = new(0.122f, 0.518f, 0.365f, 1f), AccentComposer = new(0.710f, 0.490f, 0.078f, 1f),
        },
        // 19: Gridania Meadow (Light — Dew Botanical Parchment, Shroud Emerald & Sunbeam Honey)
        new StudioPalette
        {
            Name = "Gridania Meadow", IsLight = true,
            WinBg = new(0.945f, 0.965f, 0.945f), ChildBg = new(0.976f, 0.988f, 0.976f), PopupBg = new(0.988f, 0.996f, 0.988f),
            TitleBg = new(0.894f, 0.929f, 0.898f), FrameBg = new(0.890f, 0.925f, 0.894f), ButtonBg = new(0.914f, 0.945f, 0.918f),
            CardTop = new(0.992f, 1.000f, 0.992f), CardBot = new(0.937f, 0.961f, 0.941f),
            Text = new(0.106f, 0.161f, 0.129f, 1.00f), TextDisabled = new(0.318f, 0.412f, 0.357f, 0.96f),
            Border = new(0.114f, 0.490f, 0.306f, 0.25f),
            AccentHub = new(0.114f, 0.490f, 0.306f, 1f), AccentLighting = new(0.722f, 0.482f, 0.055f, 1f),
            AccentColor = new(0.424f, 0.322f, 0.741f, 1f), AccentSettings = new(0.114f, 0.490f, 0.306f, 1f),
            AccentStage = new(0.102f, 0.463f, 0.522f, 1f), AccentComposer = new(0.722f, 0.482f, 0.055f, 1f),
        },
        // 20: Ishgard Frost (Light — Crisp Alabaster Ice, Holy See Sapphire & Cathedral Amethyst)
        new StudioPalette
        {
            Name = "Ishgard Frost", IsLight = true,
            WinBg = new(0.937f, 0.957f, 0.980f), ChildBg = new(0.973f, 0.984f, 1.000f), PopupBg = new(0.988f, 0.992f, 1.000f),
            TitleBg = new(0.886f, 0.918f, 0.961f), FrameBg = new(0.882f, 0.918f, 0.961f), ButtonBg = new(0.906f, 0.937f, 0.973f),
            CardTop = new(0.996f, 0.998f, 1.000f), CardBot = new(0.933f, 0.953f, 0.980f),
            Text = new(0.098f, 0.133f, 0.200f, 1.00f), TextDisabled = new(0.325f, 0.384f, 0.486f, 0.96f),
            Border = new(0.137f, 0.333f, 0.722f, 0.24f),
            AccentHub = new(0.137f, 0.333f, 0.722f, 1f), AccentLighting = new(0.710f, 0.420f, 0.078f, 1f),
            AccentColor = new(0.416f, 0.282f, 0.722f, 1f), AccentSettings = new(0.137f, 0.333f, 0.722f, 1f),
            AccentStage = new(0.141f, 0.482f, 0.627f, 1f), AccentComposer = new(0.416f, 0.282f, 0.722f, 1f),
        },
        // 21: Kugane Silk (Light — Warm Washi Paper, Torii Vermilion & Kimono Indigo)
        new StudioPalette
        {
            Name = "Kugane Silk", IsLight = true,
            WinBg = new(0.969f, 0.949f, 0.914f), ChildBg = new(0.992f, 0.984f, 0.965f), PopupBg = new(0.996f, 0.992f, 0.980f),
            TitleBg = new(0.929f, 0.898f, 0.843f), FrameBg = new(0.925f, 0.890f, 0.827f), ButtonBg = new(0.945f, 0.914f, 0.863f),
            CardTop = new(1.000f, 0.996f, 0.984f), CardBot = new(0.961f, 0.937f, 0.894f),
            Text = new(0.161f, 0.129f, 0.106f, 1.00f), TextDisabled = new(0.427f, 0.369f, 0.322f, 0.96f),
            Border = new(0.769f, 0.204f, 0.176f, 0.24f),
            AccentHub = new(0.769f, 0.204f, 0.176f, 1f), AccentLighting = new(0.710f, 0.490f, 0.071f, 1f),
            AccentColor = new(0.157f, 0.322f, 0.620f, 1f), AccentSettings = new(0.769f, 0.204f, 0.176f, 1f),
            AccentStage = new(0.165f, 0.490f, 0.337f, 1f), AccentComposer = new(0.710f, 0.490f, 0.071f, 1f),
        },
        // 22: Il Mheg Pastel (Light — Whisper Lilac Pearl, Pixie Iris & Titania Rose)
        new StudioPalette
        {
            Name = "Il Mheg Pastel", IsLight = true,
            WinBg = new(0.961f, 0.945f, 0.980f), ChildBg = new(0.984f, 0.976f, 1.000f), PopupBg = new(0.992f, 0.988f, 1.000f),
            TitleBg = new(0.922f, 0.894f, 0.961f), FrameBg = new(0.918f, 0.886f, 0.961f), ButtonBg = new(0.937f, 0.914f, 0.973f),
            CardTop = new(0.996f, 0.992f, 1.000f), CardBot = new(0.953f, 0.933f, 0.980f),
            Text = new(0.133f, 0.106f, 0.200f, 1.00f), TextDisabled = new(0.373f, 0.329f, 0.471f, 0.96f),
            Border = new(0.420f, 0.259f, 0.769f, 0.24f),
            AccentHub = new(0.420f, 0.259f, 0.769f, 1f), AccentLighting = new(0.722f, 0.471f, 0.071f, 1f),
            AccentColor = new(0.749f, 0.227f, 0.471f, 1f), AccentSettings = new(0.420f, 0.259f, 0.769f, 1f),
            AccentStage = new(0.094f, 0.522f, 0.420f, 1f), AccentComposer = new(0.749f, 0.227f, 0.471f, 1f),
        },
    ];

    public static readonly (string Name, Vector3 Rgb)[] QuickAccents =
    [
        ("Mint",    new(0.28f, 0.92f, 0.64f)),
        ("Sakura",  new(1.00f, 0.52f, 0.75f)),
        ("Gold",    new(1.00f, 0.78f, 0.30f)),
        ("Sky",     new(0.30f, 0.82f, 1.00f)),
        ("Violet",  new(0.72f, 0.54f, 1.00f)),
        ("Coral",   new(0.96f, 0.62f, 0.34f)),
        ("Crimson", new(0.95f, 0.34f, 0.40f)),
    ];

    private static int _activeThemeId = 0;
    private static bool _useCustomAccent = false;
    private static Vector4 _customAccent = new(1.00f, 0.52f, 0.75f, 1f);

    private static StudioPalette? _activeCustomPalette;
    private static StudioPalette? _previewPalette;
    private static bool _previewMultiAccent;
    public static bool HasPreviewPalette => _previewPalette != null;
    public static bool HasActiveCustomTheme => _activeCustomPalette != null;
    public static void SetPreviewPalette(StudioPalette? palette, bool multiAccent = false)
    {
        _previewPalette = palette;
        _previewMultiAccent = multiAccent;
    }

    public static StudioPalette ActivePalette => _previewPalette
        ?? _activeCustomPalette
        ?? Palettes[Math.Clamp(_activeThemeId, 0, Palettes.Length - 1)];
    public static bool IsLightTheme => ActivePalette.IsLight;

    // Semantic theme-aware foreground & surface helpers for custom ImDrawList widgets
    public static Vector4 UiTextPrimary   => ActivePalette.Text;
    public static Vector4 UiTextSecondary => IsLightTheme
        ? Vector4.Lerp(ActivePalette.Text, ActivePalette.TextDisabled, 0.52f)
        : Vector4.Lerp(ActivePalette.Text, ActivePalette.TextDisabled, 0.42f);
    public static Vector4 UiTextMuted     => ActivePalette.TextDisabled;
    public static Vector4 UiIconOff       => IsLightTheme
        ? Vector4.Lerp(ActivePalette.Text, ActivePalette.TextDisabled, 0.45f)
        : Vector4.Lerp(ActivePalette.Text, ActivePalette.TextDisabled, 0.50f);
    public static Vector4 UiIconOffHover  => ActivePalette.Text;
    public static Vector4 UiIconSurface   => IsLightTheme
        ? new(ActivePalette.CardTop.X, ActivePalette.CardTop.Y, ActivePalette.CardTop.Z, 0.96f)
        : new(ActivePalette.ChildBg.X, ActivePalette.ChildBg.Y, ActivePalette.ChildBg.Z, 0.92f);
    public static Vector4 UiTrackBg       => IsLightTheme
        ? new(ActivePalette.FrameBg.X, ActivePalette.FrameBg.Y, ActivePalette.FrameBg.Z, 0.96f)
        : new(ActivePalette.WinBg.X * 0.95f, ActivePalette.WinBg.Y * 0.95f, ActivePalette.WinBg.Z * 0.95f, 0.92f);

    /// <summary>
    /// True on any non-default theme (Sakura, Nordic, Leica, Matcha, Daylight) or when Single Custom Accent is ON.
    /// Keeps Obsidian Glass default in classic multi-accent per-workspace mode.
    /// </summary>
    public static bool UseUnifiedThemeAccent => _previewPalette != null
        ? !_previewMultiAccent
        : (_useCustomAccent || _activeCustomPalette != null || _activeThemeId != 0);

    private static Vector4 _cachedCustomAccentInput;
    private static Vector4 _cachedCustomAccentAdapted;
    private static float   _cachedCustomAccentBgLum = -1f;

    public static Vector4 UnifiedThemeAccent
    {
        get
        {
            if (!_useCustomAccent)
                return ActivePalette.AccentHub;
            if (!IsLightTheme)
                return _customAccent;

            var p = ActivePalette;
            EnsureLightSurfaceCache(p);
            if (_cachedCustomAccentBgLum != _cachedBgLum || _cachedCustomAccentInput != _customAccent)
            {
                _cachedCustomAccentBgLum = _cachedBgLum;
                _cachedCustomAccentInput = _customAccent;
                _cachedCustomAccentAdapted = AdaptTextForLightBackground(_customAccent, _cachedBgLum, p.Text);
            }
            return _cachedCustomAccentAdapted;
        }
    }

    public static Vector4 ResolveAccent(Vector4? requested = null)
        => UseUnifiedThemeAccent ? UnifiedThemeAccent : (requested ?? ActiveAccent);

    /// <summary>
    /// Computes WCAG 2.1 relative luminance for an sRGB color (0..1 per channel).
    /// </summary>
    public static float RelativeLuminance(float r, float g, float b)
    {
        static float Linearize(float c)
        {
            c = Math.Clamp(c, 0f, 1f);
            return c <= 0.03928f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
        return 0.2126f * Linearize(r) + 0.7152f * Linearize(g) + 0.0722f * Linearize(b);
    }

    public static float ContrastRatio(Vector3 bg, Vector4 fg)
    {
        float l1 = RelativeLuminance(bg.X, bg.Y, bg.Z);
        float l2 = RelativeLuminance(fg.X, fg.Y, fg.Z);
        float hi = MathF.Max(l1, l2);
        float lo = MathF.Min(l1, l2);
        return (hi + 0.05f) / (lo + 0.05f);
    }

    // Lightweight Light-Mode surface luminance & status color cache (avoids 30+ binary searches per frame)
    private static Vector3 _cachedBgWin, _cachedBgChild, _cachedBgPopup;
    private static Vector4 _cachedBgInk;
    private static float   _cachedBgLum = -1f;
    private static Vector4 _cachedLightGreen, _cachedLightAmber, _cachedLightRed;

    private static void EnsureLightSurfaceCache(StudioPalette p)
    {
        if (_cachedBgLum >= 0f && _cachedBgWin == p.WinBg && _cachedBgChild == p.ChildBg &&
            _cachedBgPopup == p.PopupBg && _cachedBgInk == p.Text)
            return;

        _cachedBgWin   = p.WinBg;
        _cachedBgChild = p.ChildBg;
        _cachedBgPopup = p.PopupBg;
        _cachedBgInk   = p.Text;
        _cachedBgLum   = MathF.Min(
            RelativeLuminance(p.WinBg.X, p.WinBg.Y, p.WinBg.Z),
            MathF.Min(
                RelativeLuminance(p.ChildBg.X, p.ChildBg.Y, p.ChildBg.Z),
                RelativeLuminance(p.PopupBg.X, p.PopupBg.Y, p.PopupBg.Z)));

        _cachedLightGreen = AdaptTextForLightBackground(new(0.08f, 0.62f, 0.36f, 1f), _cachedBgLum, p.Text);
        _cachedLightAmber = AdaptTextForLightBackground(new(0.78f, 0.50f, 0.02f, 1f), _cachedBgLum, p.Text);
        _cachedLightRed   = AdaptTextForLightBackground(new(0.80f, 0.18f, 0.18f, 1f), _cachedBgLum, p.Text);
    }

    /// <summary>
    /// Automatically deepens bright or pastel text colors in Light Mode against the ACTUAL active
    /// surface luminance (WinBg / ChildBg / PopupBg) to guarantee WCAG AA readability (>= 4.8:1)
    /// on both crisp white paper and saturated pastel themes (e.g. Sakura Pink, Peach, Mint, Lavender).
    /// </summary>
    public static Vector4 AdaptText(Vector4 col)
    {
        if (!IsLightTheme)
            return col;
        var p = ActivePalette;
        EnsureLightSurfaceCache(p);
        return AdaptTextForLightBackground(col, _cachedBgLum, p.Text);
    }

    /// <summary>
    /// Pure helper for contrast-aware text darkening on any light background luminance.
    /// </summary>
    public static Vector4 AdaptTextForLightBackground(Vector4 col, float bgRelLum, Vector4 inkFallback, float minContrast = 4.8f)
    {
        float effBgLum = Math.Clamp(bgRelLum, 0.22f, 1.0f);
        float maxFgLum = MathF.Max(0.012f, (effBgLum + 0.05f) / MathF.Max(minContrast, 3.0f) - 0.05f);
        float curLum = RelativeLuminance(col.X, col.Y, col.Z);
        if (curLum <= maxFgLum)
            return col;

        // Binary-search a uniform sRGB darkening scale so hue stays vibrant and exact contrast is met
        float lo = 0.0f, hi = 1.0f;
        for (int i = 0; i < 12; i++)
        {
            float mid = (lo + hi) * 0.5f;
            float l = RelativeLuminance(col.X * mid, col.Y * mid, col.Z * mid);
            if (l > maxFgLum) hi = mid;
            else lo = mid;
        }

        Vector4 darkened = new(
            Math.Clamp(col.X * lo, 0f, 1f),
            Math.Clamp(col.Y * lo, 0f, 1f),
            Math.Clamp(col.Z * lo, 0f, 1f),
            col.W);

        // If the original color was very bright pastel (heavy darkening needed), blend slightly toward theme ink
        // to avoid muddy brown/olive tones on yellow/amber while keeping rich hue identity.
        if (lo < 0.45f)
        {
            float inkMix = Math.Clamp((0.45f - lo) * 0.35f, 0f, 0.22f);
            darkened = new Vector4(
                Math.Clamp(darkened.X + (inkFallback.X - darkened.X) * inkMix, 0f, 1f),
                Math.Clamp(darkened.Y + (inkFallback.Y - darkened.Y) * inkMix, 0f, 1f),
                Math.Clamp(darkened.Z + (inkFallback.Z - darkened.Z) * inkMix, 0f, 1f),
                col.W);
        }

        return darkened;
    }

    private static CustomThemeDto? _cachedCustomThemeDto;
    private static StudioPalette?  _cachedCustomThemePalette;

    public static void ApplyConfig(StudioConfig cfg)
    {
        _activeThemeId = Math.Clamp(cfg.UiThemeId, 0, Palettes.Length - 1);
        _activeCustomPalette = null;
        if (!string.IsNullOrWhiteSpace(cfg.ActiveCustomThemeName) && cfg.CustomThemes != null)
        {
            CustomThemeDto? match = null;
            var themes = cfg.CustomThemes;
            for (int i = 0; i < themes.Count; i++)
            {
                if (string.Equals(themes[i].Name, cfg.ActiveCustomThemeName, StringComparison.OrdinalIgnoreCase))
                {
                    match = themes[i];
                    break;
                }
            }
            if (match != null)
            {
                if (!ReferenceEquals(match, _cachedCustomThemeDto) || _cachedCustomThemePalette == null)
                {
                    _cachedCustomThemeDto = match;
                    _cachedCustomThemePalette = FromCustomDto(match);
                }
                _activeCustomPalette = _cachedCustomThemePalette;
            }
        }
        _useCustomAccent = cfg.UiUseCustomAccent;
        float r = float.IsFinite(cfg.UiCustomAccentR) ? Math.Clamp(cfg.UiCustomAccentR, 0.05f, 1f) : 1.00f;
        float g = float.IsFinite(cfg.UiCustomAccentG) ? Math.Clamp(cfg.UiCustomAccentG, 0.05f, 1f) : 0.52f;
        float b = float.IsFinite(cfg.UiCustomAccentB) ? Math.Clamp(cfg.UiCustomAccentB, 0.05f, 1f) : 0.75f;
        _customAccent = new Vector4(r, g, b, 1f);
        ApplyOrnamentConfig(cfg);
    }

    public static StudioPalette FromCustomDto(CustomThemeDto dto)
    {
        static float SafeUnit(float x, float fb) => float.IsFinite(x) ? Math.Clamp(x, 0f, 1f) : fb;
        static Vector3 V3(float[]? a, Vector3 fb) => a != null && a.Length >= 3
            ? new(SafeUnit(a[0], fb.X), SafeUnit(a[1], fb.Y), SafeUnit(a[2], fb.Z)) : fb;
        static Vector4 V4(float[]? a, Vector4 fb) => a != null && a.Length >= 4
            ? new(SafeUnit(a[0], fb.X), SafeUnit(a[1], fb.Y), SafeUnit(a[2], fb.Z), SafeUnit(a[3], fb.W)) : fb;

        var fb = Palettes[0];
        return new StudioPalette
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? "My Theme" : dto.Name.Trim(),
            IsLight = dto.IsLight,
            WinBg = V3(dto.WinBg, fb.WinBg),
            ChildBg = V3(dto.ChildBg, fb.ChildBg),
            PopupBg = V3(dto.PopupBg, fb.PopupBg),
            TitleBg = V3(dto.TitleBg, fb.TitleBg),
            FrameBg = V3(dto.FrameBg, fb.FrameBg),
            ButtonBg = V3(dto.ButtonBg, fb.ButtonBg),
            CardTop = V3(dto.CardTop, fb.CardTop),
            CardBot = V3(dto.CardBot, fb.CardBot),
            Text = V4(dto.Text, fb.Text),
            TextDisabled = V4(dto.TextDisabled, fb.TextDisabled),
            Border = V4(dto.Border, fb.Border),
            AccentHub = V4(dto.AccentHub, fb.AccentHub),
            AccentLighting = V4(dto.AccentLighting, fb.AccentLighting),
            AccentColor = V4(dto.AccentColor, fb.AccentColor),
            AccentSettings = V4(dto.AccentSettings, fb.AccentSettings),
            AccentStage = V4(dto.AccentStage, fb.AccentStage),
            AccentComposer = V4(dto.AccentComposer, fb.AccentComposer),
        };
    }

    public static CustomThemeDto ToCustomDto(StudioPalette p)
    {
        static float[] A3(Vector3 v) => [MathF.Round(v.X, 4), MathF.Round(v.Y, 4), MathF.Round(v.Z, 4)];
        static float[] A4(Vector4 v) => [MathF.Round(v.X, 4), MathF.Round(v.Y, 4), MathF.Round(v.Z, 4), MathF.Round(v.W, 4)];
        return new CustomThemeDto
        {
            Name = string.IsNullOrWhiteSpace(p.Name) ? "My Theme" : p.Name.Trim(),
            IsLight = p.IsLight,
            WinBg = A3(p.WinBg), ChildBg = A3(p.ChildBg), PopupBg = A3(p.PopupBg),
            TitleBg = A3(p.TitleBg), FrameBg = A3(p.FrameBg), ButtonBg = A3(p.ButtonBg),
            CardTop = A3(p.CardTop), CardBot = A3(p.CardBot),
            Text = A4(p.Text), TextDisabled = A4(p.TextDisabled), Border = A4(p.Border),
            AccentHub = A4(p.AccentHub), AccentLighting = A4(p.AccentLighting), AccentColor = A4(p.AccentColor),
            AccentSettings = A4(p.AccentSettings), AccentStage = A4(p.AccentStage), AccentComposer = A4(p.AccentComposer),
        };
    }

    // Workspace Soft Accents (unified on non-default themes / custom accent; classic per-workspace on Obsidian Glass)
    public static Vector4 AccentHub      => UseUnifiedThemeAccent ? UnifiedThemeAccent : ActivePalette.AccentHub;
    public static Vector4 AccentLighting => UseUnifiedThemeAccent ? UnifiedThemeAccent : ActivePalette.AccentLighting;
    public static Vector4 AccentColor    => UseUnifiedThemeAccent ? UnifiedThemeAccent : ActivePalette.AccentColor;
    public static Vector4 AccentSettings => UseUnifiedThemeAccent ? UnifiedThemeAccent : ActivePalette.AccentSettings;
    public static Vector4 AccentStage    => UseUnifiedThemeAccent ? UnifiedThemeAccent : ActivePalette.AccentStage;
    public static Vector4 AccentComposer => UseUnifiedThemeAccent ? UnifiedThemeAccent : ActivePalette.AccentComposer;

    // Semantic Status Accents (cached per Light-Mode surface palette for 0-overhead crisp WCAG readability)
    public static Vector4 StatusGreen { get { if (!IsLightTheme) return new(0.26f, 0.94f, 0.58f, 1f); EnsureLightSurfaceCache(ActivePalette); return _cachedLightGreen; } }
    public static Vector4 StatusAmber { get { if (!IsLightTheme) return new(1.00f, 0.78f, 0.26f, 1f); EnsureLightSurfaceCache(ActivePalette); return _cachedLightAmber; } }
    public static Vector4 StatusRed   { get { if (!IsLightTheme) return new(0.96f, 0.44f, 0.40f, 1f); EnsureLightSurfaceCache(ActivePalette); return _cachedLightRed; } }

    public static Vector4 ActiveAccent { get; private set; } = new(0.64f, 0.74f, 1.00f, 1f);

    public static Vector4 GetWorkspaceAccent(int workspaceMode) => workspaceMode switch
    {
        1 => AccentLighting,
        2 => AccentColor,
        3 => AccentSettings,
        4 => AccentStage,
        5 => AccentComposer,
        _ => AccentHub,
    };

    public readonly struct Scope : IDisposable
    {
        private readonly int _colors;
        private readonly int _vars;

        internal Scope(int colors, int vars)
        {
            _colors = colors;
            _vars = vars;
        }

        public void Dispose()
        {
            if (_vars > 0) ImGui.PopStyleVar(_vars);
            if (_colors > 0) ImGui.PopStyleColor(_colors);
        }
    }

    public static Scope Push(int workspaceMode, float windowBgAlpha)
    {
        float alpha = float.IsFinite(windowBgAlpha) ? Math.Clamp(windowBgAlpha, 0.35f, 1.00f) : 0.94f;
        Vector4 acc = GetWorkspaceAccent(workspaceMode);
        ActiveAccent = acc;

        int c = 0;
        int v = 0;

        void PushCol(ImGuiCol idx, Vector4 col) { ImGui.PushStyleColor(idx, col); c++; }
        void PushVarF(ImGuiStyleVar idx, float val) { ImGui.PushStyleVar(idx, val); v++; }
        void PushVarV(ImGuiStyleVar idx, Vector2 val) { ImGui.PushStyleVar(idx, val); v++; }

        // Translucent glass surfaces driven by ActivePalette
        var p = ActivePalette;
        // On Light Theme, keep window paper more opaque so dark/bright game objects behind the window
        // do not create harsh diagonal patches while still honoring the user's Window Opacity slider.
        float winAlpha   = p.IsLight ? Math.Clamp(0.45f + alpha * 0.55f, 0.64f, 1.00f) : alpha;
        float childAlpha = p.IsLight ? Math.Clamp(winAlpha, 0.84f, 0.99f) : Math.Clamp(alpha * 0.68f, 0.38f, 0.76f);
        float frameAlpha = p.IsLight ? Math.Clamp(winAlpha, 0.86f, 0.99f) : Math.Clamp(alpha * 0.82f, 0.52f, 0.82f);

        static Vector4 Blend(Vector3 baseCol, Vector4 tint, float t, float a)
            => new(
                Math.Clamp(baseCol.X + (tint.X - baseCol.X) * t, 0f, 1f),
                Math.Clamp(baseCol.Y + (tint.Y - baseCol.Y) * t, 0f, 1f),
                Math.Clamp(baseCol.Z + (tint.Z - baseCol.Z) * t, 0f, 1f),
                a);

        PushCol(ImGuiCol.Text,               p.Text);
        PushCol(ImGuiCol.TextDisabled,       p.TextDisabled);
        PushCol(ImGuiCol.WindowBg,           new(p.WinBg.X, p.WinBg.Y, p.WinBg.Z, winAlpha));
        PushCol(ImGuiCol.ChildBg,            new(p.ChildBg.X, p.ChildBg.Y, p.ChildBg.Z, childAlpha));
        PushCol(ImGuiCol.PopupBg,            new(p.PopupBg.X, p.PopupBg.Y, p.PopupBg.Z, 0.96f));
        PushCol(ImGuiCol.Border,             p.Border);
        PushCol(ImGuiCol.BorderShadow,       new(0.00f, 0.00f, 0.00f, 0.00f));

        PushCol(ImGuiCol.TitleBg,            new(p.TitleBg.X, p.TitleBg.Y, p.TitleBg.Z, Math.Clamp(alpha + 0.04f, 0.58f, 0.98f)));
        PushCol(ImGuiCol.TitleBgActive,      Blend(p.TitleBg, acc, p.IsLight ? 0.12f : 0.07f, Math.Clamp(alpha + 0.05f, 0.62f, 0.98f)));
        PushCol(ImGuiCol.TitleBgCollapsed,   new(p.TitleBg.X, p.TitleBg.Y, p.TitleBg.Z, 0.84f));

        PushCol(ImGuiCol.FrameBg,            new(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, frameAlpha));
        PushCol(ImGuiCol.FrameBgHovered,     Blend(p.FrameBg, acc, p.IsLight ? 0.14f : 0.10f, Math.Clamp(frameAlpha + 0.10f, 0.65f, 0.95f)));
        PushCol(ImGuiCol.FrameBgActive,      Blend(p.FrameBg, acc, p.IsLight ? 0.22f : 0.16f, 0.96f));

        PushCol(ImGuiCol.Button,             new(p.ButtonBg.X, p.ButtonBg.Y, p.ButtonBg.Z, Math.Clamp(frameAlpha + 0.06f, 0.62f, 0.92f)));
        PushCol(ImGuiCol.ButtonHovered,      Blend(p.ButtonBg, acc, p.IsLight ? 0.20f : 0.18f, 0.95f));
        PushCol(ImGuiCol.ButtonActive,       Blend(p.ButtonBg, acc, p.IsLight ? 0.30f : 0.26f, 1.00f));

        PushCol(ImGuiCol.Header,             Blend(p.FrameBg, acc, p.IsLight ? 0.14f : 0.08f, 0.78f));
        PushCol(ImGuiCol.HeaderHovered,      Blend(p.FrameBg, acc, p.IsLight ? 0.22f : 0.16f, 0.90f));
        PushCol(ImGuiCol.HeaderActive,       Blend(p.FrameBg, acc, p.IsLight ? 0.30f : 0.24f, 0.96f));

        PushCol(ImGuiCol.CheckMark,          acc);
        PushCol(ImGuiCol.SliderGrab,         new(acc.X, acc.Y, acc.Z, 0.88f));
        PushCol(ImGuiCol.SliderGrabActive,   acc);

        PushCol(ImGuiCol.Separator,          new(p.Border.X, p.Border.Y, p.Border.Z, p.Border.W));
        PushCol(ImGuiCol.SeparatorHovered,   new(acc.X, acc.Y, acc.Z, 0.55f));
        PushCol(ImGuiCol.SeparatorActive,    acc);

        PushCol(ImGuiCol.ScrollbarBg,        p.IsLight ? new(0.86f, 0.88f, 0.92f, 0.40f) : new(0.05f, 0.06f, 0.08f, 0.14f));
        PushCol(ImGuiCol.ScrollbarGrab,      p.IsLight ? new(0.50f, 0.56f, 0.68f, 0.42f) : new(0.62f, 0.70f, 0.86f, 0.28f));
        PushCol(ImGuiCol.ScrollbarGrabHovered, new(acc.X, acc.Y, acc.Z, 0.55f));
        PushCol(ImGuiCol.ScrollbarGrabActive,  new(acc.X, acc.Y, acc.Z, 0.80f));

        PushCol(ImGuiCol.ResizeGrip,         new(acc.X, acc.Y, acc.Z, 0.20f));
        PushCol(ImGuiCol.ResizeGripHovered,  new(acc.X, acc.Y, acc.Z, 0.55f));
        PushCol(ImGuiCol.ResizeGripActive,   new(acc.X, acc.Y, acc.Z, 0.85f));

        PushCol(ImGuiCol.Tab,                new(p.FrameBg.X, p.FrameBg.Y, p.FrameBg.Z, 0.78f));
        PushCol(ImGuiCol.TabHovered,         Blend(p.FrameBg, acc, 0.20f, 0.92f));
        PushCol(ImGuiCol.TabActive,          Blend(p.FrameBg, acc, 0.26f, 0.96f));

        // Soft rounded glass geometry & airy spacing
        PushVarF(ImGuiStyleVar.WindowRounding,    10f);
        PushVarF(ImGuiStyleVar.ChildRounding,      8f);
        PushVarF(ImGuiStyleVar.FrameRounding,      6f);
        PushVarF(ImGuiStyleVar.PopupRounding,      8f);
        PushVarF(ImGuiStyleVar.GrabRounding,       6f);
        PushVarF(ImGuiStyleVar.ScrollbarRounding,  8f);
        PushVarF(ImGuiStyleVar.TabRounding,        6f);
        PushVarF(ImGuiStyleVar.WindowBorderSize,   1f);
        PushVarF(ImGuiStyleVar.ChildBorderSize,    1f);
        PushVarF(ImGuiStyleVar.FrameBorderSize,    1f);
        PushVarF(ImGuiStyleVar.PopupBorderSize,    1f);
        PushVarF(ImGuiStyleVar.ScrollbarSize,     10f);
        PushVarF(ImGuiStyleVar.GrabMinSize,       10f);
        PushVarV(ImGuiStyleVar.WindowPadding,     new(11f, 9f));
        PushVarV(ImGuiStyleVar.FramePadding,      new(7f, 4.5f));
        PushVarV(ImGuiStyleVar.ItemSpacing,       new(7f, 5.5f));

        return new Scope(c, v);
    }

    /// <summary>
    /// Draws a subtle top ambient accent glow and frosted glass specular rim along the top of the current window.
    /// </summary>
    public static void DrawWindowGlassChrome(int workspaceMode)
    {
        Vector4 acc = GetWorkspaceAccent(workspaceMode);
        var dl = ImGui.GetWindowDrawList();
        Vector2 winPos = ImGui.GetWindowPos();
        Vector2 winSize = ImGui.GetWindowSize();
        float titleH = ImGui.GetFrameHeight();

        // Soft ambient top wash below title bar
        Vector2 washMin = new(winPos.X + 1f, winPos.Y + titleH);
        Vector2 washMax = new(winPos.X + winSize.X - 1f, MathF.Min(winPos.Y + winSize.Y - 1f, winPos.Y + titleH + 54f));
        uint topTint = U32(acc.X, acc.Y, acc.Z, 0.085f);
        uint botTint = U32(acc.X, acc.Y, acc.Z, 0.000f);
        dl.AddRectFilledMultiColor(washMin, washMax, topTint, topTint, botTint, botTint);

        // Crisp 1px frosted glass specular edge beneath title bar
        dl.AddLine(
            new Vector2(winPos.X + 10f, winPos.Y + titleH),
            new Vector2(winPos.X + winSize.X - 10f, winPos.Y + titleH),
            U32(0.88f, 0.93f, 1.00f, 0.14f), 1.0f);

        // Optional decorative window ornament / custom PNG texture behind UI content
        DrawWindowOrnaments(dl, winPos, winSize, titleH, acc);
    }

    /// <summary>
    /// Reusable frosted-glass card/pill background with vertical gradient, soft accent wash, top specular edge, and hairline border.
    /// </summary>
    public static void DrawGlassCardBackground(
        ImDrawListPtr dl, Vector2 min, Vector2 max, Vector4 accent, float rounding, bool active, bool hovered, bool held = false, bool respectUnifiedAccent = true)
    {
        if (respectUnifiedAccent)
            accent = ResolveAccent(accent);
        var p = ActivePalette;
        float mul = held ? (p.IsLight ? 0.94f : 0.88f) : 1.0f;
        float topBlend = active ? (p.IsLight ? 0.16f : 0.14f) : (hovered ? (p.IsLight ? 0.09f : 0.08f) : 0f);
        float botBlend = active ? (p.IsLight ? 0.10f : 0.06f) : 0f;

        Vector3 ct = p.CardTop;
        Vector3 cb = p.CardBot;
        Vector4 topCol = new(
            Math.Clamp((ct.X + (accent.X - ct.X) * topBlend) * mul, 0f, 1f),
            Math.Clamp((ct.Y + (accent.Y - ct.Y) * topBlend) * mul, 0f, 1f),
            Math.Clamp((ct.Z + (accent.Z - ct.Z) * topBlend) * mul, 0f, 1f),
            active ? 0.95f : (hovered ? 0.93f : 0.88f));
        Vector4 botCol = new(
            Math.Clamp((cb.X + (accent.X - cb.X) * botBlend) * mul, 0f, 1f),
            Math.Clamp((cb.Y + (accent.Y - cb.Y) * botBlend) * mul, 0f, 1f),
            Math.Clamp((cb.Z + (accent.Z - cb.Z) * botBlend) * mul, 0f, 1f),
            active ? 0.97f : (hovered ? 0.95f : 0.91f));

        // Base rounded fill + vertical glass gradient overlay
        dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(botCol), rounding);
        float inset = MathF.Min(2f, rounding * 0.35f);
        dl.AddRectFilledMultiColor(
            new Vector2(min.X + inset, min.Y + 1f),
            new Vector2(max.X - inset, max.Y - 1f),
            ImGui.ColorConvertFloat4ToU32(topCol),
            ImGui.ColorConvertFloat4ToU32(topCol),
            ImGui.ColorConvertFloat4ToU32(botCol),
            ImGui.ColorConvertFloat4ToU32(botCol));

        // Top 1px frosted specular rim
        dl.AddLine(
            new Vector2(min.X + rounding, min.Y + 1f),
            new Vector2(max.X - rounding, min.Y + 1f),
            p.IsLight
                ? U32(1f, 1f, 1f, active ? 0.65f : 0.45f)
                : U32(1f, 1f, 1f, active ? 0.22f : (hovered ? 0.18f : 0.10f)), 1.0f);

        Vector4 borderCol = active
            ? new Vector4(accent.X, accent.Y, accent.Z, hovered ? 0.95f : 0.72f)
            : (hovered
                ? new Vector4(accent.X * 0.65f + 0.35f, accent.Y * 0.65f + 0.35f, accent.Z * 0.65f + 0.35f, 0.55f)
                : new Vector4(p.Border.X, p.Border.Y, p.Border.Z, MathF.Max(0.18f, p.Border.W)));
        dl.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(borderCol), rounding, ImDrawFlags.None, active ? 1.35f : 1.0f);
    }

    /// <summary>
    /// Begins a borderless scroll container with transparent ChildBg so outer workspace scrollers
    /// never double-stack semi-transparent ChildBg fills behind inner bordered cards/lists.
    /// </summary>
    public static bool BeginScrollChild(string id, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        bool open = ImGui.BeginChild(id, size, false);
        ImGui.PopStyleColor();
        return open;
    }

    /// <summary>
    /// Theme-aware segmented preset/option pill button (e.g., Swirly Bokeh, Mist, Backdrop Bokeh, AA, Film Grain).
    /// Renders clean light porcelain pills on Daylight Paper and classic frosted dark pills on dark themes.
    /// </summary>
    public static bool DrawOptionPill(
        string id,
        string label,
        Vector2 size,
        bool active,
        Vector4 accent,
        string? tooltip = null,
        bool respectUnifiedAccent = true)
    {
        if (respectUnifiedAccent)
            accent = ResolveAccent(accent);

        Vector2 p0 = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        var p = ActivePalette;
        Vector4 bg, brd, txt;

        if (p.IsLight)
        {
            Vector4 inkAcc = AdaptText(accent);
            if (active)
            {
                float tint = held ? 0.24f : (hov ? 0.20f : 0.14f);
                bg = new Vector4(
                    Math.Clamp(p.CardTop.X * (1f - tint) + inkAcc.X * tint, 0f, 1f),
                    Math.Clamp(p.CardTop.Y * (1f - tint) + inkAcc.Y * tint, 0f, 1f),
                    Math.Clamp(p.CardTop.Z * (1f - tint) + inkAcc.Z * tint, 0f, 1f),
                    1.00f);
                brd = new Vector4(inkAcc.X, inkAcc.Y, inkAcc.Z, hov ? 0.92f : 0.78f);
                txt = new Vector4(inkAcc.X, inkAcc.Y, inkAcc.Z, 1.00f);
            }
            else
            {
                float mul = held ? 0.91f : (hov ? 0.95f : 1.00f);
                bg = new Vector4(p.ButtonBg.X * mul, p.ButtonBg.Y * mul, p.ButtonBg.Z * mul, 0.98f);
                brd = hov
                    ? new Vector4(ActiveAccent.X, ActiveAccent.Y, ActiveAccent.Z, 0.58f)
                    : new Vector4(p.Border.X, p.Border.Y, p.Border.Z, MathF.Max(p.Border.W, 0.26f));
                txt = hov ? UiTextPrimary : UiTextSecondary;
            }
        }
        else
        {
            if (active)
            {
                bg = new Vector4(accent.X, accent.Y, accent.Z, held ? 0.28f : (hov ? 0.25f : 0.20f));
                brd = new Vector4(accent.X, accent.Y, accent.Z, hov ? 0.95f : 0.82f);
                txt = accent;
            }
            else
            {
                float mul = held ? 0.88f : (hov ? 1.18f : 0.94f);
                bg = new Vector4(
                    MathF.Min(1f, p.ButtonBg.X * mul),
                    MathF.Min(1f, p.ButtonBg.Y * mul),
                    MathF.Min(1f, p.ButtonBg.Z * mul),
                    0.94f);
                brd = hov
                    ? new Vector4(accent.X, accent.Y, accent.Z, 0.65f)
                    : new Vector4(p.Border.X, p.Border.Y, p.Border.Z, MathF.Max(p.Border.W * 1.45f, 0.30f));
                txt = hov ? p.Text : p.TextDisabled;
            }
        }

        dl.AddRectFilled(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(bg), 4.5f);
        dl.AddRect(p0, p0 + size, ImGui.ColorConvertFloat4ToU32(brd), 4.5f, ImDrawFlags.None, active ? 1.25f : 1.0f);
        string displayLbl = TruncateTextWithEllipsis(label, MathF.Max(20f, size.X - 8f));
        Vector2 ts = ImGui.CalcTextSize(displayLbl);
        dl.AddText(new Vector2(p0.X + (size.X - ts.X) * 0.5f, p0.Y + (size.Y - ts.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(txt), displayLbl);

        if (hov && !string.IsNullOrEmpty(tooltip))
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    /// <summary>
    /// Native ImGui SliderFloat enhanced with a Glass / Soft Accent fill wash, luminous bottom progress rail,
    /// and soft-glow position tick — preserving 100% of Ctrl+Click text input, Undo activation, and tooltips.
    /// </summary>
    public static bool SliderFloatGlass(string label, ref float val, float min, float max, string fmt, Vector4? accentOverride = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        Vector4 acc = ResolveAccent(accentOverride);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(0f, 0f, 0f, 0f));
        bool changed = ImGui.SliderFloat(label, ref val, min, max, fmt, flags);
        ImGui.PopStyleColor(2);

        float denom = max - min;
        float norm;
        if ((flags & ImGuiSliderFlags.Logarithmic) != 0 && min > 0f && max > min)
        {
            float clamped = Math.Clamp(val, min, max);
            norm = Math.Clamp(MathF.Log(clamped / min) / MathF.Log(max / min), 0f, 1f);
        }
        else
        {
            norm = MathF.Abs(denom) > 1e-6f ? Math.Clamp((val - min) / denom, 0f, 1f) : 0f;
        }
        DrawGlassSliderAccent(label, norm, acc);
        return changed;
    }

    /// <summary>
    /// Native ImGui SliderInt enhanced with Glass / Soft Accent fill & luminous progress rail.
    /// </summary>
    public static bool SliderIntGlass(string label, ref int val, int min, int max, Vector4? accentOverride = null)
    {
        Vector4 acc = ResolveAccent(accentOverride);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(0f, 0f, 0f, 0f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(0f, 0f, 0f, 0f));
        bool changed = ImGui.SliderInt(label, ref val, min, max);
        ImGui.PopStyleColor(2);

        float denom = max - min;
        float norm = MathF.Abs(denom) > 1e-6f ? Math.Clamp((val - min) / denom, 0f, 1f) : 0f;
        DrawGlassSliderAccent(label, norm, acc);
        return changed;
    }

    private static void DrawGlassSliderAccent(string label, float norm, Vector4 acc)
    {
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        // When user Ctrl+Clicks to type an exact value, leave the native text box clean
        if (act && ImGui.GetIO().WantTextInput)
            return;

        Vector2 rMin = ImGui.GetItemRectMin();
        Vector2 rMax = ImGui.GetItemRectMax();

        // GetItemRectMax().X includes the right-side visible label; subtract it cleanly with zero substring allocations
        float frameMaxX = rMax.X;
        if (label.Length > 0 && !label.StartsWith("##", StringComparison.Ordinal))
        {
            float visW = ImGui.CalcTextSize(label, true).X;
            if (visW > 0f)
                frameMaxX -= visW + ImGui.GetStyle().ItemInnerSpacing.X;
        }

        float w = frameMaxX - rMin.X;
        float h = rMax.Y - rMin.Y;
        if (w < 12f || h < 8f) return;

        var dl = ImGui.GetWindowDrawList();
        float pad = 2.0f;
        float fillRight = rMin.X + pad + (w - pad * 2f) * norm;

        // Soft luminous accent fill wash (subtle so centered value text remains razor-sharp)
        if (fillRight > rMin.X + pad + 1f)
        {
            float washA = act ? 0.24f : (hov ? 0.19f : 0.14f);
            dl.AddRectFilled(
                new Vector2(rMin.X + 1f, rMin.Y + 1f),
                new Vector2(fillRight, rMax.Y - 1f),
                U32(acc.X, acc.Y, acc.Z, washA), 5f);

            // Luminous slim 2.2px progress rail along bottom edge
            dl.AddRectFilled(
                new Vector2(rMin.X + pad, rMax.Y - 3.2f),
                new Vector2(fillRight, rMax.Y - 1.0f),
                U32(acc.X, acc.Y, acc.Z, act ? 0.98f : (hov ? 0.88f : 0.72f)), 1.5f);
        }

        // Crisp luminous thumb pill at current value
        float tx = Math.Clamp(fillRight, rMin.X + 4f, frameMaxX - 4f);
        if (hov || act)
        {
            dl.AddRectFilled(
                new Vector2(tx - 3.6f, rMin.Y + 2.5f),
                new Vector2(tx + 3.6f, rMax.Y - 2.5f),
                U32(acc.X, acc.Y, acc.Z, act ? 0.30f : 0.20f), 3f);
        }
        dl.AddRectFilled(
            new Vector2(tx - 1.6f, rMin.Y + 3.5f),
            new Vector2(tx + 1.6f, rMax.Y - 3.5f),
            U32(
                MathF.Min(1f, acc.X * 0.75f + 0.25f),
                MathF.Min(1f, acc.Y * 0.75f + 0.25f),
                MathF.Min(1f, acc.Z * 0.75f + 0.25f),
                act ? 1.0f : (hov ? 0.95f : 0.80f)), 2f);

        // Top glass specular hairline
        dl.AddLine(
            new Vector2(rMin.X + 5f, rMin.Y + 1f),
            new Vector2(frameMaxX - 5f, rMin.Y + 1f),
            U32(1f, 1f, 1f, hov ? 0.16f : 0.08f), 1f);
    }

    /// <summary>
    /// Frosted-glass CollapsingHeader with a glowing left soft-accent bar.
    /// </summary>
    public static bool GlassCollapsingHeader(string label, Vector4 accent, ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.None)
    {
        accent = ResolveAccent(accent);
        bool open = ImGui.CollapsingHeader(label, flags);
        Vector2 rMin = ImGui.GetItemRectMin();
        Vector2 rMax = ImGui.GetItemRectMax();
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(
            new Vector2(rMin.X + 1f, rMin.Y + 3f),
            new Vector2(rMin.X + 4f, rMax.Y - 3f),
            U32(accent.X, accent.Y, accent.Z, open ? 0.95f : 0.45f), 2f);

        dl.AddLine(
            new Vector2(rMin.X + 6f, rMin.Y + 1f),
            new Vector2(rMax.X - 6f, rMin.Y + 1f),
            U32(1f, 1f, 1f, 0.10f), 1f);

        return open;
    }

    /// <summary>
    /// Truncates a string to fit within <paramref name="maxWidth"/> pixels using the active ImGui font,
    /// appending "..." when clipped. Returns the original string untouched when it already fits.
    /// </summary>
    public static string TruncateTextWithEllipsis(string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 12f)
            return string.Empty;

        if (ImGui.CalcTextSize(text).X <= maxWidth)
            return text;

        const string ellipsis = "...";
        float ellW = ImGui.CalcTextSize(ellipsis).X;
        if (maxWidth <= ellW)
            return ellipsis;

        int lo = 0;
        int hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (ImGui.CalcTextSize(text.AsSpan(0, mid)).X + ellW <= maxWidth)
                lo = mid;
            else
                hi = mid - 1;
        }

        if (lo <= 0)
            return ellipsis;

        return string.Concat(text.AsSpan(0, lo).TrimEnd(), ellipsis);
    }

    /// <summary>
    /// Low-allocation frosted-glass status pill primitive returning click &amp; hover state
    /// so callers can build tooltips lazily on hover without allocating delegates or strings every frame.
    /// </summary>
    public static bool DrawStatusPillInteractive(string label, int state, bool clickable, out bool hovered, string? idOverride = null, bool appendStateSuffix = true)
    {
        Vector4 col = state switch
        {
            2 => StatusGreen,
            1 => StatusAmber,
            _ => StatusRed,
        };
        string display = !appendStateSuffix
            ? label
            : state switch
            {
                2 => label,
                1 => $"{label} · OFF",
                _ => $"{label} · ?",
            };

        Vector2 textSize = ImGui.CalcTextSize(display);
        float dotArea = 12f;
        float padX = 7f;
        float h = MathF.Max(19f, textSize.Y + 5f);
        Vector2 size = new(padX + dotArea + textSize.X + padX, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(idOverride ?? $"##pill_{label}", size);
        bool hov = ImGui.IsItemHovered();
        hovered = hov;

        var dl = ImGui.GetWindowDrawList();
        float bgA = (hov && clickable) ? 0.24f : (state == 2 ? 0.13f : 0.11f);
        float bdA = (hov && clickable) ? 0.90f : (state == 2 ? 0.44f : 0.40f);

        dl.AddRectFilled(origin, maxPos, U32(col.X, col.Y, col.Z, bgA), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(col.X, col.Y, col.Z, bdA), h * 0.5f, ImDrawFlags.None, (hov && clickable) ? 1.3f : 1.0f);

        Vector2 dot = new(origin.X + padX + 3.5f, origin.Y + h * 0.5f);
        dl.AddCircleFilled(dot, 4.2f, U32(col.X, col.Y, col.Z, 0.26f), 12);
        dl.AddCircleFilled(dot, 2.4f, U32(col.X, col.Y, col.Z, 1.00f), 12);

        uint txtCol = IsLightTheme
            ? U32(col.X * 0.86f, col.Y * 0.86f, col.Z * 0.86f, 1.0f)
            : U32(
                MathF.Min(1f, col.X * 0.45f + 0.58f),
                MathF.Min(1f, col.Y * 0.45f + 0.58f),
                MathF.Min(1f, col.Z * 0.45f + 0.58f),
                1.0f);
        dl.AddText(new Vector2(origin.X + padX + dotArea, origin.Y + (h - textSize.Y) * 0.5f), txtCol, display);

        return clicked && clickable;
    }

    /// <summary>
    /// Compact frosted-glass status pill chip (supports hover highlight, tooltip &amp; 1-click enable).
    /// state: 2 = Enabled (green), 1 = Disabled clickable (amber), 0 = Missing (rose).
    /// </summary>
    public static void DrawStatusPill(string label, int state, string shaderDesc, Action onEnableClick, bool allowClickWhenMissing = false, bool appendStateSuffix = true, string? statusLineOverride = null)
    {
        bool clickable = state == 1 || (allowClickWhenMissing && state == 0);
        bool clicked = DrawStatusPillInteractive(label, state, clickable, out bool hov, appendStateSuffix: appendStateSuffix);

        if (hov)
        {
            string tip = !string.IsNullOrEmpty(statusLineOverride)
                ? $"{shaderDesc}\n{statusLineOverride}"
                : state switch
                {
                    2 => $"{shaderDesc}\nStatus: ENABLED & READY",
                    1 => $"{shaderDesc}\nStatus: Disabled in ReShade.\nClick to 1-Click Enable!",
                    _ => allowClickWhenMissing
                        ? $"{shaderDesc}\nClick to open Settings."
                        : $"{shaderDesc}\nStatus: Shader not loaded in active ReShade preset.",
                };
            ImGui.SetTooltip(tip);
        }

        if (clicked)
            onEnableClick();
    }

    /// <summary>
    /// Compact frosted-glass version pill for the status bar.
    /// </summary>
    public static void DrawVersionPill(string text, Vector4 accent, string? tooltip = null)
    {
        Vector2 ts = ImGui.CalcTextSize(text);
        float h = MathF.Max(19f, ts.Y + 5f);
        Vector2 size = new(ts.X + 14f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        ImGui.Dummy(size);
        bool hov = ImGui.IsItemHovered();

        accent = AdaptText(accent);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(accent.X, accent.Y, accent.Z, IsLightTheme ? 0.16f : 0.14f), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(accent.X, accent.Y, accent.Z, IsLightTheme ? 0.52f : 0.45f), h * 0.5f);
        dl.AddText(new Vector2(origin.X + 7f, origin.Y + (h - ts.Y) * 0.5f), U32(accent.X, accent.Y, accent.Z, 1f), text);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }
    }

    /// <summary>
    /// Draws a crisp vector Discord silhouette icon centered at <paramref name="center"/>.
    /// </summary>
    public static void DrawDiscordIcon(ImDrawListPtr dl, Vector2 center, float scale, uint fgCol, uint eyeCol)
    {
        float hw = 5.4f * scale;
        float hh = 3.5f * scale;

        // Upper rounded visor body
        dl.AddRectFilled(
            center + new Vector2(-hw, -hh),
            center + new Vector2(hw, hh * 0.72f),
            fgCol,
            3.0f * scale);

        // Subtle left & right lower controller ears
        dl.AddCircleFilled(center + new Vector2(-hw * 0.64f, hh * 0.62f), 2.15f * scale, fgCol, 10);
        dl.AddCircleFilled(center + new Vector2( hw * 0.64f, hh * 0.62f), 2.15f * scale, fgCol, 10);

        // Smooth bridge across bottom cheeks
        dl.AddRectFilled(
            center + new Vector2(-hw * 0.62f, hh * 0.10f),
            center + new Vector2( hw * 0.62f, hh * 0.72f),
            fgCol,
            1.0f * scale);

        // Two crisp eyes punched out with surface color
        float eyeX = 2.05f * scale;
        float eyeY = -0.15f * scale;
        float eyeR = 1.18f * scale;
        dl.AddCircleFilled(center + new Vector2(-eyeX, eyeY), eyeR, eyeCol, 10);
        dl.AddCircleFilled(center + new Vector2( eyeX, eyeY), eyeR, eyeCol, 10);
    }

    /// <summary>
    /// Compact frosted Blurple pill (or solid Blurple CTA button) with vector Discord icon.
    /// Pass null/empty <paramref name="label"/> for icon-only compact pill mode.
    /// </summary>
    public static bool DrawDiscordPillButton(string id, string? label, float height, string tooltip, bool solid = false)
    {
        bool hasLabel = !string.IsNullOrEmpty(label);
        Vector2 txtSz = hasLabel ? ImGui.CalcTextSize(label!) : Vector2.Zero;
        float iconW = 13f;
        float padX = hasLabel ? 8f : 5.5f;
        float gap = hasLabel ? 5f : 0f;
        float w = hasLabel ? (padX * 2f + iconW + gap + txtSz.X) : MathF.Max(24f, height + 3f);
        Vector2 size = new(w, height);

        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool act = ImGui.IsItemActive();

        var dl = ImGui.GetWindowDrawList();
        bool light = IsLightTheme;
        float rounding = solid ? 5.5f : height * 0.5f;

        uint bgCol;
        uint bdCol;
        uint fgCol;
        uint eyeCol;

        if (solid)
        {
            Vector4 solidBg = act
                ? new Vector4(0.28f, 0.33f, 0.80f, 1.00f)
                : (hov ? new Vector4(0.41f, 0.46f, 0.98f, 1.00f) : new Vector4(0.345f, 0.396f, 0.949f, 0.98f));
            bgCol = ImGui.ColorConvertFloat4ToU32(solidBg);
            bdCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.55f, 0.62f, 1.00f, hov ? 0.85f : 0.45f));
            fgCol = ImGui.ColorConvertFloat4ToU32(Vector4.One);
            eyeCol = bgCol;
        }
        else
        {
            Vector4 blurple = light
                ? new Vector4(0.28f, 0.32f, 0.77f, 1.00f)
                : new Vector4(0.56f, 0.63f, 1.00f, 1.00f);
            float bgA = act ? 0.30f : (hov ? 0.24f : (light ? 0.14f : 0.18f));
            float bdA = act ? 0.90f : (hov ? 0.82f : (light ? 0.50f : 0.54f));
            bgCol = U32(0.345f, 0.396f, 0.949f, bgA);
            bdCol = U32(blurple.X, blurple.Y, blurple.Z, bdA);
            fgCol = ImGui.ColorConvertFloat4ToU32(blurple);
            var p = ActivePalette;
            eyeCol = U32(p.WinBg.X, p.WinBg.Y, p.WinBg.Z, 1.0f);
        }

        dl.AddRectFilled(origin, maxPos, bgCol, rounding);
        dl.AddRect(origin, maxPos, bdCol, rounding, ImDrawFlags.None, hov ? 1.25f : 1.0f);

        Vector2 iconCenter = hasLabel
            ? new Vector2(origin.X + padX + iconW * 0.5f, origin.Y + height * 0.5f)
            : origin + size * 0.5f;
        DrawDiscordIcon(dl, iconCenter, hasLabel ? 0.96f : 0.92f, fgCol, eyeCol);

        if (hasLabel)
        {
            dl.AddText(new Vector2(origin.X + padX + iconW + gap, origin.Y + (height - txtSz.Y) * 0.5f), fgCol, label!);
        }

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }

        return clicked;
    }

    /// <summary>
    /// Shared crisp tangential-arrowhead circular arrow icon (clockwise = Reload, counter-clockwise = Reset).
    /// </summary>
    public static void DrawCircularArrowIcon(ImDrawListPtr dl, Vector2 center, float radius, uint col, float thickness, bool clockwise, float spinRad = 0f)
    {
        float aStart, aEnd, tipAngle, dirSign;
        if (clockwise)
        {
            aStart   = -MathF.PI * 0.72f + spinRad;
            aEnd     =  MathF.PI * 0.85f + spinRad;
            tipAngle = aEnd;
            dirSign  = 1f;
        }
        else
        {
            aStart   = -MathF.PI * 0.72f + spinRad;
            aEnd     =  MathF.PI * 0.85f + spinRad;
            tipAngle = aStart;
            dirSign  = -1f;
        }

        dl.PathClear();
        dl.PathArcTo(center, radius, aStart, aEnd, 16);
        dl.PathStroke(col, ImDrawFlags.None, thickness);

        Vector2 radial  = new(MathF.Cos(tipAngle), MathF.Sin(tipAngle));
        Vector2 tangent = new(-radial.Y * dirSign, radial.X * dirSign);
        Vector2 tip     = center + radial * radius;
        float headLen   = MathF.Max(2.6f, radius * 0.62f);
        float headHalf  = MathF.Max(1.8f, radius * 0.42f);
        Vector2 p1      = tip - tangent * headLen + radial * headHalf;
        Vector2 p2      = tip - tangent * headLen - radial * headHalf;
        dl.AddTriangleFilled(tip + tangent * (headLen * 0.32f), p1, p2, col);
    }

    /// <summary>
    /// Shared crisp dual-arc Sync / Refresh icon (visually distinct from Reload &amp; Reset).
    /// </summary>
    public static void DrawSyncArrowsIcon(ImDrawListPtr dl, Vector2 center, float radius, uint col, float thickness)
    {
        float headLen  = MathF.Max(2.2f, radius * 0.50f);
        float headHalf = MathF.Max(1.5f, radius * 0.35f);

        // Top arc (clockwise from left to right)
        float t0 = -MathF.PI * 0.88f;
        float t1 = -MathF.PI * 0.14f;
        dl.PathClear();
        dl.PathArcTo(center, radius, t0, t1, 10);
        dl.PathStroke(col, ImDrawFlags.None, thickness);
        {
            Vector2 rad = new(MathF.Cos(t1), MathF.Sin(t1));
            Vector2 tan = new(-rad.Y, rad.X);
            Vector2 tip = center + rad * radius;
            dl.AddTriangleFilled(tip + tan * (headLen * 0.30f), tip - tan * headLen + rad * headHalf, tip - tan * headLen - rad * headHalf, col);
        }

        // Bottom arc (clockwise from right to left)
        float b0 = MathF.PI * 0.12f;
        float b1 = MathF.PI * 0.86f;
        dl.PathClear();
        dl.PathArcTo(center, radius, b0, b1, 10);
        dl.PathStroke(col, ImDrawFlags.None, thickness);
        {
            Vector2 rad = new(MathF.Cos(b1), MathF.Sin(b1));
            Vector2 tan = new(-rad.Y, rad.X);
            Vector2 tip = center + rad * radius;
            dl.AddTriangleFilled(tip + tan * (headLen * 0.30f), tip - tan * headLen + rad * headHalf, tip - tan * headLen - rad * headHalf, col);
        }
    }

    /// <summary>
    /// Compact frosted-glass vector reload pill button (for 1-click ReShade/GShade reload on the status bar).
    /// </summary>
    public static bool DrawReloadPillButton(string id, bool enabled, bool isReloading, string tooltip)
    {
        float h = MathF.Max(19f, ImGui.GetTextLineHeight() + 5f);
        Vector2 size = new(h + 4f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size) && enabled && !isReloading;
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive() && enabled && !isReloading;

        Vector4 accent = isReloading
            ? StatusAmber
            : (enabled ? AccentSettings : UiTextMuted);
        float bgAlpha = !enabled ? 0.08f : (held ? 0.30f : (hov ? 0.24f : 0.14f));
        float rimAlpha = !enabled ? 0.25f : (hov ? 0.78f : 0.45f);
        float iconAlpha = !enabled ? 0.45f : 0.96f;

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(accent.X, accent.Y, accent.Z, bgAlpha), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(accent.X, accent.Y, accent.Z, rimAlpha), h * 0.5f);

        Vector2 c = (origin + maxPos) * 0.5f;
        float r = h * 0.26f;
        float spin = isReloading ? (float)(ImGui.GetTime() * 6.0) : 0f;
        uint iconCol = U32(accent.X, accent.Y, accent.Z, iconAlpha);
        DrawCircularArrowIcon(dl, c, r, iconCol, 1.55f, clockwise: true, spinRad: spin);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }

        return clicked;
    }

    /// <summary>
    /// Compact frosted-glass amber pill with a smooth spinning indicator for active ReShade shader compilation.
    /// </summary>
    public static void DrawCompilingPill(string label, string tooltip)
    {
        float h = MathF.Max(19f, ImGui.GetTextLineHeight() + 5f);
        Vector2 txtSz = ImGui.CalcTextSize(label);
        float spinZoneW = 16f;
        Vector2 size = new(spinZoneW + txtSz.X + 14f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        ImGui.Dummy(size);
        bool hov = ImGui.IsItemHovered();

        Vector4 amber = StatusAmber;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(amber.X, amber.Y, amber.Z, IsLightTheme ? 0.16f : 0.20f), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(amber.X, amber.Y, amber.Z, 0.72f), h * 0.5f);

        Vector2 spinC = new(origin.X + 11f, (origin.Y + maxPos.Y) * 0.5f);
        float spinR = 4.4f;
        float spinA = (float)(ImGui.GetTime() * 6.5);
        uint col = U32(amber.X, amber.Y, amber.Z, 0.96f);

        dl.PathClear();
        dl.PathArcTo(spinC, spinR, spinA, spinA + MathF.PI * 1.35f, 12);
        dl.PathStroke(col, ImDrawFlags.None, 1.6f);

        dl.AddText(new Vector2(origin.X + spinZoneW + 4f, origin.Y + (h - txtSz.Y) * 0.5f), col, label);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }
    }

    /// <summary>
    /// Compact frosted-glass vector portrait-frame pill button for Vertical Previewer (Left-click toggles, Right-click opens popup).
    /// </summary>
    public static bool DrawVerticalPreviewPillButton(string id, bool active, string tooltip, out bool rightClicked)
    {
        float h = MathF.Max(19f, ImGui.GetTextLineHeight() + 5f);
        Vector2 size = new(h + 6f, h);
        Vector2 origin = ImGui.GetCursorScreenPos();
        Vector2 maxPos = origin + size;

        bool clicked = ImGui.InvisibleButton(id, size);
        bool hov = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();
        rightClicked = hov && ImGui.IsMouseClicked(ImGuiMouseButton.Right);

        Vector4 accent = active ? StatusGreen : (IsLightTheme ? UiTextSecondary : new Vector4(0.68f, 0.74f, 0.84f, 1f));
        float bgAlpha = held ? 0.30f : (hov ? 0.24f : (active ? 0.18f : 0.10f));
        float rimAlpha = hov ? 0.80f : (active ? 0.62f : 0.35f);

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, maxPos, U32(accent.X, accent.Y, accent.Z, bgAlpha), h * 0.5f);
        dl.AddRect(origin, maxPos, U32(accent.X, accent.Y, accent.Z, rimAlpha), h * 0.5f);

        // Crisp 9:16 portrait frame icon with subtle rule-of-thirds cross
        Vector2 c = (origin + maxPos) * 0.5f;
        float fw = h * 0.36f;
        float fh = h * 0.58f;
        Vector2 fMin = new(c.X - fw * 0.5f, c.Y - fh * 0.5f);
        Vector2 fMax = new(c.X + fw * 0.5f, c.Y + fh * 0.5f);
        uint col = U32(accent.X, accent.Y, accent.Z, active ? 1f : 0.80f);
        dl.AddRect(fMin, fMax, col, 1.5f, ImDrawFlags.None, 1.35f);
        if (active)
            dl.AddRectFilled(fMin + new Vector2(1.5f, 1.5f), fMax - new Vector2(1.5f, 1.5f), U32(accent.X, accent.Y, accent.Z, 0.25f), 0.5f);

        if (hov && !string.IsNullOrEmpty(tooltip))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(tooltip);
            ImGui.EndTooltip();
        }

        return clicked;
    }

    private static uint U32(float r, float g, float b, float a) =>
        ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, a));
}
