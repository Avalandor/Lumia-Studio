#pragma once

#include <cstdint>

// Single source of truth for Lumia Studio Bridge version
// Synced with Directory.Build.props (<LumiaVersion>) and LumiaStudio/LumiaStudio.json (AssemblyVersion)
#define LUMIA_VERSION_MAJOR 1
#define LUMIA_VERSION_MINOR 3
#define LUMIA_VERSION_PATCH 6
#define LUMIA_VERSION_STR   "1.3.6"

static constexpr uint32_t HS_BRIDGE_VERSION =
    static_cast<uint32_t>(LUMIA_VERSION_MAJOR * 10000 + LUMIA_VERSION_MINOR * 100 + LUMIA_VERSION_PATCH);
