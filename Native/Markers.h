#pragma once
#include <cmath>
#include <cwctype>
#include <bit>
#include <string_view>

namespace Deployment {
inline void Subscribe(const PluginSDK::OverlayService& overlay, bool enable) {
    // The legacy flag includes Useless entities. The second request additionally
    // covers the sleeping map and awake decoration IDs on desktop 365+.
    overlay.SetIncludeSleepingEntities(enable);
    overlay.SetEntityScanFlags(enable ? PluginSDK::EntityScan::IncludeSleeping : 0);
}

struct Position {
    float x=0, y=0;
    bool found=false, ambiguous=false;
    void add(float gx,float gy) {
        if (!std::isfinite(gx) || !std::isfinite(gy) || gx<=0 || gy<=0) return;
        if (found && (gx!=x || gy!=y)) ambiguous=true;
        x=gx; y=gy; found=true;
    }
    bool unique() const { return found && !ambiguous; }
};

struct Markers {
    Position ours, theirs;
    float gridPerWorld=0;
    float rawX=0,rawY=0,worldX=0,worldY=0,renderX=0,renderY=0;
    int source=0;
    uintptr_t owner=0,render=0,positioned=0;
    int positionedStatus=0;
    static bool usable(float x,float y) {
        return std::isfinite(x) && std::isfinite(y) && x>0 && y>0;
    }
    // Historical Positioned layout, see COMPATIBILITY.md. The SDK's
    // ReadPositioned validates ownership but exposes no position itself.
    // Grid and world fields must independently agree on both axes.
    void resolvePositioned(const PluginSDK::ComponentsService& components,const PluginSDK::MemoryService& memory) {
        if(interrupted || ours.found || validPlayers!=1 || !owner || !positioned || gridPerWorld<=0) return;
        auto owned=[&] {
            auto p=components.ReadPositioned(positioned);
            return p.Valid && p.Address==positioned && p.OwnerAddress==owner;
        };
        positionedStatus=1;
        if(!owned()) return;
        int32_t grid[2]{};
        float world[2]{};
        positionedStatus=2;
        if(!memory.Read(positioned+0x444,grid,sizeof(grid)) ||
           !memory.Read(positioned+0x490,world,sizeof(world)) || !owned()) return;
        positionedStatus=3;
        auto agrees=[&](float x,float y) {
            return usable(x,y) && x>=1 && y>=1 && x<65536 && y<65536 &&
                std::abs(x-world[0]*gridPerWorld)<=1.f && std::abs(y-world[1]*gridPerWorld)<=1.f;
        };
        if(!usable(world[0],world[1])) return;
        float x=(float)grid[0],y=(float)grid[1];
        if(!agrees(x,y)) {
            x=std::bit_cast<float>(grid[0]); y=std::bit_cast<float>(grid[1]);
            if(!agrees(x,y)) return;
        }
        ours.add(x,y);
        source=4;
        positionedStatus=4;
    }
    void resolveRender(const PluginSDK::ComponentsService& components) {
        if(interrupted || ours.found || validPlayers!=1 || !owner || !render) return;
        auto value=components.ReadRender(render);
        if(!value.Valid || value.OwnerAddress!=owner || value.Address!=render) return;
        renderX=value.WorldX; renderY=value.WorldY;
        ours.add(renderX*gridPerWorld,renderY*gridPerWorld);
        if(ours.found) source=3;
    }
    bool interrupted=false;
    int total=0, paths=0, sleeping=0, players=0, validPlayers=0;
    void visit(const PluginSDK::Entity& e) {
        ++total;
        sleeping+=e.IsSleeping;
        if (e.Path.empty()) return;
        ++paths;
        constexpr std::wstring_view prefix=L"Metadata/MiscellaneousObjects/Conquerors/PlacementMarker";
        std::wstring_view path=e.Path;
        if (path.size()<prefix.size()) return;
        for (size_t i=0;i<prefix.size();++i) {
            const wchar_t ch=path[i]==L'\\' ? L'/' : path[i];
            if (ch!=prefix[i] && std::towlower(ch)!=std::towlower(prefix[i])) return;
        }
        auto suffix=e.Path.c_str()+prefix.size();
        if (_wcsicmp(suffix,L"Player")==0) {
            ++players;
            if (!e.IsValid) return;
            ++validPlayers;
            rawX=e.GridPositionX; rawY=e.GridPositionY;
            worldX=e.WorldX; worldY=e.WorldY;
            owner=e.Address;
            positioned=e.Components.Positioned;
            render=e.Components.Render ? e.Components.Render : e.RenderComponentAddress;
            if(usable(rawX,rawY)) {
                ours.add(rawX,rawY); source=1;
            } else if(usable(worldX,worldY) && gridPerWorld>0) {
                ours.add(worldX*gridPerWorld,worldY*gridPerWorld); source=2;
            }
        } else if (e.IsValid && _wcsicmp(suffix,L"Enemy")==0) {
            if(usable(e.GridPositionX,e.GridPositionY)) theirs.add(e.GridPositionX,e.GridPositionY);
            else theirs.add(e.WorldX*gridPerWorld,e.WorldY*gridPerWorld);
        }
    }
    int copy(float* f,int64_t capacity,bool wide) const {
        if (capacity>=10) {
            f[4]=(float)total; f[5]=(float)paths; f[6]=(float)sleeping;
            f[7]=(float)players; f[8]=(float)validPlayers; f[9]=wide?1.f:0.f;
        }
        if (capacity>=17) {
            f[10]=rawX; f[11]=rawY; f[12]=worldX; f[13]=worldY;
            f[14]=renderX; f[15]=renderY; f[16]=(float)source;
        }
        if (capacity>=18) f[17]=(float)positionedStatus;
        // Never trust a partial enumeration: a conflicting marker could follow.
        if (interrupted) return -3;
        if (ours.ambiguous) return -2;
        if (!ours.found) return 0;
        f[0]=ours.x; f[1]=ours.y;
        if (!theirs.unique()) return 1;
        f[2]=theirs.x; f[3]=theirs.y;
        return 2;
    }
};
}
