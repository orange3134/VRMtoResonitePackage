namespace VrmToResonitePackage;

internal sealed class TeeTextWriter : TextWriter
{
    private readonly TextWriter _primary;
    private TextWriter _secondary;
    private readonly object _gate = new();

    public TeeTextWriter(TextWriter primary, TextWriter secondary)
    {
        _primary = primary;
        _secondary = secondary;
    }

    public override System.Text.Encoding Encoding => _primary.Encoding;

    public override void Write(char value)
    {
        lock (_gate)
        {
            _primary.Write(value);
            _secondary?.Write(value);
        }
    }

    public override void Write(string value)
    {
        lock (_gate)
        {
            _primary.Write(value);
            _secondary?.Write(value);
        }
    }

    public override void WriteLine(string value)
    {
        lock (_gate)
        {
            _primary.WriteLine(value);
            _secondary?.WriteLine(value);
        }
    }

    public override void Flush()
    {
        lock (_gate)
        {
            _primary.Flush();
            _secondary?.Flush();
        }
    }

    protected override void Dispose(bool disposing)
    {
        // Console callers may still hold a reference to this tee after Console.SetOut.
        // Keep forwarding to the original console, but never touch the closed log again.
        lock (_gate) _secondary = null;
        base.Dispose(disposing);
    }
}
