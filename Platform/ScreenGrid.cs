using System;
using System.Drawing;
using System.Numerics;
using System.Windows.Forms;

namespace Conquerors;

// Screen points are deliberately separate from terrain coordinates. They belong
// to one deployment, never to a saved settings profile or a background solver.
internal sealed class ScreenGrid
{
    private readonly Vector2[] points=new Vector2[8];
    private (long Battle,long Setup,int Lanes,Vector2 Size,Vector2 Viewport) board;
    private int count;
    private bool down;
    private string error="";
    internal bool Available=>board.Battle!=0;
    internal bool Active {get; private set;}
    internal bool Ready=>Active && count==2*board.Lanes;
    internal string Status=>Ready?"Manual grid ready":$"Manual grid {count}/{2*board.Lanes}";
    internal void Clear()
    {
        board=default;
        Active=down=false;
        count=0;
        error="";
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
        error="";
        down=true;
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
    internal void Poll(ConquerorsBattleWindow window)
    {
        if(!Active || Ready) return;
        bool pressed=Input.GetKeyState(Keys.F7);
        bool record=pressed && !down && Host.Foreground;
        down=pressed;
        if(!record) return;
        Add(Input.MousePosition,window.StartBattleButton.GetClientRectCache,
            window.Army?.GetClientRectCache,window.Catapult?.Parent?.GetClientRectCache);
    }
    internal void Draw(Graphics g)
    {
        if(!Active || Ready) return;
        string row=count<board.Lanes?"REAR (lower left)":"FRONT (upper right)";
        var caption=$"F7   {row}   {count%board.Lanes+1}/{board.Lanes}   |   left to right   |   Backspace: restart";
        using(g.SetTextScale(1.25f))
        {
            g.DrawTextWithBackground(caption,new Vector2(20,90),Color.Gold,Color.Black);
            if(error.Length>0) g.DrawTextWithBackground(error,new Vector2(20,120),Color.Orange,Color.Black);
            for(int i=0;i<count;i++)
                g.DrawTextWithBackground($"{(i<board.Lanes?"R":"F")}{1+i%board.Lanes}",points[i],Color.DeepSkyBlue,Color.Black);
        }
    }
}
