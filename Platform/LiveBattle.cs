using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using static Conquerors.ConquerorsOffsets;
using static Conquerors.LiveMemory;

namespace Conquerors;

internal sealed unsafe partial class PoeReader
{
    private (Vector2 Our,Vector2? Their)? marker;
    private long markerBattle;
    private string markerStatus;
    internal readonly ScreenGrid Manual=new();

    private ConquerorsPlacement[] Placements(StdVector vector,StdVector types,int lanes,bool own)
    {
        var result=new List<ConquerorsPlacement>();
        var occupied=new HashSet<(int,int)>();
        foreach(var p in Vector<PlacementOffsets>(vector,16))
        {
            if(p.Count==0) continue;
            if(p.Count is <0 or >100000 || p.Row>=2 || p.Col>=lanes || (own && p.ArmySlot>=8) || !occupied.Add((p.Row,p.Col)))
                throw new InvalidDataException("Invalid formation");
            long offset=checked(p.TypeInfo-types.First);
            if(!Pointer(types.First) || offset<0 || p.TypeInfo>=types.Last || offset%TroopTypeInfoOffsets.Stride!=0)
                throw new InvalidDataException("Invalid troop type reference");
            var type=data.ByRow(checked((int)(offset/TroopTypeInfoOffsets.Stride)));
            result.Add(new(p.Count,own?p.ArmySlot:-1,p.Row,p.Col){Type=type});
        }
        return result.ToArray();
    }

    private ConquerorsBattle ReadField(long p)
    {
        var rules=Host.Read<BattleRulesetOffsets>(p);
        long length=checked(rules.TypeInfo.Last-rules.TypeInfo.First);
        if(!Pointer(rules.TypeInfo.First) || length<=0 || length%TroopTypeInfoOffsets.Stride!=0 ||
            length/TroopTypeInfoOffsets.Stride>Balance.Rows.Length ||
            (rules.TypeInfo.End!=0 && rules.TypeInfo.Last>rules.TypeInfo.End))
            throw new InvalidDataException("Invalid battlefield type table");
        int columns=Host.Read<int>(p+0x1E8), lanes=Host.Read<int>(p+0x1EC);
        if(columns!=2 || lanes is <1 or >4) throw new InvalidDataException("Unexpected battlefield size");
        var enemy=Placements(rules.Enemy,rules.TypeInfo,lanes,false);
        var placed=Placements(rules.Placed,rules.TypeInfo,lanes,true);
        if(enemy.Length==0) throw new InvalidDataException("Awaiting enemy placements");

        byte siege=Host.Read<byte>(p+0x292);
        (int X,int Y)? blocked=null;
        if(siege==1)
        {
            var row=Host.Read<byte>(p+0x290);
            var col=Host.Read<byte>(p+0x291);
            if(row>=columns || col>=lanes) throw new InvalidDataException("Invalid siege cell");
            blocked=(row,col);
        }
        else if(siege!=0) throw new InvalidDataException("Invalid siege flag");

        // Mission rows encode six consecutive int32s beginning at +65. Only
        // accept a field geometry present in the published data. If a build
        // stores the dimensions elsewhere, use the unique matching mission.
        var sizes=Balance.Maps.Where(m=>m.Lanes==lanes).Select(m=>(m.Depth,m.Width,m.RowGap,m.LaneGap)).Distinct().ToArray();
        var key=enemy.Select(e=>(e.Type.Key,e.Count)).Order().ToArray();
        var matches=Balance.Maps.Where(m=>m.Lanes==lanes && m.Fortified==(siege==1) &&
            key.SequenceEqual(m.Enemies.Select(e=>(Balance.Rows[e.Type].Key,e.Count)).Order()))
            .Select(m=>(m.Depth,m.Width,m.RowGap,m.LaneGap)).Distinct().ToArray();
        var read=(Depth:Host.Read<int>(p+0x1F0),Width:Host.Read<int>(p+0x1F4),
            RowGap:Host.Read<int>(p+0x1F8),LaneGap:Host.Read<int>(p+0x1FC));
        var size=sizes.Contains(read)?read:matches.Length==1?matches[0]:sizes.Length==1?sizes[0]:
            throw new InvalidDataException("Cannot verify battlefield geometry");
        if(matches.Length==1 && size!=matches[0]) throw new InvalidDataException("Battlefield geometry mismatch");

        Manual.Bind(p,setup,lanes,new(size.Depth,size.Width),Host.Screen);
        if(Manual.Active)
        {
            Markers(false);
            if(Ptr(server+0x28C0)!=p) throw new InvalidDataException("Battle changed");
            return new(p,columns,lanes,blocked,new(size.Depth,size.Width),null,placed,enemy);
        }
        if(marker==null || markerBattle!=p)
        {
            marker=null;
            Span<float> m=stackalloc float[18];
            m.Clear();
            m[0]=Host.GridScale;
            long found;
            Measure("markers");
            fixed(float* buffer=m) found=Host.Invoke(26,b:m.Length,data:buffer);
            string source=m[16] switch {1=>"Grid",2=>"World",3=>"Render",4=>"Positioned",_=>"none"};
            string component=m[17] switch {1=>"owner mismatch",2=>"read failed",3=>"coordinates disagree",4=>"verified",_=>"not read"};
            markerStatus=$"source {source} | Positioned {component} | SDK grid ({m[10]:0.##}, {m[11]:0.##}) | world ({m[12]:0.##}, {m[13]:0.##}) | render ({m[14]:0.##}, {m[15]:0.##})"+
                $" | wide {m[9]} | entities {m[4]} | paths {m[5]} | sleeping {m[6]} | player {m[7]} valid {m[8]}";
            if(found is not (1 or 2) || !float.IsFinite(m[0]+m[1]) || m[0]<=0 || m[1]<=0)
            {
                string problem=found switch {
                    -3=>"scan timed out", -2=>"conflicting positions", -1=>"SDK error", _ when m[7]==0=>"not found",
                    _ when m[8]==0=>"invalid entity", _=>"invalid coordinates"};
                throw new InvalidDataException($"PlacementMarkerPlayer {problem}");
            }
            Vector2? other=found==2 && float.IsFinite(m[2]+m[3]) && m[2]>m[0] && Math.Abs(m[3]-m[1])<2
                ?new Vector2(m[2],m[3]):null;
            marker=(new(m[0],m[1]),other);
            markerBattle=p;
            Markers(false);
        }
        var centers=new Vector2[2,columns,lanes];
        for(int r=0;r<columns;r++)
        for(int lane=0;lane<lanes;lane++)
        {
            // Generalise the original ZoneCentre formula to the mission's actual dimensions.
            Vector2 delta=new(size.Depth/2f+(1-r)*(size.Depth+size.RowGap),
                (lane-(lanes-1)/2f)*(size.Width+size.LaneGap));
            centers[0,r,lane]=marker.Value.Our+new Vector2(-delta.X,delta.Y);
            centers[1,r,lane]=marker.Value.Their is {} opposite ? opposite+delta : new(float.NaN);
        }
        if(Ptr(server+0x28C0)!=p) throw new InvalidDataException("Battle changed");
        return new(p,columns,lanes,blocked,new(size.Depth,size.Width),centers,placed,enemy);
    }

    private ConquerorsBattleCamera ReadCamera()
    {
        var screen=Host.Screen;
        long wd=Ptr(ig+0x328);
        if(wd==0 || screen.X<=0 || screen.Y<=0) throw new InvalidDataException("World or viewport not available");
        // Main projection at world+0x190, relative projection at camera+0xF0.
        // Accept a candidate only if the two cameras have matching vtables.
        foreach(long camera in new[]{wd+0xA0,wd+0x98,wd})
        {
            if(!Try<CameraOffsets>(camera,out var primary) || !Pointer(primary.BattleCamera) ||
                !Pointer(primary.VTable) || primary.BattleCamera==camera ||
                !Try<BattleCameraOffsets>(primary.BattleCamera,out var secondary) || primary.VTable!=secondary.VTable)
                continue;
            Matrix4x4 matrix=secondary.ViewProjection;
            bool valid=matrix.M44!=0;
            for(int r=0;r<4;r++)
            for(int c=0;c<4;c++) valid&=float.IsFinite(matrix[r,c]);
            if(!valid) continue;
            Vector2 Project(Vector3 point)
            {
                var clip=Vector4.Transform(new Vector4(point,1),matrix);
                if(MathF.Abs(clip.W)<0.001f) return new(float.NaN);
                return new((clip.X/clip.W+1)*screen.X/2,(1-clip.Y/clip.W)*screen.Y/2);
            }
            var scale=Host.GridScale;
            Vector2 center=marker.Value.Our;
            var middle=Project(new Vector3(center/scale,Host.Height(center)));
            if(!float.IsFinite(middle.X+middle.Y) || middle.X<0 || middle.Y<0 || middle.X>=screen.X || middle.Y>=screen.Y)
                continue;
            return new(Project);
        }
        throw new InvalidDataException("Battle camera not validated");
    }
}
