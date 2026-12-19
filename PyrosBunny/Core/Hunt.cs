using System.Numerics;

namespace PyrosBunny.Core;

internal enum HuntState { Outside, Waiting, North, South }

internal sealed class Hunt
{
    public const uint Pyros = 795, NorthFate = 1408, SouthFate = 1407, GuidingStatus = 1531;
    public const uint MapId = 484;
    // Fate 1407, planevent.lgb EventRange 7669653, CN Pyros.
    public static readonly Vector3 SouthSpawn = new(122.938f,706.2372f,236.9468f);
    // X24.4 Y25.9 on map 484. Keep the real FATE cylinder anchored at SouthSpawn.
    public static readonly Vector3 ReturnCenter = new(144.85854f,708.19617f,219.78537f);
    public static readonly Vector3 NorthSpawn = new(172.4098f,679.6882f,-514.8278f);
    public bool North { get; private set; }
    public uint EventId => North ? NorthFate : SouthFate;
    public Vector3 Center => North ? NorthSpawn : SouthSpawn;
    public Vector3 Home => North ? NorthSpawn : ReturnCenter;
    public HuntState Region => North ? HuntState.North : HuntState.South;
    public string Display(string text)=>North ? text.Replace("南兔","北兔") : text;
    public bool Guided => State==Region;
    public bool WrongRegion => State is (HuntState.North or HuntState.South) && !Guided;
    public Locator Locator { get; private set; } = new(Location.Load());
    public void Select(bool north)
    {
        if (north==North) return;
        Locator=new(Location.Load(north));
        North=north;
        Reset();
    }
    public HuntState State { get; private set; }
    public string? Warning { get; private set; }

    // Classify once when the buff appears. Do not flip pools if the player moves.
    public bool Update(uint territory, bool guided, Vector3 position)
    {
        var next = territory != Pyros ? HuntState.Outside : !guided ? HuntState.Waiting :
            State is HuntState.South or HuntState.North ? State :
            position.Z > 0 ? HuntState.South : HuntState.North;
        if (next == State) return false;
        State = next;
        Reset();
        return true;
    }

    public void Reset()
    {
        Locator.Reset();
        Warning = null;
    }

    public void Undo()
    {
        Locator.Undo();
        Warning = null;
    }

    public Result Observe(Observation sample)
    {
        if (!Guided) return Result.Inactive;
        var result = Locator.Add(sample);
        if (result == Result.Conflict)
            Warning = $"提示「{sample.Hint}」与已有点位冲突，未计入。请停下再测或撤销上一次。";
        else if (result == Result.Accepted) Warning = null;
        return result;
    }
}
