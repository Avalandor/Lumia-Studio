#pragma once

#include <cstdint>

// Single source of truth for Lumia Studio Bridge version
// Synced with Directory.Build.props (<LumiaVersion>) and LumiaStudio/LumiaStudio.json (AssemblyVersion)
#define LUMIA_VERSION_MAJOR 1
#define LUMIA_VERSION_MINOR 2
#define LUMIA_VERSION_PATCH 0
#define LUMIA_VERSION_STR   "1.2.0"

static constexpr uint32_t HS_BRIDGE_VERSION =
    static_cast<uint32_t>(LUMIA_VERSION_MAJOR * 10000 + LUMIA_VERSION_MINOR * 100 + LUMIA_VERSION_PATCH);
