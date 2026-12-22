namespace GlamAtlas;

readonly record struct WearModel(ushort Id,byte Variant,byte First,byte Second)
{
    public static WearModel? FromItem(ulong model,byte first,byte second)
    {
        var variant=(ushort)(model>>16);
        if((ushort)model==0||variant>255)return null;
        return new((ushort)model,(byte)variant,first,second);
    }
}

readonly record struct WearChange(int Slot,WearModel Original,WearModel Preview,WearModel Equipped)
{
    // Do not undo a newer appearance change. If equipment changed underneath the
    // preview, use the current game model rather than an obsolete snapshot.
    public WearModel? Restore(WearModel visible,WearModel equipped,bool jobChanged=false)
    {
        if(visible!=Preview)return null;
        var target=jobChanged||equipped!=Equipped?equipped:Original;
        // A new gearset can legitimately match the preview, including both dyes.
        return target==visible?null:target;
    }
}

// The four 16-bit fields in a weapon row differ from armor. The last field
// becomes the two stain bytes in the game's displayed weapon model.
readonly record struct HandModel(ushort Id,ushort Type,ushort Variant,byte First,byte Second)
{
    public static HandModel FromItem(ulong model,byte first,byte second)
        =>(ushort)model==0?default:new((ushort)model,(ushort)(model>>16),(ushort)(model>>32),first,second);

    public HandModel Companion(ulong sub)
    {
        // Newer fist weapons store a glove model in ModelSub, not a weapon.
        if(Id is >1600 and <=1650)return this with {Id=(ushort)(Id+50)};
        return FromItem(sub,First,Second);
    }
}

readonly record struct HandChange(int Slot,HandModel Original,HandModel Preview,HandModel Equipped)
{
    public HandModel? Restore(HandModel? visible,HandModel equipped,bool jobChanged=false)
    {
        if(visible is {} shown && shown!=Preview && shown.Id!=0)return null;
        // ClassJob can update before the new weapon arrives. Never reload the old job's weapon.
        if(jobChanged && (equipped==Equipped || visible!=Preview))return null;
        var target=jobChanged||equipped!=Equipped?equipped:Original;
        return target==visible?null:target;
    }
}
