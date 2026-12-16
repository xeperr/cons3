using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Conquerors;

// Visual fallback for 2x4 deployments. A fit is only a preview until a
// separate placement key press. No SDK services are used on this worker.
internal static class OutlineGrid
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window,out Rectangle rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window,ref Point point);
    internal static Vector2[] Capture(nint window,Vector2 viewport)
    {
        try
        {
            Point origin=default;
            if(window==0 || window!=GetForegroundWindow() || !GetClientRect(window,out var rect)
               || rect.Width!=viewport.X || rect.Height!=viewport.Y || !ClientToScreen(window,ref origin)) return null;
            using var image=new Bitmap(rect.Width,rect.Height,PixelFormat.Format32bppRgb);
            using(var g=System.Drawing.Graphics.FromImage(image))
                g.CopyFromScreen(origin,Point.Empty,rect.Size,CopyPixelOperation.SourceCopy);
            if(window!=GetForegroundWindow()) return null;
            return Detect(image);
        }
        catch(Exception) {return null;}
    }

    // At 1440p the observed lane and rank pitches are about 328 and 151 px
    // horizontally. Search around this projection instead of clicking a preset.
    internal static Vector2 Estimate(Vector2 viewport,int lanes,int i)
    {
        float s=viewport.Y/1440f;
        var lane=new Vector2(328,246)*s;
        var rank=new Vector2(151,-113)*s;
        return viewport*.5f + new Vector2(-278,233)*s + lane*(i%lanes-(lanes-1)*.5f)+rank*(i/lanes);
    }

    internal static unsafe Vector2[] Detect(Bitmap image)
    {
        int w=image.Width,h=image.Height;
        if(w<640 || h<480 || (long)w*h>40000000) return null;
        float scale=h/1440f;
        var mask=new byte[w*h];
        int radius=Math.Max(2,(int)Math.Round(5*scale));
        int off=Math.Max(3,(int)Math.Round(5*scale));
        var bits=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        int total=0;
        try
        {
            for(int y=Math.Max(off,h/8);y<h-off;y++)
            {
                byte* row=(byte*)bits.Scan0+bits.Stride*y;
                for(int x=off;x<w-off;x++)
                {
                    byte* p=row+x*4;
                    int r=p[2],g=p[1],b=p[0];
                    if(r<114 || r-g<4 || r-g>69 || g-b<9 || r-b<22 || g<85) continue;
                    if(r-Math.Max(p[2-4*off],p[2+4*off])<24) continue;
                    total++;
                    for(int yy=y-radius;yy<=y+radius;yy++)
                        Array.Fill(mask,(byte)1,yy*w+x-radius,2*radius+1);
                }
            }
        }
        finally {image.UnlockBits(bits);}
        if(total<450*scale) return null;

        // Sample both short sides and both long sides. Penalize busy textures
        // with equally strong evidence just inside the proposed outline.
        var offsets=new (int x,int y,int ix,int iy)[48];
        void Template(float s)
        {
            int k=0;
            void PointAt(float x,float y)
            {
                offsets[k++]=((int)MathF.Round(x*s),(int)MathF.Round(y*s),
                    (int)MathF.Round(x*s*.74f),(int)MathF.Round(y*s*.74f));
            }
            for(int sign=-1;sign<=1;sign+=2)
            {
                for(int j=0;j<16;j++)
                {
                    float t=(j+.5f)/8-1;
                    PointAt(130*t+48*sign,97*t-36*sign);
                }
                for(int j=0;j<8;j++)
                {
                    float t=(j+.5f)/4-1;
                    PointAt(130*sign+48*t,97*sign-36*t);
                }
            }
        }
        int Score(int x,int y)
        {
            int hits=0,noise=0;
            foreach(var p in offsets)
            {
                if((uint)(x+p.x)<w && (uint)(y+p.y)<h) hits+=mask[(y+p.y)*w+x+p.x];
                if((uint)(x+p.ix)<w && (uint)(y+p.iy)<h) noise+=mask[(y+p.iy)*w+x+p.ix];
            }
            return hits-noise;
        }
        int best=0;
        float pitch=0;
        Vector2 anchor=default;
        var origin=Estimate(new(w,h),4,0);
        int step=Math.Max(2,(int)Math.Round(5*scale));
        for(int pct=90;pct<=112;pct++)
        {
            float s=scale*pct/100;
            Template(s);
            for(int dx=-13;dx<=13;dx++)
            for(int dy=-16;dy<=16;dy++)
            {
                int x=(int)origin.X+dx*step,y=(int)origin.Y+dy*step;
                int sum=0;
                for(int i=0;i<8;i++)
                    sum+=Math.Max(0,Score(x+(int)((328*(i%4)+151*(i/4))*s),y+(int)((246*(i%4)-113*(i/4))*s)));
                if(sum>best){best=sum;pitch=s;anchor=new(x,y);}
            }
        }
        if(best<68) return null;
        Template(pitch);
        var points=new Vector2[8];
        int strong=0;
        int fine=Math.Max(1,step/2);
        for(int i=0;i<8;i++)
        {
            var predicted=anchor+new Vector2(328*(i%4)+151*(i/4),246*(i%4)-113*(i/4))*pitch;
            int score=0;
            for(int dx=-8;dx<=8;dx++)
            for(int dy=-11;dy<=11;dy++)
            {
                int x=(int)predicted.X+dx*fine,y=(int)predicted.Y+dy*fine;
                int hits=Score(x,y);
                if(hits>score){points[i]=new(x,y);score=hits;}
            }
            if(score<11) return null;
            if(score>=20) strong++;
        }
        if(strong<6) return null;
        // Keep the last rear target clear of the power bar at bottom centre.
        points[3]+=new Vector2(48,36)*pitch;
        return points;
    }
}
