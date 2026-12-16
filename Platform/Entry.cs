using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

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
                }
                if(!state.Item3){diagnostics.Frame();return;}
                try {Reader.Capture();}
                catch(Exception e)
                {
                    _state=null;
                    _preplan=null;
                    ReleaseAutomation("data unavailable");
                    Fail(e.Message);
                    diagnostics.Frame(Reader.Status);
                    return;
                }
                Tick();
                Render();
                diagnostics.Frame(Reader.Status+(_preplan?.Split is {} split?$" | split {split.Value}/{split.Max}":""));
                break;
            case 2:
                Host.Invoke(45,text:Reader.Status);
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
