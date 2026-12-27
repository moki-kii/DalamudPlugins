using System.Numerics;
namespace AutoGATE;

internal static class SliceRules
{
    public static readonly Vector3 Center=new(70.56401f,-4.48f,-35.954f);
    public static bool OnStage(Vector3 p)=>Math.Abs(p.Y-Center.Y)<1.5f && JumpRecorder.Horizontal(p,Center)<14.65f;

    // A charge sweeps a corridor and ends with a circular hit. Leave extra
    // clearance on the approach so vnavmesh does not fight BossMod's dodge.
    public static bool Safe(Vector3 pos,Vector3 gold,Vector3 dog,Vector3 impact)
    {
        if(!OnStage(pos) || !OnStage(gold) || !OnStage(dog) || !float.IsFinite(impact.LengthSquared()))return false;
        Vector3 axis=Ballistics.Flat(impact-dog);
        if(axis.LengthSquared()<.1f)return false;
        for(int i=0;i<=16;i++)
        {
            var p=Vector3.Lerp(pos,gold,i/16f);
            var along=Math.Clamp(Vector3.Dot(p-dog,axis)/axis.LengthSquared(),0,1);
            if(JumpRecorder.Horizontal(p,dog+along*axis)<4.25f || JumpRecorder.Horizontal(p,impact)<5.5f)return false;
        }
        return true;
    }
}
