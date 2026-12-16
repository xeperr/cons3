using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;

namespace Conquerors;

// These are local contracts of the port, NOT types provided by PluginSDK.
// A reader must supply stable row identities and capture immutable battle
// geometry before handing it to the background solver.
internal interface IConquerorsReader
{
    ServerData ServerData { get; }
    ConquerorsBattleCamera Camera { get; }
    TroopTable ConquerorsTroopTypes { get; }
    MissionTable ConquerorsMissionEnemyTroops { get; }
    GameUi Ui { get; }
    string TextureName(long element);
    T Decode<T>(long element) where T:Element;
}

internal sealed record Tag(string Id);
internal sealed record ConquerorsTroopType(long Address,int Key,string Name,int Power,
    Tag[] Tags, Tag[] Resistances, Tag[] Properties);
internal sealed record Mission(string Id,bool Fortified);
internal sealed record ConquerorsMissionEnemyTroop(Mission Mission,ConquerorsTroopType TroopType,int Count);
internal sealed record MissionTable(List<ConquerorsMissionEnemyTroop> EntriesList);
internal sealed class TroopTable(List<ConquerorsTroopType> rows)
{
    internal List<ConquerorsTroopType> EntriesList {get;}=rows;
    private readonly Dictionary<int,ConquerorsTroopType> byKey=rows.ToDictionary(x=>x.Key);
    internal ConquerorsTroopType GetByKey(int key)=>byKey.GetValueOrDefault(key);
    internal void Replace(int index,ConquerorsTroopType type)
    {
        EntriesList[index]=type;
        byKey[type.Key]=type;
    }
}
internal sealed record ServerData(ConquerorsState Conquerors,ConquerorsBattle ConquerorsBattle);
internal sealed record StackEntry(ConquerorsTroopType Type,int Count);
internal sealed record ConquerorsState(long Address,IReadOnlyList<StackEntry> Army,IReadOnlyList<StackEntry> Reserves)
{
    internal const int ArmySlotCount=ConquerorsOffsets.ArmySlots;
}
public sealed record ConquerorsPlacement(int Count,int ArmySlot,int Column,int Lane)
{
    internal ConquerorsTroopType Type {get;init;}
}
public sealed record ConquerorsBattle(long Address,int Columns,int Lanes,(int X,int Y)? CatapultCell,
    Vector2 CellSize, Vector2[,,] CellCenters, IReadOnlyList<ConquerorsPlacement> PlayerPlacements,
    IReadOnlyList<ConquerorsPlacement> EnemyPlacements)
{
    public Vector2 CellCenter(bool enemy,int column,int lane)=>CellCenters==null?new(float.NaN):CellCenters[enemy?1:0,column,lane];
}
internal delegate Vector2 ProjectPoint(Vector3 world);
internal sealed record ConquerorsBattleCamera(ProjectPoint Project);

internal class Element(IConquerorsReader source,long address)
{
    public long Address {get;}=address;
    private unsafe (long Parent,int Count,bool Visible) Info()
    {
        float* f=stackalloc float[2];
        long parent=Host.Invoke(14,Address,data:f);
        if(parent<0) throw new InvalidDataException("Stale UI element");
        return (parent,(int)f[0],f[1]!=0);
    }
    private Element At(long p)=>p>0 ? new Element(source,p) : null;
    internal Element Parent=>At(Info().Parent);
    internal int ChildCount=>Info().Count;
    internal bool IsVisibleLocal=>Info().Visible;
    internal bool IsVisible
    {
        get
        {
            long p=Address;
            for(int i=0;p>0 && i<128;i++)
            {
                var node=At(p).Info();
                if(!node.Visible) return false;
                p=node.Parent;
            }
            return p==0 && Address>0;
        }
    }
    internal string TextureName=>source.TextureName(Address);
    internal T AsObject<T>() where T:Element=>source.Decode<T>(Address);
    internal unsafe Element GetChildAtIndex(int n)=>At(Host.Invoke(11,Address,n));
    internal unsafe Element[] Children
    {
        get
        {
            int n=ChildCount;
            if(n<0 || n>16384) throw new InvalidDataException("Invalid child count");
            if(n==0) return [];
            var pointers=new long[n];
            fixed(long* p=pointers) n=(int)Host.Invoke(23,Address,n,p);
            if(n<0) throw new InvalidDataException("UI changed during enumeration");
            return pointers.Take(n).Where(x=>x>0).Select(At).ToArray();
        }
    }
    internal Element FindChildRecursive(Func<Element,bool> predicate)
    {
        var seen=new HashSet<long>{Address};
        Element Find(Element parent,int depth)
        {
            if(depth>128) throw new InvalidDataException("Invalid UI depth");
            foreach(var child in parent.Children)
            {
                if(!seen.Add(child.Address)) continue;
                if(predicate(child)) return child;
                if(Find(child,depth+1) is {} match) return match;
            }
            return null;
        }
        return Find(this,0);
    }
    internal unsafe RectangleF GetClientRect()
    {
        float* r=stackalloc float[4];
        if(Host.Invoke(13,Address,data:r)!=1 || !float.IsFinite(r[0]+r[1]+r[2]+r[3]))
            throw new InvalidDataException("Invalid UI rectangle");
        return new(r[0],r[1],r[2],r[3]);
    }
    internal RectangleF GetClientRectCache=>GetClientRect();
}

internal sealed class GameUi(IConquerorsReader reader,long address) : Element(reader,address)
{
    public required WorldMap WorldMap {get;init;}
    public required ConquerorsArmyWindow ConquerorsArmyWindow {get;init;}
    public required ConquerorsBattleWindow ConquerorsBattleWindow {get;init;}
}
internal sealed class WorldMap(IConquerorsReader r,long p) : Element(r,p)
{
    public required MissionPanel Conquerors {get;init;}
}
internal sealed record MissionPanel(ConquerorsAttackWindow AttackMissionWindow,ArmyPanel Army);
internal sealed class ArmyPanel(IConquerorsReader r,long p) : Element(r,p)
{
    public required Element ManageButton {get;init;}
    public required IReadOnlyList<Element> Troops {get;init;}
}
internal sealed class ConquerorsBattleWindow(IConquerorsReader r,long p) : Element(r,p)
{
    public required Element StartBattleButton {get;init;}
    public required ArmyPanel Army {get;init;}
    public required ConquerorsTroopFrame Catapult {get;init;}
}
internal sealed class ConquerorsArmyWindow(IConquerorsReader r,long p) : Element(r,p)
{
    public required IReadOnlyList<Element> ArmyTroops {get;init;}
    public required Element ReserveList {get;init;}
}
internal class ConquerorsMissionElement(IConquerorsReader r,long p) : Element(r,p)
{
    public required IReadOnlyList<ConquerorsTroopFrame> EnemyTroops {get;init;}
}
internal sealed class ConquerorsAttackWindow(IConquerorsReader r,long p) : ConquerorsMissionElement(r,p)
{
    public required Element AttackButton {get;init;}
}
internal sealed class ConquerorsTroopFrame(IConquerorsReader r,long p) : Element(r,p)
{
    public required bool IsEmpty {get;init;}
    public required ConquerorsTroopType TroopType {get;init;}
    public required int Count {get;init;}
    public required Element Portrait {get;init;}
}
internal sealed class ConquerorsConfirmationWindow(IConquerorsReader r,long p) : Element(r,p)
{
    public required Element SourceFrame {get;init;}
    public required Element SliderPanel {get;init;}
    public required Element Slider {get;init;}
    public required int SliderValue {get;init;}
    public required int SliderMax {get;init;}
}

