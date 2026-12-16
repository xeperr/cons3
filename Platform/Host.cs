using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Runtime.CompilerServices;

namespace Conquerors;

internal static unsafe class Host
{
    [ThreadStatic] internal static delegate* unmanaged<nint,int,long,long,void*,byte*,long> Call;
    [ThreadStatic] internal static nint Context;
    // Only the synchronous overlay callback has a deadline. Cleanup, logging
    // and subscription release must still work when a frame is cancelled.
    [ThreadStatic] internal static long Deadline;
    internal static void CheckTime()
    {
        if(Deadline!=0 && Stopwatch.GetTimestamp()>=Deadline)
            throw new TimeoutException("Overlay read budget reached");
    }
    internal static long Invoke(int op,long a=0,long b=0,void* data=null,string text=null)
    {
        if (Call==null || Context==0) throw new InvalidOperationException("Outside POEFixer callback");
        if(op is >=6 and <=26) CheckTime();
        fixed (byte* s = text==null ? null : Encoding.UTF8.GetBytes(text+"\0"))
            return Call(Context,op,a,b,data,s);
    }
    internal static bool InGame => Invoke(2)==1;
    internal static bool Foreground => Invoke(3)==1;
    internal static nint Window => (nint)Invoke(4);
    internal static Vector2 Screen { get { Vector2 v; Invoke(6,data:&v); return v; } }
    internal static float RawScale { get { float k=0; Invoke(7,data:&k); return k; } }
    // Callers divide by grid units per world unit. POEFixer v409 reports
    // the reciprocal (250 / 23) despite the getter's name.
    internal static float GridScale => NormalizeScale(RawScale);
    internal static float NormalizeScale(float raw)
    {
        float gridPerWorld=raw>1 ? 1f/raw : raw;
        return gridPerWorld is >=0.09f and <=0.095f ? gridPerWorld :
            throw new InvalidDataException("Invalid grid scale");
    }
    internal static float Height(Vector2 grid) { float z; Invoke(8,(int)grid.X,(int)grid.Y,&z); return z; }
    internal static string Text(int op,long address)
    {
        byte* buf=stackalloc byte[4096];
        int n=(int)Invoke(op,address,4096,buf);
        return n>0 ? Encoding.UTF8.GetString(buf,n) : "";
    }
    internal static T Read<T>(long address) where T:unmanaged
    {
        T v;
        if(address<=0 || Invoke(15,address,sizeof(T),&v)!=1) throw new IOException("POEFixer Memory.Read failed");
        return v;
    }
    internal static bool WorldToScreen(Vector3 p,out Vector2 point)
    {
        float* v=stackalloc float[5]{p.X,p.Y,p.Z,0,0};
        var ok=Invoke(20,data:v)==1;
        point=new(v[3],v[4]);
        return ok;
    }
}

public readonly record struct RectangleF(float X,float Y,float Width,float Height)
{
    public float Right=>X+Width;
    public Vector2 Center=>new(X+Width/2,Y+Height/2);
    public bool Contains(Vector2 v)=>v.X>=X && v.Y>=Y && v.X<Right && v.Y<Y+Height;
}

internal enum FontAlign { Left,Center }

internal unsafe sealed class Graphics
{
    private float scale=1;
    private static long Pack(Color c) => (uint)(c.R | c.G<<8 | c.B<<16 | c.A<<24);
    internal void DrawBox(RectangleF r,Color color)=>DrawBox(new(r.X,r.Y),new(r.Right,r.Y+r.Height),color);
    internal void DrawBox(Vector2 a,Vector2 b,Color color)=>Shape(32,a,b,0,color);
    internal void DrawFrame(RectangleF r,Color color,float width)=>Shape(34,new(r.X,r.Y),new(r.Right,r.Y+r.Height),width,color);
    internal void DrawLine(Vector2 a,Vector2 b,float width,Color color)=>Shape(33,a,b,width,color);
    private void Shape(int op,Vector2 a,Vector2 b,float width,Color color)
    {
        float* p=stackalloc float[5]{a.X,a.Y,b.X,b.Y,width};
        Host.Invoke(op,Pack(color),data:p);
    }
    private sealed class Restore(Graphics graphics,float previous):IDisposable
    {
        public void Dispose()=>graphics.scale=previous;
    }
    internal IDisposable SetTextScale(float value)
    {
        var restore=new Restore(this,scale);
        scale=value;
        return restore;
    }
    internal Vector2 MeasureText(string s)
    {
        float* f=stackalloc float[3]{0,0,scale};
        Host.Invoke(30,data:f,text:s);
        return new(f[0],f[1]);
    }
    internal void DrawText(string s,Vector2 p,Color color,FontAlign align)
    {
        if(align==FontAlign.Center) p.X-=MeasureText(s).X/2;
        float* f=stackalloc float[3]{p.X,p.Y,scale};
        Host.Invoke(31,Pack(color),data:f,text:s);
    }
    internal Vector2 DrawTextWithBackground(string s,Vector2 p,Color c,Color bg)=>DrawTextWithBackground(s,p,c,FontAlign.Left,bg);
    internal Vector2 DrawTextWithBackground(string s,Vector2 p,Color c,FontAlign align,Color bg)
    {
        var size=MeasureText(s);
        if(align==FontAlign.Center) p.X-=size.X/2;
        DrawBox(p,p+size,bg);
        DrawText(s,p,c,FontAlign.Left);
        return size;
    }
}

internal sealed class Frames : INotifyCompletion
{
    private Action continuation;
    public Frames Next()=>this;
    public Frames GetAwaiter()=>this;
    public bool IsCompleted=>false;
    public void GetResult() { if(continuation!=null) throw new InvalidOperationException("Frame still pending"); }
    public void OnCompleted(Action step)=>continuation=step;
    internal void Pump(){var step=continuation; continuation=null;step?.Invoke();}
    internal void Reset()=>continuation=null;
}

internal static class Input
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd,ref Point p);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key,byte scan,uint flags,nuint info);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags,uint x,uint y,int amount,nuint info);
    internal static bool GetKeyState(Keys key)=>key!=Keys.None && GetAsyncKeyState((int)key)<0;
    internal static Vector2 Origin
    {
        get { Point p=default; if(!ClientToScreen(Host.Window,ref p)) throw new IOException("Game window unavailable"); return new(p.X,p.Y); }
    }
    internal static Vector2 MousePosition=>GetCursorPos(out var p)?new Vector2(p.X,p.Y)-Origin:throw new IOException("Cursor unavailable");
    internal static void SetCursorPos(Vector2 p)
    {
        if(!Host.Foreground || !SetCursorPos((int)p.X,(int)p.Y)) throw new IOException("Could not move cursor");
    }
    internal static void Click(MouseButtons button)
    {
        if(button!=MouseButtons.Left || !Host.Foreground) throw new InvalidOperationException("Invalid click");
        mouse_event(2,0,0,0,0);mouse_event(4,0,0,0,0);
    }
    internal static void VerticalScroll(bool up,int amount)
    {
        if(!Host.Foreground) throw new InvalidOperationException("Game lost focus");
        mouse_event(0x800,0,0,(up?120:-120)*amount,0);
    }
    internal static void KeyDown(Keys k)
    {
        if(!Host.Foreground) throw new InvalidOperationException("Game lost focus");
        keybd_event((byte)k,0,0,0);
    }
    internal static void KeyUp(Keys k)=>keybd_event((byte)k,0,2,0);
}

