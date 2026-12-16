using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Conquerors;

// GGPKExplorer/core/DatExport.cpp emits ordered JSON rows with _rid,
// named fields and Col<number> for unnamed columns. Never infer the
// meaning of an unnamed field from a value or its storage width.
internal sealed record VerifiedColumns(string Key,string Power,string Properties,string Fortified,string Count);
internal sealed record GgpkTables(TroopTable Types,MissionTable Missions)
{
    internal static GgpkTables Load(string folder,VerifiedColumns columns,IReadOnlyDictionary<int,long> rowAddresses)
    {
        JsonElement[] Rows(string suffix)
        {
            string path=Path.Combine(folder,"Conquerors"+suffix+".json");
            var rows=JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(path));
            if(rows is not {Length:>0} || rows.Where((row,i)=>row.GetProperty("_rid").GetInt32()!=i).Any())
                throw new InvalidDataException("Expected full JSON table in row order: "+suffix);
            return rows;
        }
        static string Text(JsonElement row,string key)=>row.GetProperty(key).GetString()??
            throw new InvalidDataException("Missing "+key);
        static int Number(JsonElement row,string key)=>row.GetProperty(key).GetInt32();
        static T Foreign<T>(T[] rows,int id)=>id>=0 && id<rows.Length ? rows[id] :
            throw new InvalidDataException("Bad foreign row "+id);
        static Tag[] Resolve(JsonElement row,string field,Tag[] table)=>
            row.GetProperty(field).EnumerateArray().Where(x=>x.ValueKind!=JsonValueKind.Null)
                .Select(x=>Foreign(table,x.GetInt32())).ToArray();
        Tag[] Ids(string table)=>Rows(table).Select(x=>new Tag(Text(x,"Id"))).ToArray();
        var tags=Ids("TroopTags");
        var resist=Ids("TroopResistances");
        var props=Ids("TroopProperties");
        var seen=new HashSet<long>();
        var units=Rows("TroopTypes").Select((row,index)=>
        {
            if(!rowAddresses.TryGetValue(index,out long address) || address<=0 || !seen.Add(address))
                throw new InvalidDataException("Missing or duplicate live troop row address");
            return new ConquerorsTroopType(address,Number(row,columns.Key),Text(row,"Name"),Number(row,columns.Power),
                Resolve(row,"ConquerorsTroopTags",tags),Resolve(row,"ConquerorsTroopResistances",resist),
                Resolve(row,columns.Properties,props));
        }).ToArray();
        var missions=Rows("Missions").Select(row=>new Mission(Text(row,"Id"),row.GetProperty(columns.Fortified).GetBoolean())).ToArray();
        var enemies=Rows("MissionEnemyTroops").Select(row=>new ConquerorsMissionEnemyTroop(
            Foreign(missions,Number(row,"ConquerorsMission")),
            Foreign(units,Number(row,"ConquerorsTroopType")),Number(row,columns.Count))).ToList();
        return new(new TroopTable([..units]),new MissionTable(enemies));
    }
}
