using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;

namespace Conquerors;

// Development-only readout. Does not record game text, pointer values or screenshots.
internal unsafe class Diagnostics
{
    private string result="";
    private long due;
    internal void Cancel()=>due=0;
    internal void Draw()
    {
        if(Host.Invoke(44,text:"Test POEFixer data in 5 s")==1) due=Environment.TickCount64+5000;
        Host.Invoke(45,text:due!=0?"Open an army, mission or deployment panel now.":result);
    }
    internal void Frame(string status=null)
    {
        if(due==0 || Environment.TickCount64<due) return;
        due=0;
        if(!Host.InGame){result="Game is not attached or not in game.";return;}
        var sb=new StringBuilder();
        if(!string.IsNullOrEmpty(status)) sb.AppendLine(status);
        try
        {
            var root=Host.Invoke(10);
            sb.AppendLine($"UI root: {root>0}, game states: {Host.Invoke(16,text:"Game States")>0}, file root: {Host.Invoke(16,text:"File Root")>0}");
            sb.AppendLine($"Control names: {Host.Invoke(24)==1}, search: {Host.Invoke(25)==1}, grid scale: {Host.RawScale:G6}");
            var seen=new HashSet<long>();
            var queue=new Queue<(long Address,string Path,int Depth)>();
            if(root>0) queue.Enqueue((root,"root",0));
            int rects=0,named=0,matches=0;
            var found=new List<string>();
            float* rect=stackalloc float[4];
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            long* children=stackalloc long[1024];
            bool truncated=false;
            while(queue.TryDequeue(out var item))
            {
                if(seen.Count>=4000 || System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds>=4){truncated=true;break;}
                long address=item.Address;
                if(address<=0 || !seen.Add(address) || Host.Invoke(12,address)!=1) continue;
                var control=Host.Text(17,address);

                if(control.Length>0) named++;
                bool valid=Host.Invoke(13,address,data:rect)==1 && rect[2]>0 && rect[3]>0;
                if(valid) rects++;
                string label=control.Trim();
                if(new[]{"conquer","army","troop","mission","battle","catapult","reserve"}.Any(s=>label.Contains(s,StringComparison.OrdinalIgnoreCase)))
                {
                    matches++;
                    if(found.Count<20) found.Add($"{item.Path} {label[..Math.Min(100,label.Length)]} "+
                        (valid?$"({rect[0]:0},{rect[1]:0}) {rect[2]:0}x{rect[3]:0}":"no rect"));
                }
                if(item.Depth>=32){truncated=true;continue;}
                int n=(int)Host.Invoke(23,address,1024,children);
                if(n<0){truncated=true;continue;}
                for(int i=0;i<n;i++) queue.Enqueue((children[i],item.Path+"/"+i,item.Depth+1));
            }
            sb.AppendLine($"Visited: {seen.Count}, named: {named}, rects: {rects}, name matches: {matches}, truncated: {truncated}");
            foreach(var item in found) sb.AppendLine(item);
            sb.Append("Check troop counts and projected cells against the game.");
        }
        catch(Exception e){sb.AppendLine(e.Message);}
        result=sb.ToString();
        Host.Invoke(0,text:result);
    }
}


