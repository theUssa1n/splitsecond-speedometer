// ---------------------------------------------------------
// DEV PANEL (SPEEDO_DEV builds only)
//
// In-game position tuner for the speed readout. Everything here runs on the
// render thread (EndScene / Present), so no locking is needed.
// ---------------------------------------------------------
#pragma once

#include <d3d9.h>

namespace DevPanel {
    // Same order as kSectionNames in hud_speed.cpp.
    constexpr int kSectionCount = 6;

    // Creates the Present / Reset hooks. Call before MH_EnableHook(MH_ALL_HOOKS).
    void InstallHooks(void** deviceVtable);

    // Once per EndScene: hotkeys, and drawing when Present is never called.
    void OnEndScene(IDirect3DDevice9* device);

    // Values read from the .params file, used as the starting point for sections
    // that have no saved value in speedo_dev.ini yet.
    void Seed(int section, bool fromParams, bool enable, float x, float y);

    // Reports what the mod currently sees.
    void SetStatus(int detectedSection, int elementCount);

    // Picks the section and position to apply. Returns false to hide the readout.
    bool Resolve(int detectedSection, int* section, float* x, float* y);

    // True while the fixed "288" test value should replace the real speed.
    bool UseTestValue();
}
