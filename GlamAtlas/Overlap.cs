using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;

namespace GlamAtlas;
public sealed partial class Plugin
{
    [StructLayout(LayoutKind.Sequential)]
    struct ScreenPoint { public int X,Y; }

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(nint hwnd,ref ScreenPoint pt);

    (int x,int y,int w,int h)? frontBounds;
    long nextMove;
    void ReturnToWeb(bool activate=false)
    {
        if((frontBounds!=null||activate)&&browser is {HasExited:false})
            _=Send(browser.StandardInput,activate?"@show":"@clear");
        frontBounds=null;
    }
    void TrackAtlas()
    {
        if(browser is not {HasExited:false}){frontBounds=null;return;}
        var click=ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        if(click&&!ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows|ImGuiHoveredFlags.AllowWhenBlockedByPopup|ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
        {
            ReturnToWeb();
            return;
        }
        if(!click&&(frontBounds==null||Environment.TickCount64<nextMove))return;
        var origin=new ScreenPoint();
        if(!ClientToScreen(pi.UiBuilder.WindowHandlePtr,ref origin))return;
        var p=ImGui.GetWindowPos()-ImGui.GetMainViewport().Pos;
        var size=ImGui.GetWindowSize();
        var bounds=(x:origin.X+(int)MathF.Floor(p.X),y:origin.Y+(int)MathF.Floor(p.Y),
                    w:(int)MathF.Ceiling(size.X),h:(int)MathF.Ceiling(size.Y));
        nextMove=Environment.TickCount64+32;
        if(!click&&bounds==frontBounds)return;
        frontBounds=bounds;
        var command=click?"@front":"@move";
        _=Send(browser.StandardInput,$"{command} {bounds.x} {bounds.y} {bounds.w} {bounds.h}");
    }
}
