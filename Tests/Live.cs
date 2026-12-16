using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
namespace Conquerors;

// Independent byte layout. Only the SDK call boundary is emulated.
// This source is excluded from the shipping assembly.
public partial class Conquerors
{
    internal static unsafe class LiveFixture
    {
        private static readonly byte[] memory=new byte[4*1024*1024];
        private static readonly Dictionary<long,List<long>> children=new();
        private static readonly Dictionary<long,long> parents=new();
        private static readonly HashSet<long> hidden=new();
        private static long next=0x10000,root,states,table;
        private static bool markers;
        private static int markerResult=2;
        private static int scans,requests;
        private static bool delayRoot;
        private static float gridScale=23f/250;
        private static long totalLabel;
        private static string shown;
        private static int checks;
        private static long Allocate(int size=0x500)
        {
            long p=next;
            next+=(size+15)&~15;
            return p;
        }
        private static void Put<T>(long p,T value) where T:unmanaged =>
            MemoryMarshal.Write(memory.AsSpan((int)p),in value);
        private static long StringData(string s)
        {
            var bytes=Encoding.Unicode.GetBytes(s+"\0");
            long p=Allocate(bytes.Length+96);
            bytes.CopyTo(memory,(int)p);
            return p;
        }
        private static long ListData(long at,int count,int size)
        {
            long p=Allocate(count*size);
            Put(at,p);Put(at+8,p+count*size);Put(at+16,p+count*size);
            return p;
        }
        private static void Traits(long at,int[] indices,string[] values)
        {
            long p=Allocate(16*indices.Length);
            Put(at,(long)indices.Length);Put(at+8,p);
            foreach(int i in indices)
            {
                var item=Allocate(16);
                Put(p,item);Put(item,StringData(values[i]));
                p+=16;
            }
        }
        private static long Row(int index)=>table+index*310;
        private static void Dat()
        {
            table=Allocate(Balance.Rows.Length*310);
            for(int i=0;i<Balance.Rows.Length;i++)
            {
                long p=Row(i);
                var t=Balance.Rows[i];
                Put(p,StringData(t.Id));Put(p+24,t.Key);
                Put(p+29,StringData(i==0?"Азакский копьеметатель":t.Name));Put(p+77,t.Power);
                Traits(p+45,t.Props,Balance.Props);
                Traits(p+221,t.Tags,Balance.Tags);
                Traits(p+257,t.Resists,Balance.Resists);
            }
        }
        private static long At(long p,params int[] steps)
        {
            foreach(int i in steps)
            {
                if(!children.TryGetValue(p,out var list)) children[p]=list=new();
                while(list.Count<=i) list.Add(0);
                if(list[i]==0)
                {
                    list[i]=Allocate();
                    parents[list[i]]=p;
                }
                p=list[i];
            }
            return p;
        }
        private static void Texture(long p,string name)
        {
            string s="Art/2DArt/UIImages/InGame/Conquerors/"+name+".dds|linear";
            long resource=Allocate(64);
            Put(p+0x240,resource);Put(resource+8,StringData(s));
            Put(resource+24,(long)s.Length);Put(resource+32,(long)s.Length+8);
        }
        private static void Portrait(long frame,int row,int count)
        {
            long p=At(frame,0);
            Put(p+0x2d8,Row(row));Put(p+0x2e8,count);
            At(frame,1);
        }
        private static void Rule(long handler,string name)
        {
            long row=Allocate(64);
            Put(handler+0x38,row);Put(row,StringData(name));
        }
        private static void Army(long grid)
        {
            for(int i=0;i<8;i++) At(grid,i);
            Portrait(At(grid,0),0,17);
            Portrait(At(grid,7),3,9);
        }
        [UnmanagedCallersOnly]
        private static long Call(nint ctx,int op,long a,long b,void* data,byte* text)
        {
            requests++;
            var list=children.GetValueOrDefault(a);
            float* f=(float*)data;
            switch(op)
            {
                case 0:case 1:case 2:case 3:case 5:case 9:return 1;
                case 6:f[0]=1920;f[1]=1080;return 1;
                case 7:f[0]=gridScale;return 1;
                case 8:f[0]=0;return 1;
                case 10:
                    if(delayRoot) System.Threading.Thread.Sleep(28);
                    return root;
                case 11:return list!=null && b>=0 && b<list.Count?list[(int)b]:0;
                case 12:return hidden.Contains(a)?0:1;
                case 13:f[0]=30;f[1]=40;f[2]=80;f[3]=90;return 1;
                case 14:f[0]=list?.Count??0;f[1]=hidden.Contains(a)?0:1;return parents.GetValueOrDefault(a);
                case 15:
                    if(a<0x10000 || b<0 || a>memory.Length-b) return 0;
                    memory.AsSpan((int)a,(int)b).CopyTo(new Span<byte>(data,(int)b));
                    return 1;
                case 16:return Marshal.PtrToStringUTF8((nint)text)=="Game States"?states:0;
                case 19:return a==totalLabel?Encoding.UTF8.GetBytes(shown,new Span<byte>(data,(int)b)):0;
                case 23:
                    if(list==null) return 0;
                    if(list.Count>b) return -1;
                    for(int i=0;i<list.Count;i++) ((long*)data)[i]=list[i];
                    return list.Count;
                case 26:scans++;f[0]=300;f[1]=600;f[2]=700;f[3]=600;return markers?markerResult:0;
                case 27:markers=a!=0;return 1;
                default:return 0;
            }
        }
        private static void Check(bool success,string name)
        {
            if(!success) throw new Exception("Reader: "+name);
            checks++;
        }
        private static void Reject(PoeReader reader,string name)
        {
            try {reader.Capture();throw new Exception("Accepted "+name);}
            catch(InvalidDataException) {Check(reader.ServerData==null && reader.Camera==null && reader.Ui==null,name);}
        }
        internal static int Run()
        {
            Host.Call=&Call;
            Host.Context=1;
            try {Exercise();}
            finally {Host.Context=0;Host.Call=null;}
            Console.WriteLine($"PASS {checks} SDK reader checks (synthetic memory and UI)");
            return checks;
        }
        private static void Exercise()
        {
            Dat();
            root=Allocate(0x1100);states=Allocate();
            long gs=Allocate(),ig=Allocate(),area=Allocate(0x800),server=Allocate(0x3000);
            Put(states,gs);Put(gs+0x90,ig);Put(ig+0x308,root);Put(ig+0x290,area);Put(area+0x5c8,server);
            long handler=Allocate(),state=Allocate();
            Rule(handler,"ConquerorsManagementRules");
            Put(server+0x28c8,handler);
            long entry=ListData(handler+0x198,1,16);Put(entry+8,state);
            Put(state+16,(byte)Balance.Rows[0].Key);Put(state+17,17);
            Put(state+51,(byte)Balance.Rows[3].Key);Put(state+52,9);
            long reserve=ListData(state+56,1,24);Put(reserve,Row(0));Put(reserve+16,12);
            long map=At(root,10),selector=At(root,11);
            Put(root+0x7c8,map);Put(root+0xa10,selector);
            long panel=At(selector,0,0,1,0);
            long army=At(panel,0,0,1,1,1);
            Army(army);
            long frame=At(panel,1,1,1,0);
            Portrait(frame,0,12);
            long split=At(root,12),slider=At(split,0,0);At(split,0,1);
            Put(split+0x318,frame);Put(slider+0x36c,5);Put(slider+0x37c,12);
            long held=At(root,13,0);Portrait(held,0,5);
            long grid=At(map,15,0,0,0,1,0,0,3,0);
            totalLabel=At(map,15,0,0,0,1,0,0,2,0,0,2);
            long missionRow=Allocate();
            Put(At(map,15,0)+0x3f0,missionRow);
            Texture(grid,"CompositionEnemyBg");
            var reader=new PoeReader();
            var plugin=new Conquerors(AppContext.BaseDirectory,reader);
            Check(Balance.Rows.Length==137 && Balance.Rows.Select(x=>x.Key).Distinct().Count()==137,"catalog");
            Check(Balance.Maps.Length==53 && Balance.Maps.Count(m=>m.Fortified)==24 &&
                Balance.Maps.Sum(m=>m.Enemies.Length)==143,"missions");
            foreach(var mission in Balance.Maps.Where(m=>m.Enemies.Length!=0))
            {
                children[grid]=new();
                for(int i=0;i<8;i++) At(grid,i);
                foreach(var e in mission.Enemies) Portrait(At(grid,4*e.Row+e.Lane),e.Type,e.Count);
                Put(missionRow,StringData(mission.Id));Put(missionRow+40,(byte)(mission.Fortified?1:0));
                Put(missionRow+41,mission.RequiredPower);Put(missionRow+45,mission.Supplies);
                Put(missionRow+65,2);Put(missionRow+69,mission.Lanes);
                Put(missionRow+73,mission.Depth);Put(missionRow+77,mission.Width);
                Put(missionRow+81,mission.RowGap);Put(missionRow+85,mission.LaneGap);
                shown=mission.Enemies.Sum(e=>Balance.Rows[e.Type].Power*e.Count).ToString();
                if(mission.Index==9)
                {
                    Check(mission.RequiredPower==395 && mission.Supplies==200,"Arid Reservoir requirements");
                    Put(missionRow+41,719);Reject(reader,"power requirement mismatch");Put(missionRow+41,395);
                    shown="395";Reject(reader,"enemy total mismatch");shown="719";
                }
                reader.Capture();
                var management=reader.ServerData.Conquerors;
                Check(plugin.TryReadPreplan(null,management,out var slots,out var stock,out var enemies),"mission "+mission.Index);
                Check(slots.Length==2 && slots[0].Troop.Name=="Азакский копьеметатель" &&
                    slots[1].Slot==7 && slots[1].Count==9 && slots[0].Troop.Props.Contains("EffectiveGargantuan") &&
                    slots[0].Troop.Resist.Contains("FireVulnerable") && slots[0].Troop.Tags.Contains("Melee"),"troop fields");
                Check(stock.Length==2 && stock.Single(x=>x.Troop.Row==0).Count==29,"total including reserve");
                Check(enemies.Length==mission.Enemies.Length && mission.Enemies.All(e=>enemies.Any(s=>
                    s.Troop.Row==e.Type && s.Count==e.Count && s.Row==e.Row && s.Col==e.Lane)),"enemy cells");
                Check(plugin.IsSiege(enemies)==mission.Fortified,"siege "+mission.Index);
                if(mission.Index is 0 or 9 or 11)
                {
                    int power=enemies.Sum(e=>e.Troop.Power*e.Count);
                    // Arid Reservoir requires 395 power to enter. The seven stacks total 719.
                    Check(power==(mission.Index==0?96:mission.Index==9?719:409),"strength "+mission.Index+" got "+power);
                }
            }
            var portraits=plugin.ReservePortraits();
            Check(reader.Status.Contains("ruleset ID verified"),"management name");
            long unrelated=Allocate();
            Rule(unrelated,"ArenaPVPRules");
            Put(server+0x28c8,unrelated);Put(server+0x28d0,handler);
            reader.Capture();
            Check(reader.ServerData.Conquerors.Address==state,"named handler in paired entries");
            Put(server+0x28d0,0L);
            reader.Capture();
            Check(reader.Status.StartsWith("Army UI"),"unrelated rule ignored");
            Put(server+0x28c8,handler);Put(handler+0x38,0L);reader.Capture();
            Check(reader.Status.Contains("cards matched"),"unavailable rule requires card validation");
            Check(portraits.Count==1 && portraits[0].Count==12 && portraits[0].Frame==frame,"reserve");
            Check(plugin.ReadSplitWindow(portraits) is {Value:5,Max:12,Confirm.Width:80},"split");
            Put(split+0x318,held);reader.Capture();
            Check(reader.Decode<ConquerorsConfirmationWindow>(split).SourceFrame==null,"split rejects unrelated portrait");
            Put(split+0x318,frame);reader.Capture();
            Check(plugin.ReadSplitWindow(portraits) is {Value:5,Max:12},"split survives recapture");
            Check(plugin.ReadHeldSquad() is {Count:5},"held");
            Put(slider+0x36c,13);reader.Capture();
            try {plugin.ReadSplitWindow(plugin.ReservePortraits());throw new Exception("Invalid split accepted");}
            catch(InvalidDataException){Check(true,"invalid split");}
            Put(slider+0x36c,5);
            Put(state+17,16);Reject(reader,"changed army");Put(state+17,17);
            Put(server+0x28c8,0L);
            reader.Capture();
            Check(reader.Status.StartsWith("Army UI") && reader.ServerData.Conquerors.Reserves.Single().Count==12,"UI fallback");
            Put(server+0x28c8,handler);
            hidden.UnionWith([map,selector,split,parents[held]]);
            Put(gs+0x90,0L);Put(gs+0xb0,ig);
            reader.Reset();
            long setup=At(root,119),start=At(setup,1),bar=At(setup,5),troops=At(bar,0);
            Texture(start,"StartBattleButtonBg");Texture(bar,"TownCompositionFrame");Texture(troops,"CompositionBg");
            Army(troops);At(setup,5,1,0,0,0);
            long rules=Allocate();Put(server+0x28c0,rules);
            Rule(rules,"ConquerorsBattleRules");
            long types=ListData(rules+0x1d0,137,104);
            long placed=ListData(rules+0x228,1,40);
            Put(placed,(byte)1);Put(placed+8,types+3*104);Put(placed+16,9);Put(placed+22,(byte)7);
            long wd=Allocate(0x800),camera=wd+0xa0,secondary=Allocate(),vt=Allocate();
            Put(ig+0x328,wd);Put(camera,vt);Put(camera+0x3c0,secondary);Put(secondary,vt);
            var matrix=Matrix4x4.CreateScale(.00005f);
            Put(secondary+0xf0,matrix);
            long enemy=0;
            Check(Math.Abs(Host.GridScale-0.092f)<1e-6f,"legacy scale");
            gridScale=10.8696f;
            Check(Math.Abs(Host.GridScale-0.092f)<1e-6f,"v409 scale");
            foreach(int index in new[]{0,3,4,11})
            {
                var m=Balance.Maps[index];
                Put(rules+0x1e8,2);Put(rules+0x1ec,m.Lanes);
                Put(rules+0x1f0,index==0?0:m.Depth);Put(rules+0x1f4,m.Width);
                Put(rules+0x1f8,24);Put(rules+0x1fc,14);
                Put(rules+0x291,(byte)1);Put(rules+0x292,(byte)(m.Fortified?1:0));
                enemy=ListData(rules+0x240,m.Enemies.Length,40);
                int i=0;
                foreach(var e in m.Enemies)
                {
                    long pos=enemy+40*i++;
                    Put(pos,(byte)e.Row);Put(pos+1,(byte)e.Lane);
                    Put(pos+8,types+104*e.Type);Put(pos+16,e.Count);
                }
                if(index==0)
                {
                    markerResult=0;
                    Reject(reader,"delayed marker");
                    Check(markers && reader.Status.Contains("not found"),"still subscribed");
                    markerResult=-2;
                    Reject(reader,"conflicting positions");
                    Check(reader.Status.Contains("conflicting"),"ambiguity diagnostic");
                    markerResult=2;
                }
                reader.Capture();
                var b=reader.ServerData.ConquerorsBattle;
                Check(plugin.TryReadState(b,reader.ServerData.Conquerors,out var s),"state");
                Check(s.Enemy.Length==m.Enemies.Length && s.Placed.Single().Slot==7 && s.Placed[0].Troop.Row==3,"placements");
                Check(b.CellSize==new Vector2(m.Depth,m.Width) && b.Lanes==m.Lanes,"dimensions");
                Check(b.CellCenter(false,1,0).X==300-m.Depth/2f && b.CellCenter(true,1,0).X==700+m.Depth/2f,"markers");
                Check((s.Blocked==new Zone(0,1))==m.Fortified,"siege cell");
                Check(reader.Camera.Project(new(10000,0,0))==new Vector2(1440,540),"secondary camera");
                var projected=reader.Camera.Project(new Vector3(new Vector2(300,600)/Host.GridScale,0));
                Check(Vector2.Distance(projected,new Vector2(1116.52f,363.91f))<.02f,"v409 projected marker");
                var result=Solve(s,false,false);
                Check(result.Items.Count>0 && result.Items.All(a=>a.Zone!=s.Blocked && a.Zone.Col<m.Lanes),"legal solution");
            }
            Check(plugin.Catapult()!=null && SiegePlaced(plugin.Catapult()),"catapult tick");
            Check(!markers && scans==3,"release wide scan after acquiring marker");
            Check(reader.Status.Contains("BattleRules ID verified"),"battle name");
            Rule(rules,"ArenaPVPRules");Reject(reader,"unrelated battle rules");Rule(rules,"ConquerorsBattleRules");
            Put(secondary,vt+8);Reject(reader,"bad camera");Put(secondary,vt);
            gridScale=0;Reject(reader,"invalid grid conversion");gridScale=23f/250;
            Put(enemy+1,(byte)4);Reject(reader,"bad lane");Put(enemy+1,(byte)0);
            Put(enemy+8,types+1);Reject(reader,"unaligned type");
            Put(enemy+8,types+104*Balance.Maps[11].Enemies[0].Type);
            Put(server+0x28c8,0L);
            children[At(troops,7)]=new();
            reader.Capture();
            Check(reader.Status.StartsWith("Battle UI") && reader.ServerData.Conquerors.Army[7].Count==9,"battle UI fallback");
            plugin.Event(1);Check(plugin._state!=null,"entry to battle");
            Put(secondary,vt+8);plugin.Event(1);
            Check(plugin._state==null && plugin._preplan==null && reader.Camera==null,"stale frame cleared");
            Put(secondary,vt);
            plugin.Event(1);Check(plugin._state==null,"no input from stale snapshot during retry");
            plugin.retryAt=0;plugin.Event(1);Check(plugin._state!=null,"recovery");
            reader.Reset();
            markerResult=0;
            int before=scans;
            plugin.Event(1);
            Check(plugin._state==null && scans==before+1 && markers,"missing marker starts backoff");
            int after=requests;
            for(int i=0;i<120;i++) plugin.Event(1);
            Check(scans==before+1 && requests-after==360,"only PID, area and in-game checked during backoff");
            plugin.retryAt=0;
            markerResult=-3;
            plugin.Event(1);
            Check(plugin._state==null && reader.Status.Contains("scan timed out"),"interrupted scan rejected");
            markerResult=2;
            plugin.retryAt=0;
            plugin.Event(1);
            Check(plugin._state!=null && !markers,"recover and drop full scan");
            delayRoot=true;
            plugin.Event(1);
            delayRoot=false;
            Check(plugin._state==null && plugin.timeouts>0 && Host.Deadline==0 && reader.Ui==null,"stop on slow SDK callback");
            Check(reader.Slowest=="roots","slow stage identified");
            plugin.retryAt=0;
            plugin.Event(1);
            Check(plugin._state!=null,"recover after slow callback");
            before=scans;
            after=requests;
            for(int i=0;i<120;i++) plugin.Event(1);
            Check(scans==before && plugin._state!=null && !markers,"no rescan for 120 stable frames");
            Console.WriteLine($"120 stable frames: {requests-after} SDK calls, {scans-before} entity scans (synthetic host)");
            reader.Reset();Check(!markers,"release marker subscription");
            markerResult=0;
            Reject(reader,"no coordinates from SDK");
            var manual=reader.Manual;
            Check(manual.Available && !manual.Active,"validated board offers calibration");
            for(int i=0;i<3;i++){plugin.retryAt=0; plugin.Event(1);}
            Check(manual.Active && !manual.Ready && plugin.retryAt==0,"missing marker activates guided setup");
            plugin.Event(1);
            Check(plugin._state!=null && !markers && manual.Status.Contains("not found"),"solve after fallback without scanning again");
            var manualField=reader.ServerData.ConquerorsBattle;
            Check(!markers && reader.Camera==null && plugin.TryReadState(manualField,reader.ServerData.Conquerors,out _),
                "read formation without camera or marker");
            Check(!manual.Ready && !plugin.ZonePoints(new(0,0),manualField).Any(),"no clicks before calibration");
            var buttonRect=new RectangleF(40,40,80,80);
            Check(!manual.Add(new(60,80),buttonRect,null,null) && !manual.Add(new(-1,500),buttonRect,null,null),
                "reject battle button and outside points");
            for(int row=0;row<2;row++)
            for(int lane=0;lane<manualField.Lanes;lane++)
            {
                var point=new Vector2(350+230*lane+110*row,400+160*lane-80*row);
                Check(manual.Add(point,buttonRect,null,null),"record center");
                Check(!manual.Add(point,buttonRect,null,null),"reject repeat");
                if(row==0 && lane==0) Check(!manual.Add(new(200,350),buttonRect,null,null),"reject reversed lanes");
            }
            reader.Capture();
            Check(manual.Ready && plugin.ZonePoints(new(1,2),manualField).Single()==new Vector2(920,640),
                "manual front lane point retained");
            manual.Bind(rules,setup,manualField.Lanes,manualField.CellSize,new Vector2(1280,720));
            Check(!manual.Active && !manual.Ready && !manual.Get(new(1,2),out _),"invalidate on resize");
            manual.Start();
            reader.Reset();
            Check(!manual.Active && !manual.Available,"manual data cleared on area change");
            manual.Bind(rules,setup,4,new(30,60),new(1920,1080));
            Check(manual.Unavailable("PlacementMarkerPlayer invalid coordinates"),"invalid position selects fallback immediately");
            var centers=Enumerable.Range(0,8).Select(i=>OutlineGrid.Estimate(new(1920,1080),4,i)).ToArray();
            Check(!manual.Get(new(1,1),out _),"estimated guide cannot be clicked");
            Check(!manual.Apply(centers[..7],buttonRect,null,null),"incomplete detection");
            var last=centers[7];
            var overlap=new RectangleF(last.X-5,last.Y-5,10,10);
            Check(!manual.Apply(centers,buttonRect,overlap,null) && !manual.Ready,"reject obscured grid atomically");
            Check(manual.Apply(centers,buttonRect,null,null) && manual.Get(new(1,3),out var front) && front==last,
                "all eight detected points in rear and front order");
            manual.Start();
            Check(!manual.Get(new(1,3),out _) && manual.Add(centers[0],buttonRect,null,null)
                && !manual.Apply(centers,buttonRect,null,null),"restart discards old points and protects partial manual input");
            reader.Reset();
            markerResult=2;
            Put(Row(15)+24,999);Reject(reader,"DAT key mismatch");
        }
    }
}
