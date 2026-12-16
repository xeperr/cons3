#include <windows.h>
#include <filesystem>
#include <cstdio>
#include <string>
#include <fstream>
#include <iostream>
#include "imgui/imgui.h"
#include "plugin_sdk/PluginSDK.h"
#include "../Native/Markers.h"
using namespace PluginSDK;
namespace fs=std::filesystem;
static bool ready=false,failed=false;
static bool serverRead=false,uiRead=false;
static int32_t simulatedRead(uintptr_t address,void* buffer,size_t size) {
    if(size!=sizeof(uintptr_t)) return 0;
    uintptr_t value=0;
    switch(address) {
        case 0x20000: value=0x30000; break;
        case 0x30090: value=0x40000; break;
        case 0x40308: value=0x10000; break;
        case 0x40290: value=0x50000; break;
        case 0x505c8: value=0x60000; break;
        case 0x628c0: serverRead=true; break;
        case 0x10a10: uiRead=true; break;
        default: break;
    }
    memcpy(buffer,&value,size);
    return 1;
}
static void check(bool ok,const char* message) {
    if(!ok){std::cerr<<message<<": "<<GetLastError()<<"\n"; exit(1);}
}
static void checkMarkers() {
    static int legacy=0;
    static uint32_t flags=0;
    HostAbi host{};
    host.size_bytes=sizeof(host);
    host.overlay.set_include_sleeping_entities=[](void*,int32_t on){legacy=on;};
    host.set_entity_scan_flags=[](void*,uint32_t value){flags=value;};
    OverlayService overlay;
    overlay.Init(&host.overlay,&host,nullptr);
    Deployment::Subscribe(overlay,true);
    check(legacy && flags==EntityScan::IncludeSleeping,"both entity subscriptions");
    Deployment::Markers scan;
    Entity e{};
    e.Path=L"Metadata/MiscellaneousObjects/Conquerors/PlacementMarkerPlayer";
    e.IsSleeping=true;
    e.GridPositionX=300; e.GridPositionY=600;
    float result[10]{};
    scan.visit(e);
    check(scan.copy(result,10,true)==0 && result[7]==1 && result[8]==0,"invalid entity");
    e.IsValid=true;
    e.Path+=L"Extra";
    scan.visit(e);
    check(scan.copy(result,10,true)==0,"do not accept a prefix");
    e.Path=L"metadata\\MiscellaneousObjects\\Conquerors\\PlacementMarkerPlayer";
    e.GridPositionX=0;
    scan.visit(e);
    check(scan.copy(result,10,true)==0,"zero position");
    e.GridPositionX=300;
    scan.visit(e); scan.visit(e);
    check(scan.copy(result,10,true)>0 && result[0]==300 && result[1]==600 && result[6]==5,"sleeping duplicates");
    scan.interrupted=true;
    check(scan.copy(result,10,true)==-3,"partial scan cannot authorize placement");
    scan.interrupted=false;
    e.GridPositionX=320;
    scan.visit(e);
    check(scan.copy(result,10,true)==-2,"ambiguous position rejected");
    Deployment::Markers world;
    world.gridPerWorld=23.f/250.f;
    e.GridPositionX=e.GridPositionY=0;
    e.WorldX=2500; e.WorldY=5000;
    float details[17]{};
    world.visit(e);
    check(world.copy(details,17,true)==1 && details[16]==2 &&
        std::abs(details[0]-230)<.01f && std::abs(details[1]-460)<.01f,"world fallback");
    host.components.read_render=[](uintptr_t addr,RenderAbi* r)->int32_t {
        r->valid=1; r->address=addr; r->owner_address=77; r->world_x=5000; r->world_y=7500;
        return 1;
    };
    ComponentsService components;
    components.Init(&host.components,&host);
    e.WorldX=e.WorldY=0;
    e.Components.Render=88;
    for(auto id : {76,77}) {
        Deployment::Markers render;
        render.gridPerWorld=23.f/250.f;
        e.Address=id;
        render.visit(e);
        render.resolveRender(components);
        int count=render.copy(details,17,true);
        if(id==76) check(count==0,"reject unrelated render");
        else check(count==1 && details[16]==3 && std::abs(details[1]-690)<.01f,"render fallback");
    }
    static int variant=0;
    host.components.read_positioned=[](uintptr_t addr,PositionedAbi* p)->int32_t {
        p->address=addr;p->owner_address=77;p->valid=1;return 1;
    };
    host.memory.read=[](uintptr_t addr,void* out,size_t n)->int32_t {
        if(n!=8) return 0;
        if(addr==0x10444) {
            int32_t grid[2]{230,460};
            float fractional[2]{230.f,460.f};
            if(variant==1) memcpy(out,fractional,n); else memcpy(out,grid,n);
            return 1;
        }
        if(addr!=0x10490 || variant==4) return 0;
        float world[2]{2500,variant==2?5400.f:5000.f};
        memcpy(out,world,n);return 1;
    };
    MemoryService memory;
    memory.Init(&host.memory,&host);
    e.Components.Render=0;
    e.Components.Positioned=0x10000;
    for(variant=0;variant<5;variant++) {
        e.Address=variant==3?76:77;
        Deployment::Markers marker;
        marker.gridPerWorld=1.f/10.8696f;
        marker.visit(e);
        marker.resolvePositioned(components,memory);
        float values[18]{};
        int count=marker.copy(values,18,true);
        if(variant<2) check(count==1 && values[16]==4 && values[0]==230 && values[1]==460,"Positioned only");
        else check(count==0,"reject mismatched or unavailable component data");
    }
    Deployment::Subscribe(overlay,false);
    check(!legacy && !flags,"release scan");
    std::cout<<"PASS: native marker selection / SDK scan flags\n";
}
int wmain(int argc,wchar_t** argv) {
    checkMarkers();
    check(argc==2,"pass isolated Plugins/Conquerors path");
    auto dir=fs::absolute(argv[1]);
    auto dll=LoadLibraryW((dir/L"cons3.dll").c_str());
    check(dll,"LoadLibrary");
    auto info=(PluginGetInfoFunc)GetProcAddress(dll,"PluginSDK_GetInfo");
    auto create=(Plugin*(*)())GetProcAddress(dll,"CreatePlugin");
    auto destroy=(void(*)(Plugin*))GetProcAddress(dll,"DestroyPlugin");
    auto attach=(decltype(&::PluginSDK_AttachHost))GetProcAddress(dll,"PluginSDK_AttachHost");
    auto bind=(decltype(&::PluginSDK_BindImGui))GetProcAddress(dll,"PluginSDK_BindImGui");
    check(info && create && destroy && attach && bind,"exports");
    check(info()->sdk_version==PLUGIN_SDK_VERSION && info()->imgui_version_num==IMGUI_VERSION_NUM &&
        std::string(info()->id)=="cons3" && std::string(info()->version)=="0.2.3","metadata");
    HostAbi host{};
    host.version=PLUGIN_SDK_VERSION;host.size_bytes=sizeof(host);
    host.ui.get_game_ui_root=[]()->uintptr_t{return 0x10000;};
    host.memory.get_pattern_address=[](const char* name)->uintptr_t{
        return !strcmp(name,"Game States")?0x20000:0;
    };
    host.memory.read=simulatedRead;
    host.log.log=[](const char* level,const char* line){
        std::cout<<level<<" "<<line<<"\n";
        if(strstr(line,"reader initialized")) ready=true;
        else if(!strcmp(level,"Error")) failed=true;
    };
    auto ctx=ImGui::CreateContext();
    auto& io=ImGui::GetIO();
    io.DisplaySize={1280,720};
    io.IniFilename=nullptr;
    unsigned char* pixels=nullptr;
    int w,h;
    io.Fonts->GetTexDataAsRGBA32(&pixels,&w,&h);
    host.imgui_context=ctx;
    auto u8=dir.u8string();
    for(int run=0;run<2;run++) {
        ready=false;
        host.game.is_in_game=run?+[]()->int32_t{return 1;}:+[]()->int32_t{return 0;};
        auto plugin=create();
        check(plugin && std::string(plugin->GetName())=="Conquerors","factory");
        attach(plugin,&host,reinterpret_cast<const char*>(u8.c_str()));
        bind(plugin,ctx);
        plugin->OnEnable(false);
        check(plugin->WantsOverlay(),"enable");
        ImGui::NewFrame();
        plugin->DrawUI();
        ImGui::Begin("Settings");
        plugin->DrawSettings();
        ImGui::End();
        ImGui::Render();
        plugin->SaveSettings();
        plugin->OnDisable();
        check(!plugin->WantsOverlay(),"disable");
        destroy(plugin);
        check(ready && !failed,"managed init");
        check(serverRead==(run!=0) && uiRead==(run!=0),"native SDK read bridge");
        check(fs::exists(dir/L"config/settings.json"),"save");
    }
    ImGui::DestroyContext(ctx);
    FreeLibrary(dll);
    std::cout<<"PASS: native ABI / runtime / ImGui / lifecycle / SDK root and memory callbacks (test host)\n";
}
