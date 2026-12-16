using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Numerics;
using static Conquerors.ConquerorsOffsets;

namespace Conquerors;

internal static unsafe class LiveMemory
{
    internal static bool Pointer(long p)=>p>=0x10000 && p<0x0000800000000000;
    internal static bool Try<T>(long p,out T value) where T:unmanaged
    {
        T t=default;
        bool ok=Pointer(p) && Host.Invoke(15,p,sizeof(T),&t)==1;
        value=t;
        return ok;
    }
    internal static long Ptr(long p)=>Try<long>(p,out var v) && Pointer(v) ? v : 0;
    internal static T[] ReadArray<T>(long p,int count,int maximum) where T:unmanaged
    {
        if(count<0 || count>maximum || (count!=0 && !Pointer(p))) throw new InvalidDataException("Invalid array bounds");
        if(count==0) return [];
        var result=new T[count];
        fixed(T* b=result)
            if(Host.Invoke(15,p,checked(count*sizeof(T)),b)!=1) throw new IOException("Incomplete game data");
        return result;
    }
    internal static T[] Vector<T>(StdVector v,int max) where T:unmanaged
    {
        long size=checked(v.Last-v.First);
        if(size<0 || size%sizeof(T)!=0 || size>(long)max*sizeof(T) || (v.End!=0 && v.End<v.Last))
            throw new InvalidDataException("Invalid "+typeof(T).Name+" vector");
        return ReadArray<T>(v.First,(int)(size/sizeof(T)),max);
    }
    internal static string Unicode(long p,int max=192)
    {
        if(!Pointer(p)) return "";
        char* buf=stackalloc char[max];
        for(int i=0;i<max;)
        {
            long pos=p+i*2;
            int n=Math.Min(Math.Min(48,max-i),(int)(4096-(pos&4095))/2);
            if(n<=0 || Host.Invoke(15,pos,n*2,buf+i)!=1) return "";
            for(int j=0;j<n;j++,i++)
                if(buf[i]==0) return new string(buf,0,i);
        }
        return "";
    }
    internal static string StdString(long p)
    {
        if(!Pointer(p) || !Try<long>(p+16,out var n) || n<=0 || n>=512 ||
            !Try<long>(p+24,out var cap) || cap<n || cap>32768) return "";
        var text=Unicode(cap<8?p:Ptr(p),checked((int)n+1));
        return text.Length==n?text:"";
    }
}

// One catalog per zone. The integer on an army card is a Key; placements instead
// reference the row number in the ordered type-info table.
internal sealed class LiveTables
{
    private readonly Dictionary<int,int> rowForKey=Balance.Rows.Select((t,i)=>(t.Key,i)).ToDictionary(t=>t.Key,t=>t.i);
    private readonly Dictionary<long,Tag> tags=new();
    private readonly HashSet<int> loaded=new();
    internal TroopTable Troops {get; private set;}
    private MissionTable missions;
    internal MissionTable Missions=>missions??=BuildMissions();
    internal long First {get; private set;}
    internal int LiveCount=>loaded.Count;

    internal LiveTables()
    {
        static Tag[] Select(int[] indices,string[] values)=>indices.Select(i=>new Tag(values[i])).ToArray();
        Troops=new(Balance.Rows.Select(row=>new ConquerorsTroopType(0,row.Key,row.Name,row.Power,
            Select(row.Tags,Balance.Tags),Select(row.Resists,Balance.Resists),Select(row.Props,Balance.Props))).ToList());
    }
    private MissionTable BuildMissions()
    {
        var entries=new List<ConquerorsMissionEnemyTroop>();
        foreach(var map in Balance.Maps)
        {
            var mission=new Mission(map.Id,map.Fortified);
            foreach(var e in map.Enemies) entries.Add(new(mission,Troops.EntriesList[e.Type],e.Count));
        }
        return new(entries);
    }
    internal void Anchor(long p)
    {
        if(First!=0 || !LiveMemory.Pointer(p) || !LiveMemory.Try<TroopTypeRowOffsets>(p,out var row) ||
            !rowForKey.TryGetValue(row.Id,out int i)) return;
        var start=p-(long)i*TroopTypeRowOffsets.Stride;
        if(!LiveMemory.Pointer(start) || row.Power<=0 || LiveMemory.Unicode(LiveMemory.Ptr(p))!=Balance.Rows[i].Id) return;
        // Check the whole key sequence in one bulk read. Never accept a guessed row index.
        var block=LiveMemory.ReadArray<TroopTypeRowOffsets>(start,Balance.Rows.Length,1000);
        if(block.Where((r,j)=>r.Id!=Balance.Rows[j].Key || r.Power<=0).Any())
            throw new InvalidDataException("ConquerorsTroopTypes has changed; verify table order");
        First=start;
        Troops=new(Troops.EntriesList.Select((t,j)=>t with{Address=start+j*TroopTypeRowOffsets.Stride}).ToList());
        missions=null;
    }
    private Tag[] Refs(DatArrayOffsets list)
    {
        var refs=LiveMemory.ReadArray<DatRefOffsets>(list.Data,checked((int)list.Count),32);
        var values=new Tag[refs.Length];
        for(int j=0;j<refs.Length;j++)
        {
            var p=refs[j].Row;
            if(!tags.TryGetValue(p,out Tag tag))
            {
                string id=LiveMemory.Unicode(LiveMemory.Ptr(p));
                if(id.Length==0) throw new InvalidDataException("Invalid troop trait");
                tags[p]=tag=new(id);
            }
            values[j]=tag;
        }
        return values;
    }
    internal ConquerorsTroopType ByRow(int index)
    {
        if((uint)index>=Troops.EntriesList.Count) throw new InvalidDataException("Invalid troop row");
        var t=Troops.EntriesList[index];
        if(First==0 || loaded.Contains(index)) return t;
        var row=Host.Read<TroopTypeRowOffsets>(t.Address);
        string name=LiveMemory.Unicode(row.Name);
        if(row.Id!=t.Key || row.Power<=0 || name.Length==0 ||
            LiveMemory.Unicode(LiveMemory.Ptr(t.Address))!=Balance.Rows[index].Id)
            throw new InvalidDataException("Inconsistent troop row "+index);
        t=new(t.Address,row.Id,name,row.Power,Refs(row.Tags),Refs(row.Resistances),Refs(row.Properties));
        Troops.Replace(index,t);
        missions=null;
        loaded.Add(index);
        return t;
    }
    internal ConquerorsTroopType ByKey(int key)=>rowForKey.TryGetValue(key,out int index)?ByRow(index):
        throw new InvalidDataException("Unknown army key "+key);
    internal ConquerorsTroopType ByAddress(long p)
    {
        if(First==0 || p<First) return null;
        long diff=p-First;
        if(diff%TroopTypeRowOffsets.Stride!=0 || diff/TroopTypeRowOffsets.Stride>=Balance.Rows.Length) return null;
        return ByRow((int)(diff/TroopTypeRowOffsets.Stride));
    }
}
