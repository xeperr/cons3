using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;

namespace Conquerors;

public partial class Conquerors
{
    private const string Name="Conquerors";
    private readonly Graphics Graphics=new();
    private readonly Frames _frames=new();
    private readonly PoeReader Reader;
    private GameUi Ui=>Reader.Ui;
    internal readonly ConquerorsSettings Settings=new();
    private readonly string config;
    private (long Pid,long Area,bool Active)? previous;
    private readonly Diagnostics diagnostics=new();
    private long retryAt;
    private double lastMs,peakMs;
    private string peakPhase="idle";
    private int timeouts;
    private readonly Hotkey markCell=new(){Value=System.Windows.Forms.Keys.F7};
    private bool gridInput;

    private void ClearPerformance()
    {
        retryAt=0;
        lastMs=peakMs=0;
        peakPhase="idle";
        timeouts=0;
    }

    private unsafe void DrawFrame()
    {
        var grid=Reader.Manual;
        bool record=markCell.PressedOnce() && grid.Available && _automation==null;
        gridInput=record;
        if(record && (!grid.Active || grid.Ready))
        {
            grid.Start();
            retryAt=0;
            record=false;
        }
        if(Environment.TickCount64<retryAt)
        {
            diagnostics.Frame(Reader.Status);
            return;
        }
        long start=Stopwatch.GetTimestamp();
        Host.Deadline=start+Stopwatch.Frequency*24/1000;
        try
        {
            Reader.Capture();
            grid.Recovered();
            Host.CheckTime();
            Reader.Measure("tick");
            if(grid.Active && _automation==null)
            {
                if(Input.GetKeyState(System.Windows.Forms.Keys.Back) && Host.Foreground)
                {
                    grid.Start();
                    gridInput=true;
                }
                else gridInput|=grid.Poll(Ui.ConquerorsBattleWindow,record);
            }
            Tick();
            Host.CheckTime();
            Reader.Measure("render");
            Render();
            grid.Draw(Graphics,_state==null?null:_solution,_state?.Blocked,Settings.AutomateHotkey.Value,_automation!=null);
            Host.CheckTime();
            Reader.Measure("diagnostics");
            diagnostics.Frame(Reader.Status+(_preplan?.Split is {} split?$" | split {split.Value}/{split.Max}":""));
        }
        catch(Exception e)
        {
            Host.Deadline=0;
            bool markerRetry=Reader.Phase=="markers";
            bool fallback=(markerRetry || Reader.Phase=="camera") && e is InvalidDataException
                && grid.Unavailable(e.Message);
            Reader.Measure("error handling");
            _state=null;
            _preplan=null;
            ReleaseAutomation("data unavailable");
            if(e is TimeoutException) timeouts++;
            // No state or input is replayed during a retry interval.
            retryAt=fallback?0:Environment.TickCount64+(markerRetry?750:e is TimeoutException?250:100);
            Fail(e.Message);
            diagnostics.Frame(Reader.Status);
        }
        finally
        {
            Host.Deadline=0;
            Reader.Measure("idle");
            lastMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if(lastMs>peakMs)
            {
                peakMs=lastMs;
                peakPhase=Reader.Slowest;
            }
        }
    }

    internal Conquerors(string directory,PoeReader reader)
    {
        Reader=reader;
        config=Path.Combine(directory,"config","settings.json");
        Initialise();
        try { Settings.Load(config); }
        catch(Exception e) { LogError("Settings load failed: "+e.Message); }
    }

    private static unsafe void LogMessage(string text,int seconds=0)=>Host.Invoke(0,text:text);
    private static unsafe void LogError(string text,int seconds=0)=>Host.Invoke(1,text:text);

    internal unsafe void Event(int op)
    {
        switch(op)
        {
            case 0:
                LogMessage("Conquerors: POEFixer reader initialized");
                previous=null;
                break;
            case 1:
                if(!Settings.Enable)
                {
                    diagnostics.Frame("Plugin disabled");
                    if(previous!=null)
                    {
                        Reader.Reset();
                        AreaChange();
                        previous=null;
                    }
                    return;
                }
                var state=(Host.Invoke(9),Host.Invoke(5),Host.InGame);
                if(state!=previous)
                {
                    ReleaseAutomation("area changed");
                    Reader.Reset();
                    _troops.Clear();
                    _siegesFrom=null;
                    AreaChange();
                    previous=state;
                    ClearPerformance();
                }
                if(!state.Item3){diagnostics.Frame();return;}
                DrawFrame();
                break;
            case 2:
                Host.Invoke(28,204);
                Host.Invoke(45,text:Reader.Status);
                Host.Invoke(45,text:$"Managed 0.2.4 | Overlay {lastMs:F1} ms | peak {peakMs:F1} ms ({peakPhase}) | timeouts {timeouts}");
                if(Settings.Enable && Reader.Manual.Available && _automation==null)
                {
                    if(Host.Invoke(44,text:"Mark cells manually (F7)")==1)
                    {
                        Reader.Manual.Start();
                        retryAt=0;
                    }
                    if(Reader.Manual.Active && Host.Invoke(44,text:"Return to automatic grid")==1)
                    {
                        Reader.Manual.Clear();
                        retryAt=0;
                    }
                }
                diagnostics.Draw();
                Settings.Draw();
                break;
            case 3: Settings.Save(config); break;
            case 4:
                OnUnload();
                Reader.Reset();
                CancelChoice();
                diagnostics.Cancel();
                Settings.Save(config);
                break;
            case 5:
                OnClose();
                Reader.Reset();
                CancelChoice();
                Settings.Save(config);
                break;
        }
    }
}

public static unsafe class Entry
{
    [UnmanagedCallersOnly]
    public static nint Dispatch(nint id,int op,delegate* unmanaged<nint,int,long,long,void*,byte*,long> fn,nint ctx,char* directory)
    {
        Host.Call=fn;
        Host.Context=ctx;
        var old=SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            if(id==0)
            {
                var instance=new Conquerors(new string(directory),new PoeReader());
                id=GCHandle.ToIntPtr(GCHandle.Alloc(instance));
            }
            ((Conquerors)GCHandle.FromIntPtr(id).Target).Event(op);
        }
        catch(Exception e) { Host.Invoke(1,text:"Conquerors: "+e.GetBaseException().Message); }
        finally
        {
            if(op==5 && id!=0){GCHandle.FromIntPtr(id).Free();id=0;}
            SynchronizationContext.SetSynchronizationContext(old);
            Host.Call=null;
            Host.Context=0;
        }
        return id;
    }
}
