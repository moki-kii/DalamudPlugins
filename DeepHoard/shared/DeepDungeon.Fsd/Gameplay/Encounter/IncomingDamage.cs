namespace Gameplay.Dalamud.Encounter;

internal static class IncomingDamage
{
    // ActionEffect damage, blocked damage and parry. Ignore effects applied to the caster.
    internal static uint Amount(ulong raw)
    {
        if ((byte)raw is not (3 or 5 or 6) || ((raw >> 40) & 0x80) != 0) return 0;
        uint low = (ushort)(raw >> 48);
        return ((raw >> 40) & 0x40) == 0 ? low : low + ((uint)(byte)(raw >> 32) << 16);
    }
}
