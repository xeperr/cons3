using System;
using System.IO;
using System.Numerics;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using static Conquerors.ConquerorsOffsets;
using static Conquerors.LiveMemory;

namespace Conquerors;

// Only the host accesses the game. No handles to the process are opened here.
internal sealed unsafe partial class PoeReader : IConquerorsReader
{
    private LiveTables data=new();
    private long root,ig,server,world,selector,setup,button,nextSearch,nextRoot;
    private readonly Dictionary<long,string> textures=new();
    private readonly Dictionary<long,ConquerorsTroopFrame> frames=new();
    private readonly Dictionary<long,ConquerorsConfirmationWindow> splits=new();
    private string armySource;
    internal string Status {get; private set;}="Waiting for game";
    internal string Phase {get; private set;}="idle";
    internal string Slowest {get; private set;}="idle";
    private long phaseStart,slowestTicks;
    internal void Measure(string next)
    {
        long now=Stopwatch.GetTimestamp();
        if(phaseStart!=0 && now-phaseStart>slowestTicks)
        {
            Slowest=Phase;
            slowestTicks=now-phaseStart;
        }
        phaseStart=now;
        Phase=next;
    }
    public ServerData ServerData {get; private set;}
    public ConquerorsBattleCamera Camera {get; private set;}
    public TroopTable ConquerorsTroopTypes=>data.Troops;
    public MissionTable ConquerorsMissionEnemyTroops=>data.Missions;
    public GameUi Ui {get; private set;}
    private bool includeMarkers;
    private void Markers(bool enabled)
    {
        if(enabled==includeMarkers) return;
        Host.Invoke(27,enabled?1:0);
        includeMarkers=enabled;
    }

    internal void Reset()
    {
        Manual.Clear();
        Markers(false);
        data=new();
        root=ig=server=world=selector=setup=button=nextSearch=nextRoot=0;
        attackPanel=attackButton=retryButton=0;
        marker=null;
        ResetFrame();
        Status="Waiting for game";
    }
    private void ResetFrame()
    {
        frames.Clear();
        splits.Clear();
        textures.Clear();
        Ui=null;
        Camera=null;
        ServerData=null;
    }

    private void Roots()
    {
        long current=Host.Invoke(10);
        if(!Pointer(current)) throw new InvalidDataException("Game UI root unavailable");
        if(root!=current)
        {
            Manual.Clear();
            root=current;
            ig=server=world=selector=setup=button=nextSearch=nextRoot=0;
            attackPanel=attackButton=retryButton=0;
            marker=null;
        }
        // The SDK exposes the named pattern, not a version-independent game-state object.
        // Match against the SDK's own Game UI root before using any other field.
        if(ig!=0 && Ptr(ig+0x308)!=root) ig=0;
        if(ig==0 && Environment.TickCount64>=nextRoot)
        {
            nextRoot=Environment.TickCount64+500;
            foreach(var name in new[]{"Game States","GameStates"})
            {
                long slot=Host.Invoke(16,text:name);
                foreach(long g in new[]{Ptr(slot),slot})
                {
                    if(!Pointer(g)) continue;
                    // GameStateBuffer contains 13 pairs of pointers. Try the usual
                    // InGame entry first, then verify the other entries against the SDK.
                    for(int i=-1;i<13;i++)
                    {
                        if(i==4) continue;
                        long candidate=Ptr(g+0x50+16*(i<0?4:i));
                        if(candidate!=0 && Ptr(candidate+0x308)==root){ig=candidate;break;}
                    }
                    if(ig!=0) break;
                }
                if(ig!=0) break;
            }
        }
        long area=ig==0?0:Ptr(ig+0x290);
        server=area==0?0:Ptr(area+0x5C8);
        world=Ptr(root+0x7C8);
        selector=Ptr(root+0xA10);
    }

    // The historical MechanicHandler.Ruleset field is at +0x38.
    // Rulesets.dat starts with the internal Id string, independent of UI language.
    private static string RuleName(long handler)
    {
        if(handler==0) return "";
        var id=Unicode(Ptr(Ptr(handler+0x38)),96);
        return id.EndsWith("Rules",StringComparison.Ordinal) && id.All(char.IsAsciiLetterOrDigit)?id:"";
    }

    private long ManagementHandler(out bool named)
    {
        named=false;
        if(server==0) return 0;
        long adjacent=Ptr(server+0x28C8);
        string name=RuleName(adjacent);
        if(name=="ConquerorsManagementRules"){named=true;return adjacent;}
        // A 16-byte entry is also possible. Only accept that layout on an exact ID.
        long pair=Ptr(server+0x28D0);
        if(RuleName(pair)=="ConquerorsManagementRules"){named=true;return pair;}
        return name.Length==0?adjacent:0;
    }

    internal void Capture()
    {
        ResetFrame();
        try
        {
            slowestTicks=phaseStart=0;
            Measure("roots");
            Roots();
            long battle=server==0?0:Ptr(server+0x28C0);
            Measure("setup");
            bool preparing=FindSetup(battle);
            bool onMap=!preparing && Visible(world);
            bool editing=!preparing && Visible(selector);
            if(!preparing || battle==0) {marker=null; Manual.Clear();}
            Markers(preparing && battle!=0 && !Manual.Active && (marker==null || markerBattle!=battle));
            if(!preparing && !onMap && !editing)
            {
                Ui=new(this,root){WorldMap=null,ConquerorsArmyWindow=null,ConquerorsBattleWindow=null};
                ServerData=new(null,null);
                Status="Waiting for mission, army or deployment";
                return;
            }

            Measure("panels");
            var armyWindow=editing?ReadArmyWindow():null;
            var worldMap=onMap?ReadMap():null;
            var battleWindow=preparing?ReadSetup():null;
            Ui=new(this,root){WorldMap=worldMap,ConquerorsArmyWindow=armyWindow,ConquerorsBattleWindow=battleWindow};

            var slots=battleWindow?.Army?.Troops??armyWindow?.ArmyTroops??worldMap?.Conquerors?.Army?.Troops;
            Measure("cards");
            var visibleArmy=ReadSlots(slots);
            ConquerorsBattle field=null;
            bool namedBattle=false;
            if(preparing)
            {
                if(battle==0) throw new InvalidDataException("Cannot validate BattleRules from Game States");
                string rule=RuleName(battle);
                namedBattle=rule=="ConquerorsBattleRules";
                if(rule.Length!=0 && !namedBattle) throw new InvalidDataException("Unexpected battle ruleset");
                Measure("field");
                field=ReadField(battle);
                Measure("camera");
                if(!Manual.Active) Camera=ReadCamera();
                Measure("placement cards");
            }
            if(field!=null && visibleArmy!=null)
            {
                foreach(var e in field.PlayerPlacements)
                {
                    var slot=visibleArmy[e.ArmySlot];
                    if(slot!=null && (slot.Type.Key!=e.Type.Key || slot.Count!=e.Count))
                        throw new InvalidDataException("Placed squad and battle card disagree");
                    visibleArmy[e.ArmySlot]=new(e.Type,e.Count);
                }
            }
            Measure("army");
            var army=ReadManagement(visibleArmy,armyWindow);
            Measure("capture");
            ServerData=new(army,field);
            Status=$"{armySource} | army {army.Army.Count(x=>x!=null)}/8 | reserve {army.Reserves.Count} | live DAT {data.LiveCount}"+
                (field==null ? $" | enemy cards {worldMap?.Conquerors?.AttackMissionWindow?.EnemyTroops?.Count(x=>x is {IsEmpty:false})??0}" :
                $" | {field.Columns}x{field.Lanes} | enemy {field.EnemyPlacements.Count} | placed {field.PlayerPlacements.Count} | "+
                (Manual.Active?Manual.Status:$"battle camera | {markerStatus}")+
                (namedBattle?" | BattleRules ID verified":" | BattleRules ID unavailable"));
        }
        catch(Exception ex)
        {
            ResetFrame();
            Status=ex.Message.StartsWith("PlacementMarkerPlayer ",StringComparison.Ordinal)
                ? $"{ex.Message} | {markerStatus}" : ex.Message;
            throw;
        }
    }

    private ConquerorsState ReadManagement(StackEntry[] visible,ConquerorsArmyWindow editing)
    {
        // Battle and management are consecutive rulesets 101/102. The second pointer
        // is an inference. Check the packed five-byte slots against UI before trusting it.
        long handler=ManagementHandler(out bool named);
        if(handler!=0 && (named || visible!=null) && Try<ManagementRulesetOffsets>(handler,out var rules))
        {
            var v=rules.States;
            if(Pointer(v.First) && v.Last>v.First+16 && v.Last-v.First<=256*16 && (v.Last-v.First)%16==0)
                throw new InvalidDataException("Ambiguous Conquerors states");
            if(v.First>0 && v.Last-v.First==16 && Try<StateEntryOffsets>(v.First,out var entry) &&
                Pointer(entry.State) && Try<ConquerorsStateOffsets>(entry.State,out var state))
            {
                var reserves=Vector<ReserveEntryOffsets>(state.Reserve,256);
                foreach(var e in reserves) if(e.Count>0 && data.First==0) data.Anchor(e.TroopRow);
                var army=new StackEntry[ArmySlots];
                for(int i=0;i<army.Length;i++)
                {
                    var item=state.Army[i];
                    if(item.Count>100000) throw new InvalidDataException("Invalid army count");
                    if(item.Count!=0) army[i]=new(data.ByKey(item.TroopId),(int)item.Count);
                }
                var stock=new List<StackEntry>();
                foreach(var e in reserves)
                {
                    if(e.Count==0) continue;
                    if(e.Count>100000 || data.ByAddress(e.TroopRow) is not {} type)
                        throw new InvalidDataException("Unknown reserve entry");
                    stock.Add(new(type,(int)e.Count));
                }
                if(visible!=null && !Same(visible,army))
                    throw new InvalidDataException("Army changing: waiting for matching UI and state");
                if(!Try<StateEntryOffsets>(v.First,out var end) || end.State!=entry.State)
                    throw new InvalidDataException("Army state changed");
                armySource=named?"Management (ruleset ID verified)":"Management (cards matched)";
                return new(entry.State,army,stock);
            }
        }
        if(visible==null) throw new InvalidDataException("Army source unavailable");
        if(Ui.ConquerorsBattleWindow!=null)
        {
            // Reserve is never consumed in battle. Require all 8 army cards.
            if(visible.All(x=>x==null)) throw new InvalidDataException("No battle cards");
            armySource="Battle UI";
            return new(Ui.ConquerorsBattleWindow.Address,visible,Array.Empty<StackEntry>());
        }
        // The selector retains reserve data when hidden, but only after its first opening.
        var window=editing??(selector==0?null:ReadArmyWindow());
        if(window?.ReserveList==null || window.ArmyTroops?.Count!=8)
            throw new InvalidDataException("Open Manage Army to load reserves");
        if(editing==null && !Same(visible,ReadSlots(window.ArmyTroops)))
            throw new InvalidDataException("Open Manage Army to update reserves");
        var list=ReserveEntries(window.ReserveList);
        armySource="Army UI";
        return new(window.Address,visible,list);

        static bool Same(StackEntry[] left,StackEntry[] right)=>right!=null &&
            left.Select(x=>(x?.Type.Key,x?.Count)).SequenceEqual(right.Select(x=>(x?.Type.Key,x?.Count)));
    }
}
