using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class SpectrumTests
{
    [Fact]
    public void Fft_finds_a_sine_at_its_bin()
    {
        const int n = 2048, rate = 48000;
        double hz = 1000;
        var re = new float[n]; var im = new float[n];
        for (int i = 0; i < n; i++) re[i] = (float)Math.Sin(2 * Math.PI * hz * i / rate);
        Spectrum.Fft(re, im);
        int peak = 1; float best = 0;
        for (int k = 1; k < n / 2; k++) { float m = re[k] * re[k] + im[k] * im[k]; if (m > best) { best = m; peak = k; } }
        Assert.Equal((int)Math.Round(hz * n / rate), peak);
    }

    [Fact]
    public void Band_edges_rise_on_a_log_scale_and_never_repeat()
    {
        var e = Spectrum.BandEdges(48, 30, 16000, 48000, 2048);
        Assert.Equal(49, e.Length);
        for (int i = 1; i < e.Length; i++) Assert.True(e[i] > e[i - 1]);
        Assert.True(e[^1] <= 1023);
        // the top half of the bands covers far more bins than the bottom half (log scale)
        Assert.True(e[48] - e[24] > 5 * (e[24] - e[0]));
    }

    [Fact]
    public void A_full_sine_is_loud_in_its_band_and_silence_is_zero()
    {
        const int n = 2048, rate = 48000;
        var window = Spectrum.Hann(n);
        var re = new float[n]; var im = new float[n];
        for (int i = 0; i < n; i++) re[i] = (float)Math.Sin(2 * Math.PI * 440 * i / rate) * window[i];
        Spectrum.Fft(re, im);
        var edges = Spectrum.BandEdges(48, 30, 16000, rate, n);
        var bands = new float[48];
        Spectrum.Bands(re, im, edges, bands);
        Assert.True(bands.Max() > 0.9f);

        var zr = new float[n]; var zi = new float[n];
        Spectrum.Fft(zr, zi);
        Spectrum.Bands(zr, zi, edges, bands);
        Assert.All(bands, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Smoothing_rises_fast_and_falls_slowly()
    {
        var shown = new float[] { 0, 1 };
        Spectrum.Smooth(shown, [1, 0]);
        Assert.True(shown[0] >= 0.5f);    // up quickly
        Assert.True(shown[1] >= 0.85f);   // down gently
    }

    [Fact]
    public void BassBeatDetector_multi_band_catches_kick_melody_and_ignores_silence()
    {
        const int n = 2048, rate = 48000;
        var window = Spectrum.Hann(n);
        var det = new BassBeatDetector();
        var re = new float[n];
        var im = new float[n];

        // 1. Silence (and sub-floor hiss) stays 0
        for (int f = 0; f < 5; f++)
        {
            for (int i = 0; i < n; i++) re[i] = (float)(0.0002 * Math.Sin(2 * Math.PI * 440 * i / rate) * window[i]);
            Array.Clear(im);
            Spectrum.Fft(re, im);
            Assert.Equal(0, det.Step(re, im, rate, n, 1.0 / 30));
        }

        // 2. Mid-band 880 Hz (piano/guitar/vocal) keeps Flow & gentle Impact alive even with zero bass
        for (int i = 0; i < n; i++) re[i] = (float)(0.7 * Math.Sin(2 * Math.PI * 880 * i / rate) * window[i]);
        Array.Clear(im);
        Spectrum.Fft(re, im);
        float midLevel = det.Step(re, im, rate, n, 1.0 / 30);
        Assert.True(midLevel > 0.05f, $"Expected mid-band to react, got {midLevel}");
        Assert.True(det.Flow > 0.05f, $"Expected Flow > 0.05 for 880Hz, got {det.Flow}");

        // Let cooldown & spring settle
        for (int f = 0; f < 10; f++)
        {
            Array.Clear(re); Array.Clear(im);
            Spectrum.Fft(re, im);
            det.Step(re, im, rate, n, 1.0 / 30);
        }

        // 3. High-frequency 6000 Hz (hi-hat) drives Sparkle without triggering Impact
        for (int i = 0; i < n; i++) re[i] = (float)(0.7 * Math.Sin(2 * Math.PI * 6000 * i / rate) * window[i]);
        Array.Clear(im);
        Spectrum.Fft(re, im);
        det.Step(re, im, rate, n, 1.0 / 30);
        Assert.True(det.Sparkle > 0.2f, $"Expected Sparkle > 0.2 for 6kHz, got {det.Sparkle}");
        Assert.True(det.Impact < 0.05f, $"Expected Impact < 0.05 for 6kHz, got {det.Impact}");

        // 4. Kick drum onset at 65 Hz drives spring Impact up strongly, then decays smoothly on silence
        for (int i = 0; i < n; i++) re[i] = (float)(0.9 * Math.Sin(2 * Math.PI * 65 * i / rate) * window[i]);
        Array.Clear(im);
        Spectrum.Fft(re, im);
        float kickBeat = det.Step(re, im, rate, n, 1.0 / 30);
        // Spring continues rising on the next frame before settling
        for (int i = 0; i < n; i++) re[i] = (float)(0.9 * Math.Sin(2 * Math.PI * 65 * i / rate) * window[i]);
        Array.Clear(im);
        Spectrum.Fft(re, im);
        kickBeat = Math.Max(kickBeat, det.Step(re, im, rate, n, 1.0 / 30));
        Assert.InRange(kickBeat, 0.3f, 1.0f);
        Assert.True(det.Impact >= 0.3f, $"Expected Impact >= 0.3 for 65Hz kick, got {det.Impact}");

        for (int f = 0; f < 4; f++)
        {
            Array.Clear(re); Array.Clear(im);
            Spectrum.Fft(re, im);
            det.Step(re, im, rate, n, 1.0 / 30);
        }
        Assert.InRange(det.Level, 0.01f, kickBeat);
    }
}
