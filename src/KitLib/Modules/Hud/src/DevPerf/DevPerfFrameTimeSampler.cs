namespace KitLib.DevPerf;

internal static class DevPerfFrameTimeSampler {
    const double PeakWindowSec = 1.0;
    const double SpikeThresholdMs = 100.0;

    static readonly double[] Recent = new double[240];
    static int _count;
    static int _next;

    internal static string Percentiles() {
        if (_count == 0) return "Frame samples pending";
        Span<double> sorted = stackalloc double[_count];
        Recent.AsSpan(0, _count).CopyTo(sorted);
        sorted.Sort();
        return $"P95 {sorted[(_count * 95 - 1) / 100]:F1}   P99 {sorted[(_count * 99 - 1) / 100]:F1} ms   n={_count}";
    }

    static double _windowElapsed;
    static double _windowPeakMs;
    static double _displayPeakMs;
    static double _lastFrameMs;

    internal static double LastFrameMs => _lastFrameMs;
    internal static double WindowPeakMs => Math.Max(_displayPeakMs, _windowPeakMs);

    internal static void Process(double deltaSeconds) {
        var frameMs = Math.Max(0, deltaSeconds * 1000.0);
        _lastFrameMs = frameMs;
        Recent[_next] = frameMs;
        _next = (_next + 1) % Recent.Length;
        _count = Math.Min(_count + 1, Recent.Length);
        _windowElapsed += deltaSeconds;
        _windowPeakMs = Math.Max(_windowPeakMs, frameMs);

        if (frameMs >= SpikeThresholdMs)
            DevPerfEventLog.LogFrameSpike(frameMs);

        if (_windowElapsed < PeakWindowSec)
            return;

        _displayPeakMs = _windowPeakMs;
        _windowPeakMs = 0;
        _windowElapsed = 0;
    }
}
