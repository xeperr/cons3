using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Reflection;
namespace Conquerors;

internal static unsafe class Adapters
{
    private static string log;
    [UnmanagedCallersOnly]
    private static long Fixture(nint context,int op,long a,long b,void* data,byte* text)
    {
        switch(op)
        {
            case 0: log=Marshal.PtrToStringUTF8((nint)text); return 1;
            case 7: *(float*)data=0.1f;return 1;
            case 24: case 25: case 2: case 12: case 16: return 1;
            case 10: return 12;
            case 13:
                var rect=(float*)data;
                rect[0]=10;rect[1]=20;rect[2]=30;rect[3]=40;return 1;
            case 17:
                if(a!=13) return 0;
                return Encoding.UTF8.GetBytes("TestArmy",new Span<byte>(data,(int)b));
            case 18: return 0;
            case 23:
                if(a!=12) return 0;
                *(long*)data=13;return 1;
            default:return -1;
        }
    }

    internal static void Run()
    {
        Host.Call=&Fixture;
        Host.Context=1;
        try
        {
            var d=new Diagnostics();
            typeof(Diagnostics).GetField("due",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(d,1L);
            d.Frame();
            if(log==null || !log.Contains("root/0 TestArmy (10,20) 30x40") || !log.Contains("name matches: 1"))
                throw new Exception("UI probe failed: "+log);
        }
        finally {Host.Context=0;Host.Call=null;}
        var dir=Path.Combine(AppContext.BaseDirectory,"fixture");
        Directory.CreateDirectory(dir);
        void Row(string table,string fields)=>File.WriteAllText(Path.Combine(dir,"Conquerors"+table+".json"),
            "[{\"_rid\":0,"+fields+"}]");
        Row("TroopTags","\"Id\":\"Ranged\"");
        Row("TroopResistances","\"Id\":\"ColdResistant\"");
        Row("TroopProperties","\"Id\":\"Sturdy\"");
        Row("TroopTypes","\"Name\":\"А\",\"TestKey\":11,\"TestPower\":10,\"TestProps\":[0],\"ConquerorsTroopTags\":[0],\"ConquerorsTroopResistances\":[0]");
        Row("Missions","\"Id\":\"M\",\"TestFortified\":true");
        Row("MissionEnemyTroops","\"ConquerorsMission\":0,\"ConquerorsTroopType\":0,\"TestCount\":12");
        GgpkTables Tables()=>GgpkTables.Load(dir,new("TestKey","TestPower","TestProps","TestFortified","TestCount"),
            new System.Collections.Generic.Dictionary<int,long>{{0,100}});
        var data=Tables();
        var unit=data.Types.GetByKey(11);
        var mission=data.Missions.EntriesList[0];
        if(!ReferenceEquals(unit,mission.TroopType) || mission.Count!=12 || !mission.Mission.Fortified ||
           unit.Tags[0].Id!="Ranged" || unit.Resistances[0].Id!="ColdResistant" || unit.Properties[0].Id!="Sturdy")
            throw new Exception("GGPK import failed");
        Row("MissionEnemyTroops","\"ConquerorsMission\":0,\"ConquerorsTroopType\":999,\"TestCount\":12");
        try {Tables();throw new Exception("Invalid reference accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS UI diagnostics + GGPK import and invalid reference (synthetic data)");
    }
}

