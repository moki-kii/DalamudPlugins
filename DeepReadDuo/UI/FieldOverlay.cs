using Dalamud.Bindings.ImGui;
using DeepReadDuo.Services;
using DeepReadDuo.Core;
using System.Numerics;

namespace DeepReadDuo.UI;

internal static class FieldOverlay
{
    public static void Draw(Coordinator c)
    {
        if(!c.Movement.All || DuoCombat.Loading || c.Snapshot is not {} s ||
            Environment.TickCount64-s.CollectedAtMs>250 || Plugin.ObjectTable.LocalPlayer is not {} p) return;
        var draw=ImGui.GetBackgroundDrawList();
        float y=p.Position.Y+.12f;
        void Line(float x,float z,float xx,float zz,uint color)
        {
            if(c.Gui.WorldToScreen(new Vector3(x,y,z),out var a) &&
               c.Gui.WorldToScreen(new Vector3(xx,y,zz),out var b) && float.IsFinite(Vector2.DistanceSquared(a,b)))
                draw.AddLine(a,b,color,2f);
        }
        if(c.Movement.Overlay is {} map && map.Profile==s.Match.Profile && Environment.TickCount64-map.Time<250)
        {
            int Cell(int x,int z)=>x is >=0 and <40 && z is >=0 and <40 ? map.Cells[x,z]:0;
            for(int x=0;x<40;x++)
            for(int z=0;z<40;z++)
            {
                int v=Cell(x,z);
                if(v==0) continue;
                float a=map.Profile.Center.X-20+x,b=map.Profile.Center.Y-20+z;
                uint color=v==2?0xe85050ffu:0xe840cdffu;
                if(Cell(x-1,z)<v) Line(a,b,a,b+1,color);
                if(Cell(x+1,z)<v) Line(a+1,b,a+1,b+1,color);
                if(Cell(x,z-1)<v) Line(a,b,a+1,b,color);
                if(Cell(x,z+1)<v) Line(a,b+1,a+1,b+1,color);
            }
        }
        if(c.Movement.Decision.Goal is {} goal && c.Gui.WorldToScreen(new Vector3(goal.X,y,goal.Z),out var screen))
            draw.AddCircle(screen,9f,0xffffef32u,24,3f);
    }
}