using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;

namespace Conquerors;

public class Setting<T>(T initial)
{
    private T current=initial;
    public T Value
    {
        get=>current;
        set
        {
            if(Equals(current,value)) return;
            current=value;
            OnValueChanged?.Invoke(value);
        }
    }
    internal Action<T> OnValueChanged;
    public static implicit operator T(Setting<T> s)=>s.Value;
}
public sealed class Hotkey : Setting<Keys>
{
    public Hotkey():base(Keys.None){}
    private bool down;
    internal bool PressedOnce()
    {
        bool now=Input.GetKeyState(Value);
        bool fired=now && !down;
        down=now;
        return fired && Host.Foreground;
    }
}

public sealed class ConquerorsSettings
{
    public Setting<bool> Enable {get;}=new(true);
    public Setting<string> Goal {get;}=new("Surest win");
    public Setting<bool> KeepLines {get;}=new(true);
    public Setting<Color> NumberColor {get;}=new(Color.White);
    public Setting<Color> CorrectColor {get;}=new(Color.Lime);
    public Setting<Color> HeldColor {get;}=new(Color.Orange);
    public Setting<int> NumberSize {get;}=new(70);
    public Setting<int> LineThickness {get;}=new(6);
    public Hotkey AutomateHotkey {get;}=new();
    public Setting<bool> ShowBreakdown {get;}=new(false);
    public Setting<bool> DebugCells {get;}=new(false);

    private sealed record Values(bool Enable,string Goal,bool KeepLines,int NumberColor,int CorrectColor,
        int HeldColor,int NumberSize,int LineThickness,Keys AutomateHotkey,bool ShowBreakdown,bool DebugCells);

    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var v=new Values(Enable,Goal,KeepLines,NumberColor.Value.ToArgb(),CorrectColor.Value.ToArgb(),
            HeldColor.Value.ToArgb(),NumberSize,LineThickness,AutomateHotkey.Value,ShowBreakdown,DebugCells);
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(v,new JsonSerializerOptions{WriteIndented=true}));
        File.Move(path+".tmp",path,true);
    }
    internal void Load(string path)
    {
        if(!File.Exists(path)) return;
        var v=JsonSerializer.Deserialize<Values>(File.ReadAllText(path));
        if(v==null || v.Goal is not ("Surest win" or "Fewest losses") || v.NumberSize is <30 or >100 ||
            v.LineThickness is <1 or >15 || (uint)v.AutomateHotkey>254)
            throw new InvalidDataException("Invalid settings");
        Enable.Value=v.Enable;
        Goal.Value=v.Goal;
        KeepLines.Value=v.KeepLines;
        NumberColor.Value=Color.FromArgb(v.NumberColor);
        CorrectColor.Value=Color.FromArgb(v.CorrectColor);
        HeldColor.Value=Color.FromArgb(v.HeldColor);
        NumberSize.Value=v.NumberSize;
        LineThickness.Value=v.LineThickness;
        AutomateHotkey.Value=v.AutomateHotkey;
        ShowBreakdown.Value=v.ShowBreakdown;
        DebugCells.Value=v.DebugCells;
    }

    private bool capture;
    private static unsafe void Pick(string label,Setting<Color> node)
    {
        var c=node.Value;
        float* v=stackalloc float[4]{c.R/255f,c.G/255f,c.B/255f,c.A/255f};
        if(Host.Invoke(42,data:v,text:label)==1)
        {
            static int Byte(float x)=>Math.Clamp((int)MathF.Round(x*255),0,255);
            node.Value=Color.FromArgb(Byte(v[3]),Byte(v[0]),Byte(v[1]),Byte(v[2]));
        }
    }
    private static unsafe void Check(string label,Setting<bool> node)=>node.Value=Host.Invoke(40,node.Value?1:0,text:label)==1;
    private static unsafe void Range(string label,Setting<int> node,int min,int max)
    {
        float* bounds=stackalloc float[2]{min,max};
        node.Value=(int)Host.Invoke(41,node.Value,data:bounds,text:label);
    }
    internal unsafe void Draw()
    {
        Check("Enable",Enable);
        Goal.Value=Host.Invoke(43,Goal.Value=="Fewest losses"?1:0,text:"Goal")==1?"Fewest losses":"Surest win";
        Check("Melee in front, ranged in rear",KeepLines);
        Pick("Number color",NumberColor);
        Pick("Correct color",CorrectColor);
        Pick("Held color",HeldColor);
        Range("Number size",NumberSize,30,100);
        Range("Line thickness",LineThickness,1,15);
        if(Host.Invoke(44,text:"Automate placement hotkey  "+(capture?"Press key (Esc clears)":AutomateHotkey.Value.ToString())+"###hotkey")==1)
            capture=true;
        else if(capture)
        {
            for(int i=1;i<=254;i++)
            {
                if(!Input.GetKeyState((Keys)i)) continue;
                AutomateHotkey.Value=(Keys)i==Keys.Escape?Keys.None:(Keys)i;
                capture=false;
                break;
            }
        }
        Check("Show score breakdown",ShowBreakdown);
        Check("Debug: draw projected grid cells with coordinates",DebugCells);
    }
}
