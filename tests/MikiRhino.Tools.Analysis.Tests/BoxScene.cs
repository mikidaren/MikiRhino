using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Tests;

internal sealed class BoxScene(params (CadPoint Min, CadPoint Max)[] boxes) : IRayOccludeQuery
{
    internal int Rays { get; private set; }
    public bool IsOccluded(CadPoint o, Vector3D d, double limit)
    {
        Rays++;
        Assert.Equal(1, d.Length, 10);
        foreach (var (min,max) in boxes)
        {
            double entry = 0, exit = limit;
            bool Slab(double origin, double direction, double lo, double hi)
            {
                if (Math.Abs(direction) < 1e-14) return origin >= lo && origin <= hi;
                var a = (lo-origin)/direction; var b = (hi-origin)/direction;
                entry = Math.Max(entry, Math.Min(a,b)); exit = Math.Min(exit, Math.Max(a,b));
                return entry < exit;
            }
            if (Slab(o.X,d.X,min.X,max.X) && Slab(o.Y,d.Y,min.Y,max.Y) && Slab(o.Z,d.Z,min.Z,max.Z)) return true;
        }
        return false;
    }
}
