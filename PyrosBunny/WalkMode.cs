using FFXIVClientStructs.FFXIV.Client.Game.Control;
using PyrosBunny.Core;

namespace PyrosBunny;

// Same framework thread as navigation. Never toggle autorun or send a keypress.
internal sealed unsafe class WalkMode : IWalkMode
{
    public bool? Walking
    {
        get
        {
            var c=Control.Instance();
            return c==null ? null : c->IsWalking;
        }
    }
    public bool Set(bool walk)
    {
        var c=Control.Instance();
        if (c==null) return false;
        c->IsWalking=walk;
        return c->IsWalking==walk;
    }
}
