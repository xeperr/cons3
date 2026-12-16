#pragma once
#include <cmath>
#include <cwctype>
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
            ours.add(e.GridPositionX,e.GridPositionY);
        } else if (e.IsValid) {
            theirs.add(e.GridPositionX,e.GridPositionY);
        }
    }
    int copy(float* f,int64_t capacity,bool wide) const {
        if (capacity>=10) {
            f[4]=(float)total; f[5]=(float)paths; f[6]=(float)sleeping;
            f[7]=(float)players; f[8]=(float)validPlayers; f[9]=wide?1.f:0.f;
        }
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
