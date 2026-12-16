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
        std::string(info()->id)=="cons3" && std::string(info()->version)=="0.2.2","metadata");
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
