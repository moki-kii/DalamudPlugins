using System.Numerics;

namespace BagBatch;

internal readonly record struct Cell(int Index, Vector2 Min, Vector2 Max)
{
    public bool Hit(Vector2 point) => point.X>=Min.X && point.Y>=Min.Y &&
        point.X<Max.X && point.Y<Max.Y;

    public bool Intersects(Vector2 from, Vector2 to)
    {
        var a=Vector2.Min(from,to);
        var b=Vector2.Max(from,to);
        return b.X>=Min.X && b.Y>=Min.Y && a.X<Max.X && a.Y<Max.Y;
    }
}

internal static class Grid
{
    public static int FirstPage(int pages,int tab) => pages switch
    {
        1 when tab is >=0 and <4 => tab,
        2 when tab is 0 or 1 => 2*tab,
        4 when tab==0 => 0,
        _ => -1
    };

    public static int Physical(int page,int slot) =>
        page is >=0 and <4 && slot is >=0 and <35 ? page*35+slot : -1;

    public static bool Matches(StackItem? item,uint icon) =>
        item!=null && icon!=0 && (item.Info.Icon==icon || (item.Hq && item.Info.Icon+1_000_000==icon));
}
