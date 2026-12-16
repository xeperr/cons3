using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using System.Numerics;
using System.Collections.Generic;
namespace Conquerors;

internal static class Compare
{
    static int checks;
    static void Check(bool predicate,string title)
    {
        if(!predicate) throw new Exception(title);
        checks++;
    }
    static T Both<T>(string method,Func<T,T,bool> equal,params object[] args)
    {
        T Call(Type t)=>(T)t.GetMethod(method,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
        var expected=Call(typeof(Reference));
        var actual=Call(typeof(Conquerors));
        Check(equal(expected,actual),method);
        return actual;
    }
    static void Main()
    {
        Adapters.Run();
        checks+=Conquerors.LiveFixture.Run();
        var refs=typeof(Conquerors).Assembly.GetReferencedAssemblies();
        Check(!refs.Any(x=>x.Name.Contains("ExileCore")||x.Name.Contains("GameOffsets")),"dependencies");
        var rng=new Random(41227);
        string[] properties={"Sturdy","DazeRanged","Grounded","DamageLightning","Vampiric","Motivating","Intangible",
            "Unleashed","Healing","AlliesIntangible","SiphoningShot","Unstoppable","ArmourBreaking","TargetsBackLine",
            "EmpowersMeleeWithFire","DamageCold","DamageFire","BlocksRanged","BuffsAllies","MotivatingPercent",
            "EffectiveBeasts","Rebirth","DazesFrontline","EmpowersWithLightning","HitsTwice","BuffAlliedLife"};
        Squad Make(int id,int slot,int r,int c)
        {
            var troop=new Troop(id,100+id,"Troop"+id,rng.Next(1,70),id%2==0?["Ranged"]:["Beast"],
                [id%2==0?"ColdVulnerable":"PhysicalResistant","LightningResistant"],
                [..properties.Where(_=>rng.Next(5)==0)]);
            return new(troop,rng.Next(1,18),slot,r,c);
        }
        for(int i=0;i<32;i++)
        {
            int lanes=i%4+1;
            var army=Enumerable.Range(0,1+i%5).Select(x=>Make(x,x,-1,-1)).ToArray();
            var enemy=Enumerable.Range(0,lanes).Select(x=>Make(x+16,-1,x%2,x)).ToArray();
            var battle=new ConquerorsBattle(1,2,lanes,null,Vector2.One,new Vector2[2,2,lanes],[],[]);
            var state=new BattleState(army,enemy,[army[0] with {Row=0,Col=0}],i%3==0?new Zone(1,0):null,battle);
            foreach(bool lines in new[]{true,false})
            foreach(bool losses in new[]{true,false})
                Both<Solution>("Solve",(a,b)=>a.Score==b.Score && a.Items.SequenceEqual(b.Items) && a.BenchedSlots.SequenceEqual(b.BenchedSlots),state,losses,lines);
        }
        Console.WriteLine("PASS 128 Solve comparisons");
        var stock=new[]{Make(0,-1,-1,-1) with {Count=2},Make(1,-1,-1,-1) with {Count=3},Make(2,-1,-1,-1) with {Count=1}};
        var foes=new[]{Make(16,-1,1,1),Make(17,-1,0,2)};
        foreach(bool siege in new[]{false,true})
        foreach(bool lines in new[]{false,true})
        {
            var chosen=Both<Squad[]>("Choose",(a,b)=>a.SequenceEqual(b),stock,foes,lines,siege,CancellationToken.None);
            var slots=Both<int[]>("AssignSlots",(a,b)=>a.SequenceEqual(b),chosen,Array.Empty<Squad>(),null,lines);
            Both<int[]>("AssignSlots",(a,b)=>a.SequenceEqual(b),chosen,chosen.Select((s,i)=>s with{Slot=slots[i]}).ToArray(),slots,lines);
            Check(slots.Distinct().Count()==slots.Length,"unique slots");
        }
        Console.WriteLine("PASS 4 Choose and 8 AssignSlots comparisons");
        var settings=new ConquerorsSettings();
        Check(settings.Enable && settings.Goal.Value=="Surest win" && settings.KeepLines && settings.NumberColor.Value==Color.White &&
            settings.CorrectColor.Value==Color.Lime && settings.HeldColor.Value==Color.Orange && settings.NumberSize.Value==70 &&
            settings.LineThickness.Value==6 && settings.AutomateHotkey.Value==Keys.None && !settings.ShowBreakdown && !settings.DebugCells,"defaults");
        var file=Path.Combine(AppContext.BaseDirectory,"Тест","settings.json");
        settings.AutomateHotkey.Value=Keys.F7; settings.NumberColor.Value=Color.FromArgb(22,33,44,55);
        settings.KeepLines.Value=false;settings.Goal.Value="Fewest losses";settings.Save(file);
        var read=new ConquerorsSettings();read.Load(file);
        Check(read.AutomateHotkey.Value==Keys.F7 && read.NumberColor.Value.ToArgb()==settings.NumberColor.Value.ToArgb() &&
            !read.KeepLines && read.Goal.Value=="Fewest losses","roundtrip");
        var frames=new Frames();
        int n=0,thread=Environment.CurrentManagedThreadId;
        async Task Run(){await frames.Next();n++;await frames.Next();n++;}
        var task=Run(); Check(n==0,"pending"); frames.Pump();Check(n==1,"first frame");frames.Pump();
        Check(task.IsCompletedSuccessfully && n==2 && thread==Environment.CurrentManagedThreadId,"second frame");
        var dropped=Run();frames.Reset();frames.Pump();Check(n==2,"released");
        Console.WriteLine($"PASS {checks} total checks");
    }
}

