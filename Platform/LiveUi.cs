using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Conquerors.ConquerorsOffsets;
using static Conquerors.LiveMemory;

namespace Conquerors;

internal sealed unsafe partial class PoeReader
{
    private Element At(long p)=>Pointer(p)?new Element(this,p):null;
    private static long Child(long p,int i)=>Pointer(p)?Host.Invoke(11,p,i):0;
    private static long PathOf(long p,params int[] steps)
    {
        foreach(int i in steps) if(!Pointer(p=Child(p,i))) return 0;
        return p;
    }
    private bool Visible(long p)=>Pointer(p) && Host.Invoke(12,p)==1 && At(p).IsVisible;
    public string TextureName(long element)
    {
        if(!Pointer(element)) return "";
        if(textures.TryGetValue(element,out var cached)) return cached;
        foreach(int offset in new[]{0x240,0x238})
        {
            long resource=Ptr(element+offset);
            if(resource==0) continue;
            var key=StdString(resource+8);
            int i=key.IndexOf(".dds",StringComparison.OrdinalIgnoreCase);
            if(i>=0 && key.StartsWith("Art/",StringComparison.OrdinalIgnoreCase))
                return textures[element]=key[..(i+4)];
        }
        return textures[element]="";
    }
    private bool Has(long p,string suffix)=>TextureName(p).EndsWith(suffix,StringComparison.OrdinalIgnoreCase);
    private long Find(long start,Func<long,bool> predicate,int depth,int budget=768)
    {
        if(!Pointer(start)) return 0;
        var seen=new HashSet<long>();
        var queue=new Queue<(long Node,int Level)>();
        queue.Enqueue((start,0));
        while(queue.TryDequeue(out var pair) && seen.Count<budget)
        {
            if(!seen.Add(pair.Node)) continue;
            if(predicate(pair.Node)) return pair.Node;
            if(pair.Level>=depth) continue;
            foreach(var child in At(pair.Node).Children)
                if(queue.Count<budget) queue.Enqueue((child.Address,pair.Level+1));
        }
        return 0;
    }

    private bool FindSetup(long battle)
    {
        if(Visible(setup) && Visible(button) && Has(button,"StartBattleButtonBg.dds")) return true;
        setup=button=0;
        long now=Environment.TickCount64;
        if(now<nextSearch) return false;
        nextSearch=now+500;
        long preferred=Child(root,119);
        if(battle==0 && !Visible(preferred)) return false;
        long start=Child(preferred,1);
        if(Pointer(start) && Has(start,"StartBattleButtonBg.dds") && Visible(preferred) && Visible(start))
        {
            setup=preferred;
            button=start;
            return true;
        }
        var candidates=battle==0 ? new[]{At(preferred)} : At(root).Children.OrderByDescending(w=>w.Address==preferred).ToArray();
        foreach(var w in candidates)
        {
            if(!w.IsVisibleLocal) continue;
            foreach(var c in w.Children)
            {
                if(!Has(c.Address,"StartBattleButtonBg.dds") || !c.IsVisible) continue;
                setup=w.Address;
                button=c.Address;
                return true;
            }
        }
        return false;
    }

    private static long[] Slots(long parent)
    {
        if(!Pointer(parent)) return [];
        float* meta=stackalloc float[2];
        if(Host.Invoke(14,parent,data:meta)<0 || meta[0] is not (4 or 6 or 8)) return [];
        var r=new long[(int)meta[0]];
        for(int i=0;i<r.Length;i++)
            if(!Pointer(r[i]=Child(parent,i))) throw new InvalidDataException("Incomplete slot grid");
        return r;
    }

    private ConquerorsArmyWindow ReadArmyWindow()
    {
        long panel=PathOf(selector,0,0,1,0);
        long grid=PathOf(panel,0,0,1,1,1);
        long scroll=PathOf(panel,1,1);
        if(Slots(grid).Length!=8) grid=Find(selector,p=>Has(p,"CompositionBg.dds") && Slots(p).Length==8,11);
        if(!Pointer(scroll)) scroll=Find(selector,p=>Has(p,"ReserveBg.dds"),11);
        var cells=Slots(grid);
        if(cells.Length!=8 || !Pointer(scroll)) throw new InvalidDataException("Army grid or reserve panel unavailable");
        return new(this,selector){ArmyTroops=cells.Select(At).ToArray(),ReserveList=At(scroll)};
    }
    private ConquerorsBattleWindow ReadSetup()
    {
        // Validate the keyboard layout before falling back to a tree search.
        long panel=Child(setup,5);
        if(!Has(panel,"TownCompositionFrame.dds")) panel=Find(setup,p=>Has(p,"TownCompositionFrame.dds"),3);
        long grid=Child(panel,0);
        var cells=Has(grid,"CompositionBg.dds")?Slots(grid):Array.Empty<long>();
        if(cells.Length!=8)
            cells=Slots(Find(panel!=0?panel:setup,p=>Has(p,"CompositionBg.dds") && Slots(p).Length==8,11));
        if(cells.Length!=8) throw new InvalidDataException("Battle army grid unavailable");
        // The placement tick is under [5,1,0,0,0] in the recorded keyboard battle window.
        long siegePanel=PathOf(setup,5,1);
        long catapult=Child(siegePanel,0);
        return new(this,setup){
            StartBattleButton=At(button),
            Army=new(this,panel!=0?panel:grid){ManageButton=null,Troops=cells.Select(At).ToArray()},
            Catapult=Visible(siegePanel) && Pointer(Child(catapult,0))?Frame(catapult):null
        };
    }

    private long attackPanel,attackButton,retryButton;
    private Element AttackTarget(long panel)
    {
        if(attackPanel==panel && Environment.TickCount64<retryButton)
            return Visible(attackButton)?At(attackButton):null;
        attackPanel=panel;
        retryButton=Environment.TickCount64+1000;
        attackButton=Find(panel,p=>Host.Invoke(12,p)==1 &&
            (Host.Text(17,p).Contains("AttackButton",StringComparison.OrdinalIgnoreCase) ||
             Host.Text(18,p).Contains("AttackButton",StringComparison.OrdinalIgnoreCase) ||
             TextureName(p).Contains("AttackButton",StringComparison.OrdinalIgnoreCase) ||
             Host.Text(19,p).Trim().ToUpperInvariant() is "ATTACK" or "АТАКОВАТЬ"),9);
        return Visible(attackButton)?At(attackButton):null;
    }

    private static void CheckMission(long controller,long panel,ConquerorsTroopFrame[] cards)
    {
        var army=cards.Where(c=>c is {IsEmpty:false}).ToArray();
        long label=PathOf(panel,0,1,0,0,2,0,0,2);
        string shown=Pointer(label)?Host.Text(19,label):"";
        if(int.TryParse(new string(shown.Where(char.IsAsciiDigit).ToArray()),out int power) && power>0 &&
            army.Sum(c=>(long)c.Count*c.TroopType.Power)!=power)
            throw new InvalidDataException("Enemy total differs from mission panel");
        long address=Ptr(controller+0x3F0);
        if(address==0 || !Try<MissionRowOffsets>(address,out var row)) return;
        string id=Unicode(row.Id);
        if(!id.StartsWith("Conquerors_",StringComparison.Ordinal)) return;
        var mission=Balance.Maps.FirstOrDefault(m=>m.Id==id);
        if(mission==null || row.Columns!=2 || row.Lanes!=mission.Lanes || row.Fortified!=(mission.Fortified?1:0) ||
            row.RequiredPower!=mission.RequiredPower || row.Supplies!=mission.Supplies ||
            (row.Depth,row.Width,row.RowGap,row.LaneGap)!=(mission.Depth,mission.Width,mission.RowGap,mission.LaneGap))
            throw new InvalidDataException("Selected mission differs from expected DAT layout");
        if(mission.Enemies.Length>0 && !army.Select(c=>(c.TroopType.Key,c.Count)).Order().SequenceEqual(
            mission.Enemies.Select(e=>(Balance.Rows[e.Type].Key,e.Count)).Order()))
            throw new InvalidDataException("Waiting for enemy cards to match selected mission");
    }

    private WorldMap ReadMap()
    {
        long missions=Child(world,15);
        long armyBar=PathOf(missions,3);
        if(!Visible(armyBar)) armyBar=PathOf(world,16,3);
        ArmyPanel army=null;
        if(Visible(armyBar))
        {
            long grid=Child(armyBar,1);
            if(Slots(grid).Length==0) grid=Find(armyBar,p=>Has(p,"CompositionBg.dds"),5);
            army=new(this,armyBar){Troops=Slots(grid).Select(At).ToArray(),ManageButton=At(Child(armyBar,0))};
        }
        ConquerorsAttackWindow attack=null;
        if(Visible(missions))
        {
            long controller=Child(missions,0);
            long panel=Child(controller,0);
            if(Visible(panel))
            {
                long grid=PathOf(panel,0,1,0,0,3,0);
                if(Slots(grid).Length==0) grid=EnemyGrid(panel);
                if(grid!=0)
                {
                    var cards=EnemyCards(grid);
                    CheckMission(controller,panel,cards);
                    attack=new(this,panel){EnemyTroops=cards,AttackButton=AttackTarget(panel)};
                }
            }
        }
        return new(this,world){Conquerors=new(attack,army)};
    }
    private long EnemyGrid(long p)=>Find(p,n=>TextureName(n).Contains("CompositionEnemyBg",StringComparison.OrdinalIgnoreCase)
        && Slots(n).Length!=0,11);
    private ConquerorsTroopFrame[] EnemyCards(long grid)
    {
        var cells=Slots(grid);
        if(cells.Length==0) throw new InvalidDataException("Cannot locate enemy grid");
        var result=new ConquerorsTroopFrame[8];
        int width=cells.Length/2;
        for(int i=0;i<cells.Length;i++)
        {
            var slot=At(cells[i]);
            if(!slot.IsVisibleLocal || slot.ChildCount==0) continue;
            if(At(Child(slot.Address,0)) is {IsVisibleLocal:false}) continue;
            var frame=Frame(slot.Address);
            if(frame.IsEmpty && slot.ChildCount>=2 && Child(slot.Address,0)!=0 && At(Child(slot.Address,0)).IsVisibleLocal)
                throw new InvalidDataException("Unreadable enemy portrait");
            result[i/width*4+i%width]=frame;
        }
        return result;
    }

    private ConquerorsTroopFrame Frame(long address)
    {
        if(frames.TryGetValue(address,out var cached)) return cached;
        long portrait=Child(address,0);
        ConquerorsTroopType type=null;
        int count=0;
        if(Pointer(portrait) && Try<TroopPortraitOffsets>(portrait,out var card) && card.Count is >0 and <=100000 &&
            Pointer(card.TroopRow))
        {
            data.Anchor(card.TroopRow);
            type=data.ByAddress(card.TroopRow);
            if(type!=null) count=card.Count;
        }
        return frames[address]=new(this,address){IsEmpty=type==null,TroopType=type,Count=count,Portrait=At(portrait)};
    }

    private StackEntry[] ReadSlots(IReadOnlyList<Element> cells)
    {
        if(cells is not {Count:8}) return null;
        var result=new StackEntry[8];
        for(int i=0;i<cells.Count;i++)
        {
            var frame=Frame(cells[i].Address);
            if(frame is {IsEmpty:false}) result[i]=new(frame.TroopType,frame.Count);
            else if(cells[i].ChildCount>=2 && frame.Portrait is {IsVisibleLocal:true})
                throw new InvalidDataException("Unresolved portrait in army slot "+(i+1));
        }
        return result;
    }

    private StackEntry[] ReserveEntries(Element list)
    {
        // The scrollbar can precede or follow the content grid.
        List<StackEntry> selected=null;
        bool empty=false;
        foreach(var group in list.Children)
        {
            if(group.ChildCount==0)
            {
                empty|=group.GetClientRect().Width>list.GetClientRect().Width/2;
                continue;
            }
            if(group.ChildCount>256) throw new InvalidDataException("Reserve grid too large");
            var cards=group.Children.Select(x=>Frame(x.Address)).ToArray();
            if(cards.Length==0 || cards.All(c=>c.IsEmpty)) continue;
            if(cards.Any(c=>c.IsEmpty)) throw new InvalidDataException("Reserve list is changing");
            selected??=new();
            selected.AddRange(cards.Select(x=>new StackEntry(x.TroopType,x.Count)));
            if(selected.Count>256) throw new InvalidDataException("Reserve list too large");
        }
        return selected?.ToArray()??(empty?[]:throw new InvalidDataException("Reserve grid unavailable"));
    }

    private bool ReserveSource(long source)
    {
        if(!Pointer(source) || Ui?.ConquerorsArmyWindow?.ReserveList is not {} list) return false;
        // A reserve portrait can have been enumerated in the previous callback.
        // Reconfirm membership before decoding a source pointer from a popup.
        long p=source;
        float* info=stackalloc float[2];
        for(int i=0;i<12 && Pointer(p);i++)
        {
            long parent=Host.Invoke(14,p,data:info);
            if(!Pointer(parent) || parent==p || info[1]==0) return false;
            if(parent==list.Address) return !Frame(source).IsEmpty;
            p=parent;
        }
        return false;
    }

    private ConquerorsConfirmationWindow Split(long address)
    {
        if(splits.TryGetValue(address,out var cached)) return cached;
        long source=Ptr(address+0x318);
        long panel=0,bar=0;
        SplitSliderOffsets slider=default;
        if(ReserveSource(source))
        {
            panel=Child(address,0);
            bar=Child(panel,0);
            if(!Pointer(bar) || !Try(bar,out slider) || slider.Max is <=0 or >100000 ||
                slider.Value<0 || slider.Value>slider.Max || Child(panel,1)==0)
                throw new InvalidDataException("Split dialog changed");
        }
        else source=0;
        return splits[address]=new(this,address){SourceFrame=At(source),SliderPanel=At(panel),Slider=At(bar),
            SliderValue=slider.Value,SliderMax=slider.Max};
    }
    public T Decode<T>(long element) where T:Element
    {
        Element decoded;
        if(typeof(T)==typeof(ConquerorsTroopFrame)) decoded=Frame(element);
        else if(typeof(T)==typeof(ConquerorsConfirmationWindow)) decoded=Split(element);
        else if(typeof(T)==typeof(ConquerorsMissionElement))
            decoded=new ConquerorsMissionElement(this,element){EnemyTroops=EnemyCards(EnemyGrid(element))};
        else throw new NotSupportedException(typeof(T).Name);
        return (T)decoded;
    }
}
