#include <windows.h>
#include <chrono>
#include <filesystem>
#include <string>
#include <stdexcept>
#include <memory>
#include <nethost.h>
#include <hostfxr.h>
#include <coreclr_delegates.h>
#include "imgui/imgui.h"
#include "plugin_sdk/PluginSDK.h"
#include "Markers.h"

using namespace PluginSDK;
using Fn = int64_t (*)(const Context*,int,int64_t,int64_t,float*,const char*);
using Dispatch = intptr_t (*)(intptr_t,int,Fn,const Context*,const wchar_t*);

static Dispatch load(const std::filesystem::path& dir) {
    auto assembly = dir / L"Conquerors.Managed.dll";
    auto config = dir / L"Conquerors.Managed.runtimeconfig.json";
    wchar_t path[32768];
    size_t length = std::size(path);
    get_hostfxr_parameters args{sizeof(args), assembly.c_str(), nullptr};
    static HMODULE net = LoadLibraryW((dir / L"nethost.dll").c_str());
    auto resolve = net ? reinterpret_cast<decltype(&get_hostfxr_path)>(GetProcAddress(net,"get_hostfxr_path")) : nullptr;
    if (!resolve || resolve(path,&length,&args)) throw std::runtime_error("Install x64 .NET 10 Desktop Runtime");
    static HMODULE fx = LoadLibraryW(path);
    if (!fx) throw std::runtime_error("Cannot load hostfxr");
    auto init = reinterpret_cast<hostfxr_initialize_for_runtime_config_fn>(GetProcAddress(fx,"hostfxr_initialize_for_runtime_config"));
    auto get = reinterpret_cast<hostfxr_get_runtime_delegate_fn>(GetProcAddress(fx,"hostfxr_get_runtime_delegate"));
    auto close = reinterpret_cast<hostfxr_close_fn>(GetProcAddress(fx,"hostfxr_close"));
    if (!init || !get || !close) throw std::runtime_error("Incompatible hostfxr");
    hostfxr_handle h = nullptr;
    auto rc = init(config.c_str(),nullptr,&h);
    if (rc < 0 || !h) throw std::runtime_error("Runtime config failed: "+std::to_string(rc));
    void* ptr = nullptr;
    rc = get(h,hdt_load_assembly_and_get_function_pointer,&ptr);
    close(h);
    if (rc < 0 || !ptr) throw std::runtime_error("Cannot load runtime delegate");
    void* entry = nullptr;
    rc = reinterpret_cast<load_assembly_and_get_function_pointer_fn>(ptr)(
        assembly.c_str(), L"Conquerors.Entry, Conquerors.Managed", L"Dispatch",
        UNMANAGEDCALLERSONLY_METHOD, nullptr, &entry);
    if (rc || !entry) throw std::runtime_error("Managed entry failed: "+std::to_string(rc));
    return reinterpret_cast<Dispatch>(entry);
}

// Private synchronous ABI. Buffers belong to the managed caller for this call only.
static thread_local bool currentManaged=false;
static int64_t call(const Context* c,int op,int64_t a,int64_t b,float* f,const char* s) noexcept {
    try {
        switch(op) {
        case 0: c->Log.Info(s); return 1;
        case 1: c->Log.Error(s); return 1;
        case 2: return c->Game.IsInGame();
        case 3: return c->Game.IsForeground();
        case 4: return reinterpret_cast<intptr_t>(c->Game.GetGameWindow());
        case 5: return c->Game.GetAreaChangeCounter();
        case 6: {auto r=c->Game.GetScreenSize(); f[0]=(float)r.Width; f[1]=(float)r.Height; return 1;}
        case 7: f[0]=c->Terrain.GetWorldToGridConvertor(); return 1;
        case 8: f[0]=c->Terrain.GetTerrainHeight((int)a,(int)b); return 1;
        case 9: return c->Game.GetProcessId();
        case 10: return c->Ui.GetGameUiRoot();
        case 11: return c->Ui.GetChildAt(a,(int)b);
        case 12: return c->Ui.IsVisible(a);
        case 13: return c->Ui.ComputeScreenRect(a,f[0],f[1],f[2],f[3]);
        case 14: {auto el=c->Ui.Read(a); if(!el.Valid) return -1;
            f[0]=(float)el.ChildCount; f[1]=el.IsVisible?1.f:0.f; return el.ParentAddress;}
        case 15: return c->Memory.Read(a,f,(size_t)b);
        case 16: return c->Memory.GetPatternAddress(s);
        case 17: case 18: case 19: {
            auto str=op==17?c->Ui.GetControlName(a):op==18?c->Ui.GetStringId(a):c->Ui.GetText(a);
            if(b<=0 || str.size()>=(size_t)b) return -1;
            memcpy(f,str.data(),str.size()); return str.size();}
        case 20: return c->Render.WorldToScreen(f[0],f[1],f[2],f[3],f[4]);
        case 21: return c->Ui.GetUiRoot();
        case 22: return c->Ui.FindPanelByStringId(a,s);
        case 24: return c->Ui.HasControlNames();
        case 25: return c->Ui.HasFindElements();
        case 26: { // Copy only the entity positions used for board calibration.
            Deployment::Markers markers;
            if(b>=17 && f[0]>=.09f && f[0]<=.095f) markers.gridPerWorld=f[0];
            using Clock=std::chrono::steady_clock;
            auto deadline=Clock::now()+std::chrono::milliseconds(12);
            c->Entities.Enumerate([&](const Entity& e) {
                if(Clock::now()>=deadline) { markers.interrupted=true; return false; }
                markers.visit(e);
                return true;
            });
            markers.resolvePositioned(c->Components,c->Memory);
            markers.resolveRender(c->Components);
            return markers.copy(f,b,c->Overlay.HasEntityScanFlags());}
        case 27: Deployment::Subscribe(c->Overlay,a!=0); return 1;
        case 28: currentManaged=a==204; return 204;
        case 23: {auto children=c->Ui.GetChildren(a);
            if(children.size()>(size_t)b) return -1;
            if(!children.empty()) memcpy(f,children.data(),children.size()*sizeof(uintptr_t));
            return children.size();}
        }
        if(!c->ImGuiContext) return -1;
        switch(op) {
        case 30: {auto size=ImGui::CalcTextSize(s); f[0]=size.x*f[2];f[1]=size.y*f[2];return 1;}
        case 31: ImGui::GetBackgroundDrawList()->AddText(ImGui::GetFont(), ImGui::GetFontSize()*f[2],{f[0],f[1]},(ImU32)a,s);return 1;
        case 32: ImGui::GetBackgroundDrawList()->AddRectFilled({f[0],f[1]},{f[2],f[3]},(ImU32)a);return 1;
        case 33: ImGui::GetBackgroundDrawList()->AddLine({f[0],f[1]},{f[2],f[3]},(ImU32)a,f[4]);return 1;
        case 34: ImGui::GetBackgroundDrawList()->AddRect({f[0],f[1]},{f[2],f[3]},(ImU32)a,0.f,f[4],ImDrawFlags_None);return 1;
        case 40: {bool v=a!=0; ImGui::Checkbox(s,&v);return v;}
        case 41: {int v=(int)a;ImGui::SliderInt(s,&v,(int)f[0],(int)f[1]);return v;}
        case 42: return ImGui::ColorEdit4(s,f);
        case 43: {int v=(int)a; ImGui::Combo(s,&v,"Surest win\0Fewest losses\0");return v;}
        case 44: return ImGui::Button(s);
        case 45: ImGui::TextWrapped("%s",s);return 1;
        }
    } catch(...) {return -1;}
    return -1;
}

class ConquerorsPlugin final : public Plugin {
    Dispatch invoke=nullptr;
    intptr_t instance=0;
    bool enabled=false;
    std::string error;
    void send(int op) noexcept {
        if(!HostCompatible()) return;
        try {
            if(ctx()->ImGuiContext) ImGui::SetCurrentContext(static_cast<ImGuiContext*>(ctx()->ImGuiContext));
            if(!invoke) {
                if(!error.empty()) return;
                invoke=load(DirectoryPath());
            }
            instance=invoke(instance,op,call,ctx(),DirectoryPath().c_str());
        } catch(const std::exception& e) {error=e.what(); ctx()->Log.Error(error.c_str());}
    }
public:
    const char* GetName() const override {return "Conquerors";}
    bool WantsOverlay() const override {return enabled;}
    void OnEnable(bool) override {enabled=true; error.clear();send(0);}
    void DrawUI() override {if(enabled && ctx()->ImGuiContext) send(1);}
    void DrawSettings() override {
        if(!ctx()->ImGuiContext) return;
        currentManaged=false;
        send(2);
        if(!error.empty()) ImGui::TextWrapped("%s",error.c_str());
        else if(!currentManaged) ImGui::TextWrapped("Managed version mismatch. Fully exit and restart POEFixer.");
    }
    void SaveSettings() override {if(instance) send(3);}
    void OnDisable() override {enabled=false; if(instance) send(4);}
    ~ConquerorsPlugin() override {if(instance) send(5);}
};
extern "C" PLUGIN_API Plugin* CreatePlugin() {return new ConquerorsPlugin();}
extern "C" PLUGIN_API void DestroyPlugin(Plugin* p) {delete p;}
POEFIXER_PLUGIN_INFO(
    "cons3",
    "Conquerors",
    "0.2.4",
    "syrairc (original)",
    "Army selection and battlefield placement. Experimental PoE 2 1.0 data adapter.")



