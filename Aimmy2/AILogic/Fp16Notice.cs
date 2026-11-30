using Vortice;

namespace Aimmy2.AILogic;

internal sealed class Fp16Notice
{
    private readonly HashSet<Luid> _warned = [];

    internal bool ShouldWarn(bool directMl, bool halfInput, (Luid Adapter, bool? Supported)? context,
        Func<(Luid Adapter, bool? Supported)> queryDefault)
    {
        if (!directMl || !halfInput) return false;
        try
        {
            var capability = context ?? queryDefault();
            if (capability.Supported != false) return false;
            lock (_warned) return _warned.Add(capability.Adapter);
        }
        catch (Exception) { return false; }
    }
}
