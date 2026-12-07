namespace DynamicIsland.Services;

/// <summary>
/// Runtime FPS guardrail: watches moving-frame times in a 20-frame window and temporarily
/// eases background visual cadence for 5 seconds when sustained drops (&lt;45 FPS or >=4 hitches &gt;35ms) occur.
/// </summary>
public sealed class FpsGuard
{
    private readonly double[] _window = new double[20];
    private int _count;
    private int _head;
    private double _sum;
    private DateTime _protectUntilUtc = DateTime.MinValue;
    private DateTime _lastLogUtc = DateTime.MinValue;

    public int TriggeredCount { get; private set; }
    public bool IsProtected(DateTime utcNow) => utcNow < _protectUntilUtc;

    public bool Record(double dt, DateTime utcNow)
    {
        if (dt <= 0 || dt > 0.5) return false;

        if (_count == _window.Length) _sum -= _window[_head];
        else _count++;

        _window[_head] = dt;
        _sum += dt;
        _head = (_head + 1) % _window.Length;

        if (_count < _window.Length) return false;

        int slow = 0;
        for (int i = 0; i < _window.Length; i++)
            if (_window[i] > 0.035) slow++;

        double avgFps = _window.Length / Math.Max(0.001, _sum);
        if (slow < 4 && avgFps >= 45.0) return false;

        _protectUntilUtc = utcNow.AddSeconds(5);
        TriggeredCount++;
        if ((utcNow - _lastLogUtc).TotalSeconds >= 10)
        {
            _lastLogUtc = utcNow;
            Log.Write($"[FpsGuard] drop detected ({avgFps:0.0} fps, {slow}/20 hitches >35ms); easing non-critical ticks for 5s");
        }
        return true;
    }
}
