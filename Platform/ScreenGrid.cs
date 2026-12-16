using System;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Conquerors;

// Screen points are deliberately separate from terrain coordinates. They belong
// to one deployment, never to a saved settings profile or a background solver.
internal sealed class ScreenGrid
{
    private readonly Vector2[] points=new Vector2[8];
    private (long Battle,long Setup,int Lanes,Vector2 Size,Vector2 Viewport) board;
    private int count;
    private int failures;
    private Task<Vector2[]> scan;
    private nint scanWindow;
    private string reason="",notice="";
    private long noticeUntil;
    private string error="";
    internal bool Available=>board.Battle!=0;
    internal bool Active {get; private set;}
    internal bool Ready=>Active && count==2*board.Lanes;
    internal string Status=>(Ready?"Screen grid ready":$"Screen grid {count}/{2*board.Lanes}")+reason;
    internal void Clear()
    {
        board=default;
        Active=false;
        count=failures=0;
        error=reason=notice="";
        scan=null;
    }
    internal void Bind(long battle,long setup,int lanes,Vector2 size,Vector2 viewport)
    {
        var current=(battle,setup,lanes,size,viewport);
        if(board==current) return;
        Clear();
        if(battle!=0 && setup!=0 && lanes is >=1 and <=4 && float.IsFinite(viewport.X+viewport.Y)
            && viewport.X>0 && viewport.Y>0) board=current;
    }
    internal void Start()
    {
        Active=Available;
        count=0;
        error=notice="";
        scan=null;
    }
    internal void Recovered()=>failures=0;
    internal bool Unavailable(string message)
    {
        if(!Available || Active || (++failures<3 && !message.Contains("invalid coordinates"))) return false;
        reason=" | "+message;
        Start();
        return true;
    }
    internal void Notify(string message)
    {
        notice=message;
        noticeUntil=Environment.TickCount64+4000;
    }
    internal bool Get(Zone zone,out Vector2 point)
    {
        point=default;
        if(!Ready || (uint)zone.Row>=2 || (uint)zone.Col>=board.Lanes) return false;
        point=points[zone.Row*board.Lanes+zone.Col];
        return true;
    }
    internal bool Add(Vector2 p,RectangleF button,RectangleF? panel,RectangleF? siege)
    {
        if(!Active || Ready) return false;
        error="Choose a clear cell inside the game";
        if(!float.IsFinite(p.X+p.Y) || p.X<1 || p.Y<1 || p.X>=board.Viewport.X || p.Y>=board.Viewport.Y ||
           button.Contains(p) || panel?.Contains(p)==true || siege?.Contains(p)==true) return false;
        float margin=Math.Max(8,board.Viewport.Y*.015f);
        error="Point too close to another cell";
        for(int i=0;i<count;i++) if(Vector2.Distance(points[i],p)<margin) return false;
        int lane=count%board.Lanes;
        if(lane>0)
        {
            var delta=p-points[count-1];
            error="Follow this row down and right";
            if(delta.X<margin || delta.Y<margin) return false;
        }
        if(count>=board.Lanes)
        {
            var delta=p-points[lane];
            error="Front cell must be above and right of its rear cell";
            if(delta.X<margin || delta.Y> -margin) return false;
        }
        points[count++]=p;
        error="";
        return true;
    }
    internal void FindCells()
    {
        if(!Active || Ready || scan!=null) return;
        if(count!=0 || board.Lanes!=4)
        {
            error="Finish marking all cells with F7";
            return;
        }
        error="";
        var viewport=board.Viewport;
        var hwnd=scanWindow=Host.Window;
        scan=Task.Run(()=>OutlineGrid.Capture(hwnd,viewport));
    }
    internal bool Apply(Vector2[] found,RectangleF button,RectangleF? panel,RectangleF? siege)
    {
        if(!Active || count!=0 || board.Lanes!=4 || found?.Length!=8) return false;
        foreach(var p in found)
        {
            if(Add(p,button,panel,siege)) continue;
            count=0;
            return false;
        }
        return true;
    }
    internal bool Poll(ConquerorsBattleWindow window,bool record)
    {
        if(!Active || Ready || (scan==null && !record)) return false;
        if(scan!=null)
        {
            if(!Host.Foreground || Host.Window!=scanWindow || Input.GetKeyState(Keys.Escape))
            {
                scan=null;
                error="Scan cancelled";
                return true;
            }
            if(!scan.IsCompleted) return true;
        }
        var button=window.StartBattleButton.GetClientRectCache;
        var panel=window.Army?.GetClientRectCache;
        var siege=window.Catapult?.Parent is { IsVisible:true } parent?parent.GetClientRectCache:(RectangleF?)null;
        if(scan is {} task)
        {
            scan=null;
            if(!task.IsCompletedSuccessfully || !Apply(task.Result,button,panel,siege))
                error="Cannot confirm 8 cells. Uncover the field and retry, or use F7";
        }
        else Add(Input.MousePosition,button,panel,siege);
        return true;
    }
    // Guides are never exposed by Get(). Only confirmed points can be clicked.
    private Vector2 Guide(int i)
    {
        if(i<count) return points[i];
        Vector2 Estimate(int index)=>OutlineGrid.Estimate(board.Viewport,board.Lanes,index);
        var p=Estimate(i);
        if(count>0) p+=points[0]-Estimate(0);
        if(count>board.Lanes) p=points[i-board.Lanes]+points[board.Lanes]-points[0];
        if(i==3 && board.Lanes==4) p+=new Vector2(48,36)*(board.Viewport.Y/1440);
        return p;
    }
    internal void Draw(Graphics g,Solution solution,Zone? blocked,Keys key,bool placing)
    {
        if(!Available) return;
        bool showNotice=notice.Length>0 && Environment.TickCount64<noticeUntil;
        if(!Active && !showNotice && !placing) return;
        string action=key is Keys.None or Keys.F7 or Keys.Back?"Set placement hotkey":key.ToString();
        string row=count<board.Lanes?"REAR":"FRONT";
        string caption=placing?"Placing squads   |   Esc to stop":
            showNotice?notice:
            Ready?$"Check numbers   |   {action} to place   |   F7 to restart":
            scan!=null?"Looking for 8 gold outlines...":
            (board.Lanes==4 && count==0?$"{action} to scan   |   ":"")+
            $"Hover cyan cell + F7   {row} {count%board.Lanes+1}/{board.Lanes}   |   Backspace to reset";
        var top=new Vector2(board.Viewport.X*.5f,board.Viewport.Y*.067f);
        using(g.SetTextScale(Math.Clamp(board.Viewport.Y/1060f,.9f,1.5f)))
        {
            var size=g.DrawTextWithBackground(caption,top,Color.Cyan,FontAlign.Center,Color.Black);
            if(error.Length>0 && !Ready)
                g.DrawTextWithBackground(error,top+new Vector2(0,size.Y+3),Color.Orange,FontAlign.Center,Color.Black);
        }
        if(!Active || Ready) return;
        float r=Math.Clamp(board.Viewport.Y*.018f,14,34);
        for(int i=0;i<2*board.Lanes;i++)
        {
            var zone=new Zone(i/board.Lanes,i%board.Lanes);
            var item=solution?.Items.FirstOrDefault(x=>x.Zone==zone);
            string label=blocked==zone?"X":solution==null?"?":item==null?"-":(item.Squad.Slot+1).ToString();
            var p=Guide(i);
            p=Vector2.Clamp(p,new(r+4,r+4),Vector2.Max(new(r+4),board.Viewport-new Vector2(r+4)));
            var color=i==count?Color.Cyan:i<count?Color.LimeGreen:Color.White;
            var box=new RectangleF(p.X-r,p.Y-r,2*r,2*r);
            g.DrawBox(box,Color.FromArgb(215,7,13,20));
            g.DrawFrame(box,color,i==count?4:2);
            using(g.SetTextScale(r/13))
                g.DrawText(label,p-new Vector2(0,g.MeasureText(label).Y/2),color,FontAlign.Center);
            if(i!=count) continue;
            var tip=p-new Vector2(0,r+6);
            g.DrawLine(tip-new Vector2(r*.5f,r*.5f),tip,4,color);
            g.DrawLine(tip+new Vector2(r*.5f,-r*.5f),tip,4,color);
            using(g.SetTextScale(1.3f))
                g.DrawTextWithBackground(" F7 ",tip-new Vector2(0,r*.6f+24),color,FontAlign.Center,Color.Black);
        }
    }
}
