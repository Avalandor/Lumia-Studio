<p align="left">
  <img src="images/icon.png" alt="Lumia Studio Logo" width="96" height="96">
</p>

# Lumia Studio (`v1.2.0`)

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![Dalamud API 15](https://img.shields.io/badge/Dalamud-API%2015-brightgreen.svg)](#dalamud-custom-repository)
[![ReShade 6.0+](https://img.shields.io/badge/ReShade-6.0%2B%20Add--on%20Support-orange.svg)](#dalamud-custom-repository)
[![Discord](https://img.shields.io/badge/Discord-Join%20Community-5865F2.svg?logo=discord&logoColor=white)](https://discord.gg/KH385eGWm4)

**Lumia Studio** is a **100% free, original, zero-dependency** all-in-one virtual photography studio for **Final Fantasy XIV** (GPose & Gameplay). It combines a unified Dalamud plugin (`/lumia`), an auto-loaded native ReShade 6 add-on bridge (`LumiaStudioBridge.addon64`), and **8 core studio shaders** — built to complement **Ktisis** & **Brio** with Native Pre-UI rendering, surface-aware PBR lighting, depth-aware Stage Backdrops & 3D Particles, GPose Stacked Optical DoF, True Pre-Tonemap HDR color grading, 4K/8K hotsampling support, and a Live 90° Vertical Previewer with lossless Auto-Rotate & Auto-Crop.

Every module includes an independent **ON/OFF** toggle and **GPose-Only** guard with **0% GPU overhead** when inactive.

---

## Feature Summary

* **Zero-Step Native Bridge, Pre-UI & Guided Setup:** Automatically loads the bundled `LumiaStudioBridge.addon64` (`v1.2.0`) straight from the plugin folder with **Native Pre-UI Rendering** (shaders render cleanly underneath FFXIV menus & HUD), **True PBR Studio Lighting** (Smith GGX, energy conservation, Disney diffuse & G-Buffer skin/fabric/metal split), **True Pre-Tonemap HDR**, **4K/8K Hotsampling Scaling** with live resolution badge, **GShade safety** (never writes to managed `gshade-shaders`), and **1-Click Smart Fast Reload**.
* **Studio Lighting, Live-FOV SSGI & Volumetric GodRays (`/llight`):**
  * Up to **20 world-space studio lights** — Softbox, Spotlight (with Gobos), Point, Sun, **Tube**, **Ring**, **3D Curved Spline** *(Arch / S-Curve / Halo Loop)*, **Plane Light**, **IES Photometric** *(real `.ies` LM-63 import + 6 built-in profiles)*, **3D Spiral** *(Single Helix / Double DNA / Tapered Vortex / Spindle Coil / Flat Portal)*, and **Sphere Light (3D Neon Orb)** *(Solid Neon / Hollow Rim Plasma / Soft Frosted Moon)* — with optional depth-occluded **Visible 3D Neon** and **8 Dynamic Soft Shadow Slots**.
  * 3D viewport badge selection (`1–20`), **3D Rotation Trackball (X/Y/Z)**, **ImGuizmo** (`Move / Rotate / Scale`), `Shift+Click` group select, `Alt+Drag` instant duplicate, 40-step Undo/Redo, Darkroom backdrop dimming, Skin SSS, and 6 Quick Rigs.
  * **Live-FOV & Motion-Aware SSGI/AO** (`Lumia_SSGI_Studio.fx`) with real-time FFXIV camera FOV sync, 3D camera-motion anti-ghosting, Auto Quality (GPose Ultra / Gameplay Fast), 4K/8K-consistent denoising, and Darkroom sky-bounce dimming.
  * **Volumetric GodRays & Depth-Aware Atmospheric Mist** (`Lumia_GodRays.fx`): 4 intuitive source modes — **Directional Angle** *(Compass Dial for parallel shafts)*, **Screen Source** *(2D Pad + Viewport Drag)*, **3D World Gizmo**, and **Link Studio Light** — plus depth-aware morning fog, golden haze, and gothic mist with sky protection and Mie sun scatter.
* **Camera Science, Stacked Optical DoF & True HDR Color Grading (`/lcolor` / `/lgrade`):**
  * **GPose Stacked Optical DoF, Swirly Vintage Bokeh & Portrait Auto-Blur** (`Lumia_OpticsDOF.fx`): Cinema-grade multi-frame physical bokeh with **zero hair halos**, **Swirly Vintage Bokeh** *(Helios 44-2 / Petzval / Trioplan Soap-Bubble)*, luminous HDR night bokeh, **Portrait Auto-Blur** with fine hair-edge protection, **Auto-Stack on 4K/8K Upscale**, and **True 3D Head-Bone Eye-AF** (`j_kao`) across all races, emotes, and Ktisis/Brio poses.
  * **68 Built-in Starter Looks:** **35 Color Grade Looks** *(Dreamy, Natural, Gothic + 20 curated 4-Season Spring/Summer/Autumn/Winter looks)* plus **33 Camera ISP Profiles & Signature Looks** across 7 iconic brands *(Hasselblad, Leica, Sony, Fujifilm, Canon, Nikon, Kodak 35mm)*.
  * **32-Bit HDR Color Studio & Cinema Optics** (`Lumia_ColorStudio.fx`): **2-Pass Black Pro-Mist Diffusion**, **Anamorphic Streak** *(Cinema Blue / Warm Gold / Neutral)*, **Procedural Analog Light Leaks** *(Edge Burn / Golden Corner / Crystal Prism)*, True HDR Highlight Recovery & Optical Halation, Live HDR Inspector, Bradford LMS White Balance, Exposure EV, Pivot Contrast, Tone Zones, Half-Res Bilateral Clarity, 2D Lift/Gamma/Gain Color Wheels, Skin-Safe Oklab Vibrance/Saturation, 6-Band Selective HSL, Monotone PCHIP Spline Curves, Filmic Tonemappers *(AgX / ACES / Neutral / Soft Print)*, A/B Compare, and 4-mode Split-Screen Wipe.
* **Stage & Framing (Backdrops, 3D Particles, Overlays, Stickers & Vertical):**
  * **Stage Depth Backdrop** (`Lumia_StageDepth.fx`): Replace or blend depth-keyed studio backdrops behind your subject with 10 bundled studio backdrops, custom PNG/JPG import, camera roll auto-rotation, **Optical Circular Bokeh**, **Edge Light Wrap**, soft feathering, and vignette.
  * **3D Depth-Occluded Particles** (`Lumia_Particles.fx`): Add depth-occluded sakura petals, feathers, maple leaves, snowflakes, butterflies, or bokeh hearts with 6 bundled PNG sprites, DoF-synced foreground/background bokeh, and freeze-time control.
  * **Camera & Social Overlays (12 Styles) + Auto-ISO:** 6 authentic camera HUD styles *(Mirrorless, Rangefinder, Cinema, Retro 35mm, iPhone, Android Pro)* with Photo / REC / LIVE modes and camera-matched typography, 4 **Social Live Broadcast** overlays *(Instagram Live, TikTok Live, YouTube Live, Twitch — with Viewer/Creator PoV, custom circular avatars & up to 10 editable chats)*, and 2 **Social Feed** overlays *(Instagram Reels & TikTok FYP)* with lossless screenshot burn-in.
  * **Standalone Multi-Layer Stickers:** Stack multiple transparent PNG layers independently above or below the overlay with 16 bundled presets (camera AF boxes, Polaroid & Art Deco frames, magazine headers, sparkles, sakura, badges, and watermarks), full position/scale/rotation/opacity controls, and lossless screenshot burn-in.
* **Unified Hub, Preset Groups, Vertical Previewer & Lossless Auto-Crop (`/lumia`):**
  * Glass / Soft Accent UI with quick vector toggles, **Custom Colored Preset Groups & Preset Profile Viewer** across Lighting, Color, and **Full-Scene Presets** *(with Discord `LUMIA1` share codes)*, built-in **User Guide & Patch Notes**, and **Live 90° Rotated Vertical Previewer** (`Lumia_VerticalPreview.fx`) with **Lossless Auto-Rotate & Pixel-Exact Auto-Crop** (`9:16`, `4:5`, `1:1`, etc., automatically saved to a non-destructive `Cropped\` folder and always hidden in screenshots).

---

## Dalamud Custom Repository

### Requirements
* **ReShade 6.0+** installed with **Full Add-on Support** enabled *(GShade without ReShade 6 add-on API is not supported)*.
* **FFXIV / Dalamud** (API 15).

### 1-Click Installation
1. In FFXIV, open **Dalamud Settings (`/xlsettings`) → Experimental → Custom Plugin Repositories**.
2. Add this repository URL and click **Save**:
   ```text
   https://raw.githubusercontent.com/Avalandor/Lumia-Studio/main/pluginmaster.json
   ```
3. Open **Plugin Installer (`/xlplugins`)**, search for **Lumia Studio**, and click **Install**.
4. Type **`/lumia`** in-game, open **Settings (Gear icon) → Guided Shader Setup**, verify the destination (`GShade Custom Shaders\Shaders` or `reshade-shaders\Shaders` — never `gshade-shaders`), click **Install / Update Core Shaders** and **Install / Update Master Preset** (`LumiaStudio_Master.ini`), then click **Reload ReShade**.
5. Verify your Depth Buffer is configured in the ReShade **Add-ons → Depth** tab.

---

## Core Shader Suite (8 Bundled Shaders)
Located in [`Shaders/`](Shaders/):
* `Lumia_SSGI_Studio.fx` — Live-FOV & Motion-Aware SSGI/AO
* `Lumia_StudioLight.fx` — 20 World-Space PBR Studio Lights, Visible 3D Neon & IES Photometric
* `Lumia_GodRays.fx` — 3D-Tracked Volumetric GodRays
* `Lumia_StageDepth.fx` — Depth-Keyed Virtual Studio Backdrops *(10 Bundled Backdrops + Custom PNG/JPG)*
* `Lumia_Particles.fx` — Depth-Occluded 3D Studio Particles *(6 Bundled PNG Sprites + DoF Sync)*
* `Lumia_OpticsDOF.fx` — GPose Stacked Optical DoF, Portrait Auto-Blur & 3D Eye-AF
* `Lumia_ColorStudio.fx` — 33 Camera ISP Profiles, 6-Mip HDR Bloom, Spectral CA & 32-Bit True HDR Color Grading
* `Lumia_VerticalPreview.fx` — Live 90° Upright Vertical Previewer *(Hidden In Screenshots)*

---

## Recommended ReShade Pipeline Order

```text
Lumia_SSGI_Studio       (Live-FOV SSGI & AO)
 -> Lumia_StudioLight   (20 World-Space PBR Lights, Neon & IES)
 -> Lumia_GodRays       (Volumetric GodRays)
 -> Lumia_StageDepth    (Depth-Keyed Studio Backdrops)
 -> Lumia_Particles     (Depth-Occluded 3D Particles)
 -> Lumia_OpticsDOF     (Stacked Optical DoF & 3D Head-Bone Eye-AF)
 -> Lumia_ColorStudio   (33 Camera ISP & 32-Bit True HDR Grading)
 -> Lumia_VerticalPreview (Optional Live 90° Upright Previewer — Hidden In Screenshots)
```
*(Native Pre-UI renders all effects cleanly underneath FFXIV's menus and HUD automatically.)*

> **Tip — Enhancing Your GPose Further (Mix & Match Friendly):** Lumia Studio's unified `LumiaStudio_Master.ini` preset intentionally includes only the 8 core shaders so you can build unlimited Gameplay & GPose looks inside `/lumia` without ever swapping `.ini` files. Feel free to combine Lumia Studio with your favorite third-party ReShade shaders:
> * **Bloom / Soft Glow / Halation:** Place *after* `Lumia_OpticsDOF` and *before* `Lumia_ColorStudio`.
> * **Anti-Aliasing (SMAA / FXAA / TAA), Sharpening (CAS / LumaSharpen), or Film Grain:** Place *after* `Lumia_ColorStudio` and *before* `Lumia_VerticalPreview`.

---

## Building & Verifying From Source
* **Bridge (`Bridge/`):** Requires Visual Studio Build Tools (MSVC x64, C++17). Run `Bridge\build_bridge.bat` → outputs `Bridge\out\LumiaStudioBridge.addon64` *(static CRT `/MT`, `/W4`, `/guard:cf`)*.
* **Dalamud Plugin (`LumiaStudio/`):** Requires .NET 10 SDK. Place your local Dalamud assemblies into `LumiaStudio\lib\` (see `lib\README.txt`) and build `LumiaStudio\LumiaStudio.csproj`. The project automatically bundles `Bridge\out\LumiaStudioBridge.addon64`, the 8 core `.fx` shaders, bundled Stage Backdrops & Particle Sprites, and the official `LumiaStudio_Master.ini` preset.
* **Automated Verification (`Tools/` & `Tests/`):** Run `.\Tools\verify_all.ps1` to execute all 4 verification stages in one command (Shader FXC/bundle/version checks via `Tools\verify_shaders.ps1`, C++ Bridge build, zero-Dalamud .NET 10 unit & 20-struct ABI tests in `Tests\LumiaStudio.Tests\`, and Release plugin build).

---

## License & Credits
* Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [`LICENSE`](LICENSE).
* ReShade Add-on API headers in `Bridge/third_party/reshade/include/` are licensed under BSD-3-Clause by Patrick Mours (`crosire`).
