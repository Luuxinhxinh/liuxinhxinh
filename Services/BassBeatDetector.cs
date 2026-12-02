namespace DynamicIsland.Services;

/// <summary>
/// Unified Multi-Band Audio-Reactive Engine from FFT bins:
/// 1. Log-compressed magnitudes log(1 + gamma * |X|) with absolute noise floor.
/// 2. 3-band split: Low (40–150 Hz kick/sub-bass), Mid (250–2500 Hz piano/guitar/vocal), High (4–14 kHz HFC sparkle).
/// 3. Independent 2.5s sliding-peak AGC with floor clamping + dual-cooldown impulse + critically-damped spring + dt-normalized AR envelopes.
/// 4. Non-linear output mapping: Impact, Flow, Sparkle, and unified Level in [0, 1].
/// </summary>
public sealed class BassBeatDetector
{
    public const double LowMinHz = 40.0;
    public const double LowMaxHz = 180.0;
    public const double MidMinHz = 180.0;
    public const double MidMaxHz = 4000.0;
    public const double HighMinHz = 4000.0;
    public const double HighMaxHz = 16000.0;

    // Keep legacy aliases for compatibility
    public const double MinHz = LowMinHz;
    public const double MaxHz = LowMaxHz;

    private const double Gamma = 45.0;
    private const double NoiseFloorMag = 0.0006;

    // Absolute minimum peaks prevent AGC from amplifying silence/hiss into jitter
    private const double MinBassFluxPeak = 0.020;
    private const double MinMidFluxPeak = 0.030;
    private const double MinVocalPeak = 0.080;
    private const double MinHighPeak = 0.020;

    private const double Stiffness = 220.0;
    private const double Damping = 22.0;
    private const double SpringStrength = 18.0;

    private float[] _prevLogMags = [];
    private int _prevStartBin;
    private int _prevCount;

    private double _bassPeak = MinBassFluxPeak;
    private double _midPeak = MinMidFluxPeak;
    private double _vocalPeak = MinVocalPeak;
    private double _highPeak = MinHighPeak;

    private double _bassCooldown;
    private double _midCooldown;
    private double _springPos;
    private double _springVel;
    private double _vocalEnv;
    private double _highEnv;

    /// <summary>Unified reactive level in [0, 1] combining kick/instrument impact with vocal/melody flow.</summary>
    public float Level { get; private set; }
    /// <summary>Damped-spring impact layer (kick + instrument pluck) in [0, 1].</summary>
    public float Impact { get; private set; }
    /// <summary>Smooth sustain/vocal flow layer in [0, 1].</summary>
    public float Flow { get; private set; }
    /// <summary>Fast high-frequency sparkle/hi-hat layer in [0, 1].</summary>
    public float Sparkle { get; private set; }

    public void Reset()
    {
        Array.Clear(_prevLogMags);
        _bassPeak = MinBassFluxPeak;
        _midPeak = MinMidFluxPeak;
        _vocalPeak = MinVocalPeak;
        _highPeak = MinHighPeak;
        _bassCooldown = 0;
        _midCooldown = 0;
        _springPos = 0;
        _springVel = 0;
        _vocalEnv = 0;
        _highEnv = 0;
        Level = 0;
        Impact = 0;
        Flow = 0;
        Sparkle = 0;
    }

    /// <summary>Processes one FFT frame and returns the unified reactive level in [0, 1].</summary>
    public float Step(float[] re, float[] im, int sampleRate, int fftSize, double dt)
    {
        if (re.Length < fftSize || im.Length < fftSize || sampleRate <= 0 || fftSize <= 0)
        {
            Reset();
            return 0;
        }

        dt = Math.Clamp(dt, 1.0 / 240.0, 0.04);
        double binHz = (double)sampleRate / fftSize;
        int maxBin = fftSize / 2 - 1;

        int lowStart = Math.Clamp((int)Math.Floor(LowMinHz / binHz), 1, maxBin);
        int lowEnd = Math.Clamp((int)Math.Ceiling(LowMaxHz / binHz), lowStart, maxBin);
        int midStart = Math.Clamp((int)Math.Floor(MidMinHz / binHz), 1, maxBin);
        int midEnd = Math.Clamp((int)Math.Ceiling(MidMaxHz / binHz), midStart, maxBin);
        int highStart = Math.Clamp((int)Math.Floor(HighMinHz / binHz), 1, maxBin);
        int highEnd = Math.Clamp((int)Math.Ceiling(HighMaxHz / binHz), highStart, maxBin);

        int allStart = lowStart;
        int allEnd = highEnd;
        int count = allEnd - allStart + 1;
        if (_prevLogMags.Length != count || _prevStartBin != allStart || _prevCount != count)
        {
            _prevLogMags = new float[count];
            _prevStartBin = allStart;
            _prevCount = count;
        }

        double fluxBass = 0, fluxMid = 0, sumMid = 0, hfcHigh = 0;
        for (int k = allStart; k <= allEnd; k++)
        {
            double power = (double)re[k] * re[k] + (double)im[k] * im[k];
            double mag = Math.Sqrt(power) * 4.0 / fftSize;
            if (mag < NoiseFloorMag) mag = 0;

            double logMag = mag > 0 ? Math.Log(1.0 + Gamma * mag) : 0;
            int idx = k - allStart;
            double diff = logMag - _prevLogMags[idx];
            _prevLogMags[idx] = (float)logMag;

            if (k >= lowStart && k <= lowEnd)
            {
                if (diff > 0) fluxBass += diff;
            }
            else if (k >= midStart && k <= midEnd)
            {
                if (diff > 0) fluxMid += diff;
                sumMid += logMag;
            }
            else if (k >= highStart && k <= highEnd)
            {
                double freqWeight = (double)(k - highStart + 1) / Math.Max(1, highEnd - highStart + 1);
                hfcHigh += logMag * freqWeight;
            }
        }

        double rmsVocal = sumMid / Math.Sqrt(Math.Max(1, midEnd - midStart + 1));
        double highAvg = hfcHigh / Math.Sqrt(Math.Max(1, highEnd - highStart + 1));

        // 2. Independent 1.8s sliding-peak AGC with floor clamping + light noise gate
        double normBass = NormalizeWithGate(fluxBass, ref _bassPeak, MinBassFluxPeak, gate: 0.05, dt);
        double normMid = NormalizeWithGate(fluxMid, ref _midPeak, MinMidFluxPeak, gate: 0.05, dt);
        double normVocal = NormalizeWithGate(rmsVocal, ref _vocalPeak, MinVocalPeak, gate: 0.04, dt);
        double normHigh = NormalizeWithGate(highAvg, ref _highPeak, MinHighPeak, gate: 0.05, dt);

        // 3. Dense dual-cooldown impulses: both Bass and Mid/Vocal transients drive Impact rapidly
        _bassCooldown = Math.Max(0, _bassCooldown - dt);
        _midCooldown = Math.Max(0, _midCooldown - dt);

        double impulse = 0;
        if (normBass > 0.10 && _bassCooldown <= 0)
        {
            impulse += normBass * 1.0;
            _bassCooldown = 0.095;
        }
        if (normMid > 0.10 && _midCooldown <= 0)
        {
            impulse += normMid * 0.78;
            _midCooldown = 0.070;
        }
        impulse = Math.Min(1.35, impulse);

        // Sub-stepped snappy spring for dense, frame-rate-independent scale/bounce
        _springVel += impulse * SpringStrength;
        int substeps = Math.Max(1, (int)Math.Ceiling(dt / 0.008));
        double subDt = dt / substeps;
        for (int s = 0; s < substeps; s++)
        {
            double springForce = -Stiffness * _springPos - Damping * _springVel;
            _springVel += springForce * subDt;
            _springPos = Math.Clamp(_springPos + _springVel * subDt, 0.0, 1.25);
        }
        if (_springPos < 1e-4 && Math.Abs(_springVel) < 1e-4 && impulse == 0)
        {
            _springPos = 0;
            _springVel = 0;
        }

        // Fast, punchy Attack/Release envelopes so every vocal syllable & instrument note pulses
        double flowTarget = Math.Clamp(normVocal * 0.75 + normMid * 0.35 + normHigh * 0.25, 0.0, 1.0);
        _vocalEnv = SmoothAR(_vocalEnv, flowTarget, tauAttack: 0.012, tauRelease: 0.11, dt);
        _highEnv = SmoothAR(_highEnv, normHigh, tauAttack: 0.006, tauRelease: 0.055, dt);

        // 4. Dense full-band output mapping (any audible sound drives vivid reaction)
        Impact = (float)Math.Pow(Math.Clamp(_springPos, 0.0, 1.0), 1.15);
        Flow = (float)Math.Pow(Math.Clamp(_vocalEnv, 0.0, 1.0), 1.15);
        Sparkle = (float)Math.Pow(Math.Clamp(_highEnv, 0.0, 1.0), 1.25);
        Level = Math.Clamp(Math.Max(Impact, Flow * 0.90f + Sparkle * 0.35f) + 0.18f * Math.Min(Impact, Flow), 0f, 1f);
        return Level;
    }

    private static double NormalizeWithGate(double value, ref double rollingPeak, double minPeak, double gate, double dt)
    {
        double decay = Math.Exp(-dt / 1.8);
        rollingPeak = Math.Max(minPeak, Math.Max(value, rollingPeak * decay));
        double norm = Math.Clamp(value / rollingPeak, 0.0, 1.0);
        if (norm < gate) return 0.0;
        return Math.Clamp((norm - gate) / (1.0 - gate), 0.0, 1.0);
    }

    private static double SmoothAR(double current, double target, double tauAttack, double tauRelease, double dt)
    {
        double tau = target > current ? tauAttack : tauRelease;
        double alpha = 1.0 - Math.Exp(-dt / tau);
        double next = current + (target - current) * alpha;
        return next < 1e-4 && target == 0 ? 0.0 : next;
    }
}
