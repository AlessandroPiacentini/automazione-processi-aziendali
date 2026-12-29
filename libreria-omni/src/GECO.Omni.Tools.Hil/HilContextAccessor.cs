namespace GECO.Omni.Tools.Hil;

/// <summary>
/// Default scoped implementation. Mutable; the consumer calls <see cref="Set"/>
/// at the beginning of a run and <see cref="Clear"/> at the end.
/// </summary>
public sealed class HilContextAccessor : IHilContextAccessor
{
    private HilContext _context = new();

    public HilContext Current => _context;

    public void Set(HilContext ctx) => _context = ctx ?? new HilContext();

    public void Clear() => _context = new HilContext();
}
