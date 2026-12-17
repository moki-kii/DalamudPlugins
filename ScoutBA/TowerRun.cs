namespace ScoutBA;

internal sealed class TowerRun
{
    public bool Finished { get; private set; }
    public void Reset()=>Finished=false;
    public bool ObserveEnemy(uint nameId)
    {
        if(Finished || nameId!=7976)return false; // 绝对的美德
        Finished=true;
        return true;
    }
}
