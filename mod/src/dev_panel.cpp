// ---------------------------------------------------------
// DEV PANEL (SPEEDO_DEV builds only)
// ---------------------------------------------------------
#ifdef SPEEDO_DEV

#include "dev_panel.h"

#include <windows.h>

#include <fstream>
#include <locale>
#include <sstream>
#include <string>

#include "d3d9_hook.h"
#include "hud_speed.h"
#include "imgui/imgui.h"
#include "imgui/backends/imgui_impl_dx9.h"
#include "minhook/MinHook.h"

namespace {

const char* const kNames[DevPanel::kSectionCount] = {
    "Chase", "Bonnet", "Bumper", "TruckChase",
    "Splitscreen Horizontal", "Splitscreen Vertical"
};

struct Entry {
    bool  enable;
    float x, y;
};

// Built-in starting values (same as Rules.cs in the setup tool; tuned in-game).
// Order: Chase, Bonnet, Bumper, TruckChase, Splitscreen Horizontal, Splitscreen Vertical.
const Entry kDefaults[DevPanel::kSectionCount] = {
    { true,  0.060f, 0.225f }, { true, -0.250f, 0.765f }, { true, -0.250f, 0.765f },
    { true,  0.060f, 0.225f }, { true, -0.200f, 0.920f }, { true,  0.050f, 0.680f },
};

enum class Source { Default, Params, User };

Entry  g_entry[DevPanel::kSectionCount];
Source g_source[DevPanel::kSectionCount];
bool   g_loaded = false;

bool  g_visible = true;
bool  g_testValue = false;
int   g_lock = -1;          // -1 = follow the detected camera
int   g_detected = -1;
int   g_lastDetected = -1;  // last conclusive detection
int   g_elements = 0;
int   g_stepIndex = 1;
const float kSteps[3] = { 0.001f, 0.005f, 0.025f };

bool  g_dirty = false;
DWORD g_dirtyTick = 0;
DWORD g_exportTick = 0;

// ---------------------------------------------------------
// FILES
// ---------------------------------------------------------
std::string ModuleDir() {
    char path[MAX_PATH];
    HMODULE self = nullptr;
    if (GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
                           GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                           reinterpret_cast<LPCSTR>(&ModuleDir), &self) &&
        GetModuleFileNameA(self, path, MAX_PATH)) {
        const std::string p(path);
        return p.substr(0, p.find_last_of("\\/") + 1);
    }
    return std::string();
}

// File format, one line per section:  Name=enable x y
void Load() {
    if (g_loaded) return;
    g_loaded = true;
    for (int i = 0; i < DevPanel::kSectionCount; ++i) {
        g_entry[i] = kDefaults[i];
        g_source[i] = Source::Default;
    }
    std::ifstream file((ModuleDir() + "speedo_dev.ini").c_str());
    std::string line;
    while (std::getline(file, line)) {
        const size_t eq = line.find('=');
        if (eq == std::string::npos) continue;
        for (int i = 0; i < DevPanel::kSectionCount; ++i) {
            if (line.substr(0, eq) != kNames[i]) continue;
            std::istringstream in(line.substr(eq + 1));
            in.imbue(std::locale::classic());
            int enable = 1;
            float x = 0.0f, y = 0.0f;
            if (in >> enable >> x >> y) {
                g_entry[i] = { enable != 0, x, y };
                g_source[i] = Source::User;
            }
        }
    }
}

std::string Num(float v) {
    std::ostringstream out;
    out.imbue(std::locale::classic());
    out.setf(std::ios::fixed);
    out.precision(3);
    out << v;
    return out.str();
}

void Save() {
    std::ofstream file((ModuleDir() + "speedo_dev.ini").c_str(), std::ios::trunc);
    for (int i = 0; i < DevPanel::kSectionCount; ++i)
        if (g_source[i] == Source::User)
            file << kNames[i] << '=' << (g_entry[i].enable ? 1 : 0) << ' '
                 << Num(g_entry[i].x) << ' ' << Num(g_entry[i].y) << '\n';
    g_dirty = false;
}

void Export() {
    Save();
    std::ofstream file((ModuleDir() + "speedo_export.txt").c_str(), std::ios::trunc);
    if (!file.is_open()) return;
    const ImVec2 size = ImGui::GetCurrentContext() ? ImGui::GetIO().DisplaySize : ImVec2(0, 0);
    file << "// resolution: " << static_cast<int>(size.x) << 'x' << static_cast<int>(size.y) << '\n';
    for (int i = 0; i < DevPanel::kSectionCount; ++i) {
        const char* state = g_source[i] == Source::User ? "tuned" : "NOT TUNED";
        file << "{ \"" << kNames[i] << "\", \"" << Num(g_entry[i].x) << "\", \""
             << Num(g_entry[i].y) << "\" },  // enable=" << (g_entry[i].enable ? 1 : 0)
             << ", " << state << '\n';
    }
    g_exportTick = GetTickCount();
}

// ---------------------------------------------------------
// EDITING
// ---------------------------------------------------------
int EditSection() {
    return g_lock >= 0 ? g_lock : g_lastDetected;
}

void Touch(int section) {
    g_source[section] = Source::User;
    g_dirty = true;
    g_dirtyTick = GetTickCount();
}

void Nudge(float dx, float dy) {
    const int s = EditSection();
    if (s < 0) return;
    g_entry[s].x += dx * kSteps[g_stepIndex];
    g_entry[s].y += dy * kSteps[g_stepIndex];
    Touch(s);
}

void ToggleEnable() {
    const int s = EditSection();
    if (s < 0) return;
    g_entry[s].enable = !g_entry[s].enable;
    Touch(s);
}

void CycleTarget(int dir) {
    const int from = EditSection();
    g_lock = from < 0 ? 0
                      : (from + dir + DevPanel::kSectionCount) % DevPanel::kSectionCount;
}

// ---------------------------------------------------------
// HOTKEYS (polled, the game's input is never intercepted)
// ---------------------------------------------------------
bool GameHasFocus() {
    DWORD pid = 0;
    const HWND foreground = GetForegroundWindow();
    if (foreground) GetWindowThreadProcessId(foreground, &pid);
    return pid == GetCurrentProcessId();
}

struct Key {
    DWORD next = 0;
    bool  down = false;

    // True on the press, then repeatedly while held when `repeat` is set.
    bool Fire(bool held, bool repeat) {
        const DWORD now = GetTickCount();
        if (!held) { down = false; return false; }
        if (!down) { down = true; next = now + 300; return true; }
        if (repeat && static_cast<LONG>(now - next) >= 0) { next = now + 40; return true; }
        return false;
    }
};

bool Held(int vk) {
    return (GetAsyncKeyState(vk) & 0x8000) != 0;
}

void PollHotkeys() {
    static Key left, right, up, down, step, prev, next, follow, enable, test, show, save;
    const bool focus = GameHasFocus();
    const bool ctrl = focus && Held(VK_CONTROL);

    if (show.Fire(focus && Held(VK_F9), false)) {
        g_visible = !g_visible;
        if (g_visible) ClipCursor(nullptr);  // release any clip the game applied
    }
    if (save.Fire(focus && Held(VK_F8), false)) Export();

    if (left.Fire(focus && (Held(VK_NUMPAD4) || (ctrl && Held(VK_LEFT))), true))   Nudge(-1, 0);
    if (right.Fire(focus && (Held(VK_NUMPAD6) || (ctrl && Held(VK_RIGHT))), true)) Nudge(1, 0);
    if (up.Fire(focus && (Held(VK_NUMPAD8) || (ctrl && Held(VK_UP))), true))       Nudge(0, -1);
    if (down.Fire(focus && (Held(VK_NUMPAD2) || (ctrl && Held(VK_DOWN))), true))   Nudge(0, 1);
    if (step.Fire(focus && Held(VK_NUMPAD5), false))    g_stepIndex = (g_stepIndex + 1) % 3;
    if (prev.Fire(focus && Held(VK_NUMPAD7), false))    CycleTarget(-1);
    if (next.Fire(focus && Held(VK_NUMPAD9), false))    CycleTarget(1);
    if (follow.Fire(focus && Held(VK_NUMPAD1), false))  g_lock = -1;
    if (enable.Fire(focus && Held(VK_NUMPAD3), false))  ToggleEnable();
    if (test.Fire(focus && Held(VK_DECIMAL), false))    g_testValue = !g_testValue;

    if (g_dirty && GetTickCount() - g_dirtyTick > 700) Save();
}

// ---------------------------------------------------------
// PANEL
// ---------------------------------------------------------
void DrawWindow() {
    ImGui::SetNextWindowPos(ImVec2(20, 20), ImGuiCond_FirstUseEver);
    ImGui::Begin("Speedo DEV", nullptr, ImGuiWindowFlags_AlwaysAutoResize);

    ImGui::Text("Detected camera: %s", g_detected >= 0 ? kNames[g_detected] : "(not conclusive)");
    ImGui::Text("HUD elements found: %d", g_elements);

    const int s = EditSection();
    const char* preview = g_lock >= 0 ? kNames[g_lock] : "Auto (follow camera)";
    ImGui::SetNextItemWidth(ImGui::GetFontSize() * 14);
    if (ImGui::BeginCombo("Edit target", preview)) {
        if (ImGui::Selectable("Auto (follow camera)", g_lock < 0)) g_lock = -1;
        for (int i = 0; i < DevPanel::kSectionCount; ++i)
            if (ImGui::Selectable(kNames[i], g_lock == i)) g_lock = i;
        ImGui::EndCombo();
    }
    ImGui::Separator();

    if (s < 0) {
        ImGui::TextUnformatted("No camera detected yet: choose an edit target.");
    } else {
        Entry& e = g_entry[s];
        ImGui::Text("Editing: %s%s", kNames[s], g_lock >= 0 ? "  [LOCKED]" : "");
        bool changed = ImGui::Checkbox("Visible", &e.enable);
        ImGui::SetNextItemWidth(ImGui::GetFontSize() * 14);
        changed |= ImGui::DragFloat("X", &e.x, 0.002f, -4.0f, 4.0f, "%.3f");
        ImGui::SetNextItemWidth(ImGui::GetFontSize() * 14);
        changed |= ImGui::DragFloat("Y", &e.y, 0.002f, -4.0f, 4.0f, "%.3f");
        ImGui::Text("Movie units: x=%.1f  y=%.1f", -256.0f + e.x * 512.0f, -128.0f + e.y * 256.0f);
        if (changed) Touch(s);
        if (ImGui::Button("Reset to default")) {
            e = kDefaults[s];
            Touch(s);
        }
    }

    ImGui::Text("Key step: %.3f", static_cast<double>(kSteps[g_stepIndex]));
    ImGui::Checkbox("Test value (288)", &g_testValue);
    if (ImGui::Button("Export (F8)")) Export();
    if (g_exportTick && GetTickCount() - g_exportTick < 3000) {
        ImGui::SameLine();
        ImGui::TextUnformatted("saved speedo_export.txt");
    }

    ImGui::Separator();
    ImGui::TextUnformatted("Num 4/6/8/2 or Ctrl+arrows: move   Num 5: step\n"
                           "Num 7/9: target   Num 1: auto   Num 3: visible\n"
                           "Num .: test value   F9: panel   F8: export");
    ImGui::End();
}

// ---------------------------------------------------------
// RENDERING
// ---------------------------------------------------------
bool g_imguiReady = false;
bool g_presentSeen = false;
HWND g_window = nullptr;

void UpdateIo(float width, float height) {
    ImGuiIO& io = ImGui::GetIO();
    io.DisplaySize = ImVec2(width, height);

    static LARGE_INTEGER frequency = {}, last = {};
    LARGE_INTEGER now;
    if (!frequency.QuadPart) QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&now);
    float delta = last.QuadPart
        ? static_cast<float>(now.QuadPart - last.QuadPart) / static_cast<float>(frequency.QuadPart)
        : 1.0f / 60.0f;
    last = now;
    io.DeltaTime = delta > 0.0f ? delta : 1.0f / 60.0f;

    // The mouse is polled. If the game holds it exclusively the cursor will not
    // move, and the hotkeys do the whole job.
    POINT cursor;
    RECT client;
    if (GameHasFocus() && g_window && GetCursorPos(&cursor) && ScreenToClient(g_window, &cursor) &&
        GetClientRect(g_window, &client) && client.right > 0 && client.bottom > 0) {
        io.AddMousePosEvent(cursor.x * width / client.right, cursor.y * height / client.bottom);
        io.AddMouseButtonEvent(0, Held(VK_LBUTTON));
    }
}

void Render(IDirect3DDevice9* device) {
    if (!g_visible) return;

    IDirect3DSurface9* back = nullptr;
    if (FAILED(device->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back)) || !back) return;
    D3DSURFACE_DESC desc;
    back->GetDesc(&desc);

    if (!g_imguiReady) {
        D3DDEVICE_CREATION_PARAMETERS params = {};
        device->GetCreationParameters(&params);
        g_window = params.hFocusWindow;

        ImGui::CreateContext();
        ImGuiIO& io = ImGui::GetIO();
        io.IniFilename = nullptr;
        io.MouseDrawCursor = true;
        const float scale = desc.Height > 900 ? desc.Height / 900.0f : 1.0f;
        ImGui::GetStyle().ScaleAllSizes(scale);
        ImGui::GetStyle().FontScaleMain = scale;
        ImGui_ImplDX9_Init(device);
        g_imguiReady = true;
    }

    // Draw on the back buffer and restore the game's targets afterwards.
    IDirect3DSurface9* oldTarget = nullptr;
    IDirect3DSurface9* oldDepth = nullptr;
    device->GetRenderTarget(0, &oldTarget);
    device->GetDepthStencilSurface(&oldDepth);
    device->SetRenderTarget(0, back);
    device->SetDepthStencilSurface(nullptr);

    ImGui_ImplDX9_NewFrame();
    UpdateIo(static_cast<float>(desc.Width), static_cast<float>(desc.Height));
    ImGui::NewFrame();
    DrawWindow();
    ImGui::EndFrame();
    ImGui::Render();
    ImGui_ImplDX9_RenderDrawData(ImGui::GetDrawData());

    if (oldTarget) { device->SetRenderTarget(0, oldTarget); oldTarget->Release(); }
    device->SetDepthStencilSurface(oldDepth);
    if (oldDepth) oldDepth->Release();
    back->Release();
}

// ---------------------------------------------------------
// HOOKS
// ---------------------------------------------------------
typedef HRESULT(APIENTRY* tPresent)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
typedef HRESULT(APIENTRY* tReset)(IDirect3DDevice9*, D3DPRESENT_PARAMETERS*);
tPresent oPresent = nullptr;
tReset oReset = nullptr;

HRESULT APIENTRY hkPresent(IDirect3DDevice9* device, const RECT* src, const RECT* dst,
                           HWND window, const RGNDATA* dirty) {
    g_presentSeen = true;
    if (SUCCEEDED(device->BeginScene())) {
        Render(device);
        D3D9Hook::oEndScene(device);  // the original, so our EndScene work is not repeated
    }
    return oPresent(device, src, dst, window, dirty);
}

// The game re-centres the system cursor every frame, which would snap the
// panel's mouse back to the middle of the screen. While the panel is visible
// those calls are swallowed, so the cursor stays where the user puts it.
typedef BOOL(WINAPI* tSetCursorPos)(int, int);
typedef BOOL(WINAPI* tClipCursor)(const RECT*);
tSetCursorPos oSetCursorPos = nullptr;
tClipCursor oClipCursor = nullptr;

BOOL WINAPI hkSetCursorPos(int x, int y) {
    if (g_visible) return TRUE;
    return oSetCursorPos(x, y);
}

BOOL WINAPI hkClipCursor(const RECT* rect) {
    if (g_visible) return oClipCursor(nullptr);
    return oClipCursor(rect);
}

HRESULT APIENTRY hkReset(IDirect3DDevice9* device, D3DPRESENT_PARAMETERS* params) {
    if (g_imguiReady) ImGui_ImplDX9_InvalidateDeviceObjects();
    return oReset(device, params);
}

}  // namespace

// ---------------------------------------------------------
// PUBLIC API
// ---------------------------------------------------------
void DevPanel::InstallHooks(void** vtable) {
    Load();
    if (HMODULE user32 = GetModuleHandleA("user32.dll")) {
        void* setPos = reinterpret_cast<void*>(GetProcAddress(user32, "SetCursorPos"));
        void* clip = reinterpret_cast<void*>(GetProcAddress(user32, "ClipCursor"));
        if (setPos && MH_CreateHook(setPos, reinterpret_cast<void*>(&hkSetCursorPos),
                                    reinterpret_cast<void**>(&oSetCursorPos)) != MH_OK)
            HudSpeed::Log("dev: could not hook SetCursorPos");
        if (clip && MH_CreateHook(clip, reinterpret_cast<void*>(&hkClipCursor),
                                  reinterpret_cast<void**>(&oClipCursor)) != MH_OK)
            HudSpeed::Log("dev: could not hook ClipCursor");
    }
    if (MH_CreateHook(vtable[16], reinterpret_cast<void*>(&hkReset),
                      reinterpret_cast<void**>(&oReset)) != MH_OK) {
        HudSpeed::Log("dev: could not hook Reset, panel disabled");
        g_visible = false;
        return;
    }
    if (MH_CreateHook(vtable[17], reinterpret_cast<void*>(&hkPresent),
                      reinterpret_cast<void**>(&oPresent)) != MH_OK)
        HudSpeed::Log("dev: could not hook Present, drawing from EndScene");
}

void DevPanel::OnEndScene(IDirect3DDevice9* device) {
    Load();
    PollHotkeys();

    // Fallback for a game that presents through the swap chain.
    static int scenes = 0;
    if (g_presentSeen) return;
    if (scenes < 300) { ++scenes; return; }

    IDirect3DSurface9* back = nullptr;
    IDirect3DSurface9* target = nullptr;
    device->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back);
    device->GetRenderTarget(0, &target);
    const bool onBackBuffer = back && back == target;
    if (back) back->Release();
    if (target) target->Release();
    if (onBackBuffer) Render(device);
}

void DevPanel::Seed(int section, bool fromParams, bool enable, float x, float y) {
    Load();
    if (section < 0 || section >= kSectionCount) return;
    if (!fromParams || g_source[section] == Source::User) return;
    g_entry[section] = { enable, x, y };
    g_source[section] = Source::Params;
}

void DevPanel::SetStatus(int detectedSection, int elementCount) {
    g_detected = detectedSection;
    if (detectedSection >= 0) g_lastDetected = detectedSection;
    g_elements = elementCount;
}

bool DevPanel::Resolve(int detectedSection, int* section, float* x, float* y) {
    Load();
    const int s = g_lock >= 0 ? g_lock : detectedSection;
    if (s < 0 || s >= kSectionCount || !g_entry[s].enable) return false;
    *section = s;
    *x = g_entry[s].x;
    *y = g_entry[s].y;
    return true;
}

bool DevPanel::UseTestValue() {
    return g_testValue;
}

#endif  // SPEEDO_DEV
