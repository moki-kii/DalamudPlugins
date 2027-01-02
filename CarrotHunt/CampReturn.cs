namespace CarrotHunt;

internal enum ReturnStep { Wait, Request, Release, Abort }

internal sealed class CampReturn(long start, uint zone)
{
    private long next = start + 650;
    private bool sent;
    private bool released;
    public bool CastSeen { get; private set; }
    public uint? LastStatus { get; private set; }
    public bool AwaitingConfirmation => sent && !CastSeen && !released;
    public long LastConfirmationAt { get; private set; }

    public ReturnStep Next(long now, uint currentZone, bool loading, uint cast)
    {
        if (currentZone != zone || loading)
        {
            released = true;
            return ReturnStep.Release;
        }
        if (zone is not (1252 or 1346) || now - start >= 15000) return ReturnStep.Abort;
        CastSeen |= cast == 41343;
        if (sent || CastSeen || now < next || cast != 0) return ReturnStep.Wait;
        return ReturnStep.Request;
    }

    public void Requested(long now, uint status, bool accepted)
    {
        LastStatus = status;
        sent |= accepted;
        next = now + 1500;
    }

    // Record that the game's own "return to the starting point?" prompt was confirmed with Yes.
    // This only acknowledges our accepted camp-return action; it does not itself cast or teleport.
    public void Confirm(long now)
    {
        if (AwaitingConfirmation) LastConfirmationAt = now;
    }
}
