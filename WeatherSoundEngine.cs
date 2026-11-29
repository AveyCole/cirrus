using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Cirrus
{
    public sealed class WeatherSoundEngine : IDisposable
    {
        public const int SampleRate = 44100;
        private const int Channels = 2;
        private const int BufferFrames = 2048;
        private const int BufferCount = 4;

        private volatile float _tgtRain = 0f;
        private volatile float _tgtWind = 0.22f;
        private volatile float _tgtSnow = 0f;
        private volatile float _tgtBirds = 0f;
        private volatile float _tgtCrickets = 0f;
        private volatile bool _isStorm = false;

        private float _curRain = 0f;
        private float _curWind = 0.22f;
        private float _curSnow = 0f;
        private float _curBirds = 0f;
        private float _curCrickets = 0f;

        private volatile bool _isPlaying;
        private volatile float _volume = 0.55f;
        private float _smoothGain = 0f;
        private volatile string _soundscapeLabel = "Gentle Breeze";
        private bool _disposed;

        private uint _rng = 0x51C3A92Du;

        private float _pL0, _pL1, _pL2, _pL3, _pL4, _pL5, _pL6;
        private float _pR0, _pR1, _pR2, _pR3, _pR4, _pR5, _pR6;

        private float _rainLpL, _rainLpR, _rainHpL, _rainHpR;
        private float _dropEnvL, _dropEnvR, _dropPhaseL, _dropPhaseR, _dropFreqL, _dropFreqR;
        private int _dropCooldownL, _dropCooldownR;

        private double _windLfo1, _windLfo2, _windLfo3;
        private float _windBp1L, _windBp2L, _windBp1R, _windBp2R;
        private float _snowLpL, _snowLpR;

        private struct ThunderBolt
        {
            public bool Active;
            public double Age;
            public double DelaySec;
            public double Duration;
            public float Intensity;
            public float Pan;
            public float Lp1L, Lp2L, Lp1R, Lp2R;
            public float CrackEnv;
        }
        private readonly ThunderBolt[] _thunders = new ThunderBolt[3];
        private int _pendingThunderTriggers = 0;
        private double _autoThunderTimer = 8.0;

        private bool _birdActive;
        private double _birdAge, _birdDur, _birdPhase, _birdCooldown = 3.5;
        private double _birdF0, _birdF1;
        private float _birdPan, _birdAmp;

        private double _crickLfo1, _crickLfo2, _crickLfo3;
        private double _crickCar1, _crickCar2, _crickCar3;

        private readonly float[] _echoL = new float[4410];
        private readonly float[] _echoR = new float[5290];
        private int _echoIdxL, _echoIdxR;

        private IntPtr _hWaveOut = IntPtr.Zero;
        private Thread _audioThread;
        private volatile bool _stopThread;
        private readonly AutoResetEvent _bufDoneEvent = new AutoResetEvent(false);
        private WaveOutProc _waveOutProcDelegate;
        private GCHandle[] _bufHandles;
        private short[][] _pcmBuffers;
        private IntPtr[] _hdrPtrs;

        public bool IsPlaying => _isPlaying;
        public string SoundscapeLabel => _soundscapeLabel;
        public float Volume
        {
            get => _volume;
            set => _volume = value < 0f ? 0f : (value > 1f ? 1f : value);
        }

        public void ApplyWeather(WeatherData data)
        {
            if (data == null) return;

            float windNorm = Clamp((float)(data.WindSpeedKmh / 48.0), 0.12f, 1.0f);
            float rain = 0f, snow = 0f, birds = 0f, crickets = 0f;
            bool storm = false;
            string label = "Gentle Breeze";

            switch (data.SceneKind)
            {
                case WeatherSceneKind.Drizzle:
                    rain = 0.28f;
                    label = "Soft Drizzle";
                    break;
                case WeatherSceneKind.Rain:
                    rain = 0.66f;
                    label = "Steady Rain";
                    break;
                case WeatherSceneKind.HeavyRain:
                    rain = 1.0f;
                    windNorm = Math.Max(windNorm, 0.55f);
                    label = "Heavy Rain";
                    break;
                case WeatherSceneKind.Thunderstorm:
                    rain = 0.92f;
                    windNorm = Math.Max(windNorm, 0.68f);
                    storm = true;
                    label = "Thunderstorm";
                    break;
                case WeatherSceneKind.Snow:
                    snow = 0.68f;
                    windNorm = Math.Max(windNorm, 0.30f);
                    label = "Quiet Snowfall";
                    break;
                case WeatherSceneKind.HeavySnow:
                    snow = 1.0f;
                    windNorm = Math.Max(windNorm, 0.58f);
                    label = "Winter Wind";
                    break;
                case WeatherSceneKind.Fog:
                    windNorm = Math.Min(windNorm, 0.25f);
                    label = "Misty Calm";
                    break;
                case WeatherSceneKind.Overcast:
                case WeatherSceneKind.Cloudy:
                    label = windNorm > 0.45f ? "Breezy Sky" : "Soft Wind";
                    break;
                default:
                    if (data.IsDay)
                    {
                        birds = data.TemperatureC >= 4.0 ? 0.85f : 0.25f;
                        label = windNorm > 0.50f ? "Open Breeze" : "Gentle Breeze";
                    }
                    else
                    {
                        if (data.TemperatureC >= 10.0)
                        {
                            crickets = 0.85f;
                            label = "Night Crickets";
                        }
                        else
                        {
                            label = "Quiet Night Air";
                        }
                    }
                    break;
            }

            _tgtRain = rain;
            _tgtWind = windNorm;
            _tgtSnow = snow;
            _tgtBirds = birds;
            _tgtCrickets = crickets;
            _isStorm = storm;
            _soundscapeLabel = label;
        }

        public void TriggerThunder(float panNormalized = 0.5f)
        {
            Interlocked.Increment(ref _pendingThunderTriggers);
        }

        public void Start()
        {
            if (_disposed) return;
            _isPlaying = true;
            if (_audioThread != null) return;

            _stopThread = false;
            _audioThread = new Thread(AudioLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "CirrusWeatherAudio"
            };
            _audioThread.Start();
        }

        public void SetPlaying(bool playing)
        {
            _isPlaying = playing;
            if (playing && _audioThread == null)
                Start();
        }

        public void TogglePlay()
        {
            SetPlaying(!_isPlaying);
        }

        private void SpawnThunder(double delaySec, float intensity)
        {
            int slot = 0;
            double maxAge = -1;
            for (int i = 0; i < _thunders.Length; i++)
            {
                if (!_thunders[i].Active) { slot = i; break; }
                if (_thunders[i].Age > maxAge) { maxAge = _thunders[i].Age; slot = i; }
            }

            _thunders[slot] = new ThunderBolt
            {
                Active = true,
                Age = 0,
                DelaySec = delaySec,
                Duration = 3.8 + NextRand() * 2.8,
                Intensity = intensity,
                Pan = (float)(NextRand() * 1.1 - 0.55),
                CrackEnv = intensity > 0.72f ? 0.85f : 0.35f
            };
        }

        public void RenderPreviewWav(string filePath, WeatherData weather, double seconds, bool includeThunder = false)
        {
            _isPlaying = true;
            _volume = 0.80f;
            _smoothGain = 0.80f;
            ApplyWeather(weather);
            _curRain = _tgtRain;
            _curWind = _tgtWind;
            _curSnow = _tgtSnow;
            _curBirds = _tgtBirds;
            _curCrickets = _tgtCrickets;
            if (includeThunder)
                SpawnThunder(0.35, 0.92f);

            int totalFrames = (int)(SampleRate * seconds);
            short[] pcm = new short[totalFrames * Channels];
            FillPcmBuffer(pcm);

            using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                int dataBytes = pcm.Length * 2;
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)Channels);
                bw.Write(SampleRate);
                bw.Write(SampleRate * Channels * 2);
                bw.Write((short)(Channels * 2));
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < pcm.Length; i++) bw.Write(pcm[i]);
            }
        }

        private void AudioLoop()
        {
            try
            {
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1,
                    nChannels = Channels,
                    nSamplesPerSec = SampleRate,
                    wBitsPerSample = 16,
                    nBlockAlign = (ushort)(Channels * 2),
                    nAvgBytesPerSec = SampleRate * Channels * 2,
                    cbSize = 0
                };

                _waveOutProcDelegate = WaveOutCallback;
                int res = waveOutOpen(out _hWaveOut, -1, ref fmt, _waveOutProcDelegate, IntPtr.Zero, 0x00030000);
                if (res != 0 || _hWaveOut == IntPtr.Zero) return;

                _pcmBuffers = new short[BufferCount][];
                _bufHandles = new GCHandle[BufferCount];
                _hdrPtrs = new IntPtr[BufferCount];
                int byteLen = BufferFrames * Channels * 2;

                for (int i = 0; i < BufferCount; i++)
                {
                    _pcmBuffers[i] = new short[BufferFrames * Channels];
                    _bufHandles[i] = GCHandle.Alloc(_pcmBuffers[i], GCHandleType.Pinned);
                    var hdr = new WAVEHDR
                    {
                        lpData = _bufHandles[i].AddrOfPinnedObject(),
                        dwBufferLength = (uint)byteLen,
                        dwFlags = 0
                    };
                    _hdrPtrs[i] = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WAVEHDR)));
                    Marshal.StructureToPtr(hdr, _hdrPtrs[i], false);
                    waveOutPrepareHeader(_hWaveOut, _hdrPtrs[i], (uint)Marshal.SizeOf(typeof(WAVEHDR)));

                    FillPcmBuffer(_pcmBuffers[i]);
                    waveOutWrite(_hWaveOut, _hdrPtrs[i], (uint)Marshal.SizeOf(typeof(WAVEHDR)));
                }

                while (!_stopThread)
                {
                    _bufDoneEvent.WaitOne(40);
                    if (_stopThread) break;

                    for (int i = 0; i < BufferCount; i++)
                    {
                        var hdr = (WAVEHDR)Marshal.PtrToStructure(_hdrPtrs[i], typeof(WAVEHDR));
                        if ((hdr.dwFlags & 0x00000001u) != 0)
                        {
                            FillPcmBuffer(_pcmBuffers[i]);
                            waveOutWrite(_hWaveOut, _hdrPtrs[i], (uint)Marshal.SizeOf(typeof(WAVEHDR)));
                        }
                    }
                }
            }
            catch
            {
            }
            finally
            {
                CleanupWaveOut();
            }
        }

        private void WaveOutCallback(IntPtr hwo, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
        {
            if (uMsg == 0x3BD) _bufDoneEvent.Set();
        }

        private void CleanupWaveOut()
        {
            if (_hWaveOut != IntPtr.Zero)
            {
                try { waveOutReset(_hWaveOut); } catch { }
                if (_hdrPtrs != null)
                {
                    for (int i = 0; i < _hdrPtrs.Length; i++)
                    {
                        if (_hdrPtrs[i] != IntPtr.Zero)
                        {
                            try { waveOutUnprepareHeader(_hWaveOut, _hdrPtrs[i], (uint)Marshal.SizeOf(typeof(WAVEHDR))); } catch { }
                            Marshal.FreeHGlobal(_hdrPtrs[i]);
                            _hdrPtrs[i] = IntPtr.Zero;
                        }
                    }
                }
                try { waveOutClose(_hWaveOut); } catch { }
                _hWaveOut = IntPtr.Zero;
            }
            if (_bufHandles != null)
            {
                for (int i = 0; i < _bufHandles.Length; i++)
                    if (_bufHandles[i].IsAllocated) _bufHandles[i].Free();
            }
        }

        private void FillPcmBuffer(short[] dst)
        {
            int frames = dst.Length / 2;
            float targetGain = _isPlaying ? _volume : 0f;

            while (Interlocked.Exchange(ref _pendingThunderTriggers, 0) > 0)
            {
                SpawnThunder(0.18 + NextRand() * 0.65, 0.72f + (float)NextRand() * 0.28f);
            }

            const double invSr = 1.0 / SampleRate;
            const float envSmooth = 0.00012f;

            for (int f = 0; f < frames; f++)
            {
                _smoothGain += (targetGain - _smoothGain) * 0.0006f;
                if (_smoothGain < 0.0001f && !_isPlaying)
                {
                    dst[f * 2] = 0;
                    dst[f * 2 + 1] = 0;
                    continue;
                }

                _curRain += (_tgtRain - _curRain) * envSmooth;
                _curWind += (_tgtWind - _curWind) * envSmooth;
                _curSnow += (_tgtSnow - _curSnow) * envSmooth;
                _curBirds += (_tgtBirds - _curBirds) * envSmooth;
                _curCrickets += (_tgtCrickets - _curCrickets) * envSmooth;

                float wL = (float)(NextRand() * 2.0 - 1.0);
                float wR = (float)(NextRand() * 2.0 - 1.0);
                float pinkL = NextPinkL(wL);
                float pinkR = NextPinkR(wR);

                float outL = 0f, outR = 0f;

                _windLfo1 += 0.11 * invSr * 6.2831853;
                _windLfo2 += 0.043 * invSr * 6.2831853;
                _windLfo3 += 0.17 * invSr * 6.2831853;
                float gustL = 0.55f + 0.30f * (float)Math.Sin(_windLfo1) + 0.15f * (float)Math.Sin(_windLfo2);
                float gustR = 0.55f + 0.30f * (float)Math.Sin(_windLfo1 + 0.9) + 0.15f * (float)Math.Sin(_windLfo3);

                float windCutoffL = 0.025f + _curWind * 0.065f * gustL;
                float windCutoffR = 0.025f + _curWind * 0.065f * gustR;
                _windBp1L += (pinkL - _windBp1L) * windCutoffL;
                _windBp2L += (_windBp1L - _windBp2L) * (windCutoffL * 0.55f);
                _windBp1R += (pinkR - _windBp1R) * windCutoffR;
                _windBp2R += (_windBp1R - _windBp2R) * (windCutoffR * 0.55f);

                float breezeL = (_windBp1L - _windBp2L * 0.65f) * (0.36f + _curWind * 0.62f) * gustL;
                float breezeR = (_windBp1R - _windBp2R * 0.65f) * (0.36f + _curWind * 0.62f) * gustR;
                outL += breezeL;
                outR += breezeR;

                if (_curSnow > 0.01f)
                {
                    _snowLpL += (pinkL - _snowLpL) * 0.014f;
                    _snowLpR += (pinkR - _snowLpR) * 0.014f;
                    float snowAmp = _curSnow * (0.28f + 0.25f * _curWind);
                    outL += _snowLpL * snowAmp * (0.8f + 0.3f * gustL);
                    outR += _snowLpR * snowAmp * (0.8f + 0.3f * gustR);
                }

                if (_curRain > 0.01f)
                {
                    float rainCut = 0.18f + _curRain * 0.28f;
                    _rainLpL += ((pinkL * 0.72f + wL * 0.28f) - _rainLpL) * rainCut;
                    _rainLpR += ((pinkR * 0.72f + wR * 0.28f) - _rainLpR) * rainCut;
                    _rainHpL += (_rainLpL - _rainHpL) * 0.012f;
                    _rainHpR += (_rainLpR - _rainHpR) * 0.012f;

                    float sheetL = (_rainLpL - _rainHpL) * _curRain * 0.44f * (0.88f + 0.16f * gustL);
                    float sheetR = (_rainLpR - _rainHpR) * _curRain * 0.44f * (0.88f + 0.16f * gustR);

                    if (--_dropCooldownL <= 0)
                    {
                        _dropEnvL = (0.12f + (float)NextRand() * 0.24f) * (0.5f + 0.6f * _curRain);
                        _dropFreqL = 850f + (float)NextRand() * 2400f;
                        _dropPhaseL = 0f;
                        int baseGap = (int)(SampleRate * (0.045 - _curRain * 0.032));
                        _dropCooldownL = Math.Max(140, (int)(baseGap * (0.4 + NextRand() * 1.4)));
                    }
                    if (--_dropCooldownR <= 0)
                    {
                        _dropEnvR = (0.12f + (float)NextRand() * 0.24f) * (0.5f + 0.6f * _curRain);
                        _dropFreqR = 850f + (float)NextRand() * 2400f;
                        _dropPhaseR = 0f;
                        int baseGap = (int)(SampleRate * (0.045 - _curRain * 0.032));
                        _dropCooldownR = Math.Max(140, (int)(baseGap * (0.4 + NextRand() * 1.4)));
                    }

                    float tapL = 0f, tapR = 0f;
                    if (_dropEnvL > 0.001f)
                    {
                        _dropPhaseL += _dropFreqL * (float)(6.2831853 * invSr);
                        tapL = (float)Math.Sin(_dropPhaseL) * _dropEnvL * 0.16f;
                        _dropEnvL *= 0.992f;
                    }
                    if (_dropEnvR > 0.001f)
                    {
                        _dropPhaseR += _dropFreqR * (float)(6.2831853 * invSr);
                        tapR = (float)Math.Sin(_dropPhaseR) * _dropEnvR * 0.16f;
                        _dropEnvR *= 0.992f;
                    }

                    outL += sheetL + tapL;
                    outR += sheetR + tapR;
                }

                if (_isStorm)
                {
                    _autoThunderTimer -= invSr;
                    if (_autoThunderTimer <= 0)
                    {
                        SpawnThunder(0.1, 0.55f + (float)NextRand() * 0.35f);
                        _autoThunderTimer = 9.0 + NextRand() * 11.0;
                    }
                }
                for (int i = 0; i < _thunders.Length; i++)
                {
                    if (!_thunders[i].Active) continue;
                    var tb = _thunders[i];
                    tb.Age += invSr;
                    if (tb.Age >= tb.DelaySec)
                    {
                        double t = tb.Age - tb.DelaySec;
                        if (t > tb.Duration)
                        {
                            tb.Active = false;
                        }
                        else
                        {
                            double norm = t / tb.Duration;
                            double att = Math.Min(1.0, t / 0.14);
                            double rollMod = 0.62 + 0.38 * Math.Sin(t * 5.2 + i * 2.1) * Math.Cos(t * 2.3);
                            double env = att * Math.Pow(1.0 - norm, 1.85) * rollMod * tb.Intensity;

                            float cut = (float)(0.011 + 0.022 * (1.0 - norm));
                            tb.Lp1L += (pinkL - tb.Lp1L) * cut;
                            tb.Lp2L += (tb.Lp1L - tb.Lp2L) * (cut * 0.85f);
                            tb.Lp1R += (pinkR - tb.Lp1R) * cut;
                            tb.Lp2R += (tb.Lp1R - tb.Lp2R) * (cut * 0.85f);

                            float crack = 0f;
                            if (tb.CrackEnv > 0.005f)
                            {
                                crack = pinkL * tb.CrackEnv * 0.25f;
                                tb.CrackEnv *= 0.9994f;
                            }

                            float tl = (tb.Lp2L * 2.9f + crack) * (float)env * (0.65f - tb.Pan * 0.35f);
                            float tr = (tb.Lp2R * 2.9f + crack) * (float)env * (0.65f + tb.Pan * 0.35f);
                            outL += tl;
                            outR += tr;
                        }
                    }
                    _thunders[i] = tb;
                }

                if (_curBirds > 0.05f && _curRain < 0.15f)
                {
                    if (!_birdActive)
                    {
                        _birdCooldown -= invSr;
                        if (_birdCooldown <= 0)
                        {
                            _birdActive = true;
                            _birdAge = 0;
                            _birdDur = 0.14 + NextRand() * 0.20;
                            _birdF0 = 2400 + NextRand() * 1400;
                            _birdF1 = _birdF0 + (NextRand() > 0.5 ? 650 : -550) * (0.4 + NextRand() * 0.6);
                            _birdPhase = 0;
                            _birdPan = (float)(NextRand() * 1.4 - 0.7);
                            _birdAmp = (0.022f + (float)NextRand() * 0.026f) * _curBirds;
                            _birdCooldown = NextRand() < 0.42 ? (0.18 + NextRand() * 0.22) : (3.2 + NextRand() * 5.8);
                        }
                    }
                    else
                    {
                        _birdAge += invSr;
                        if (_birdAge >= _birdDur)
                        {
                            _birdActive = false;
                        }
                        else
                        {
                            double u = _birdAge / _birdDur;
                            double env = Math.Sin(u * Math.PI);
                            env *= env;
                            double freq = _birdF0 + (_birdF1 - _birdF0) * (u * u) + Math.Sin(u * 24.0) * 65.0;
                            _birdPhase += freq * 6.2831853 * invSr;
                            float bs = (float)(Math.Sin(_birdPhase) * env * _birdAmp);
                            outL += bs * (0.5f - _birdPan * 0.4f);
                            outR += bs * (0.5f + _birdPan * 0.4f);
                        }
                    }
                }

                if (_curCrickets > 0.04f && _curRain < 0.15f)
                {
                    _crickLfo1 += 2.35 * invSr; if (_crickLfo1 >= 1.0) _crickLfo1 -= 1.0;
                    _crickLfo2 += 2.08 * invSr; if (_crickLfo2 >= 1.0) _crickLfo2 -= 1.0;
                    _crickLfo3 += 2.62 * invSr; if (_crickLfo3 >= 1.0) _crickLfo3 -= 1.0;

                    _crickCar1 += 4180.0 * 6.2831853 * invSr;
                    _crickCar2 += 4310.0 * 6.2831853 * invSr;
                    _crickCar3 += 3960.0 * 6.2831853 * invSr;

                    float c1 = CricketPulse(_crickLfo1, _crickCar1) * 0.022f;
                    float c2 = CricketPulse(_crickLfo2, _crickCar2) * 0.019f;
                    float c3 = CricketPulse(_crickLfo3, _crickCar3) * 0.016f;

                    outL += (c1 * 0.85f + c2 * 0.35f + c3 * 0.65f) * _curCrickets;
                    outR += (c1 * 0.30f + c2 * 0.88f + c3 * 0.55f) * _curCrickets;
                }

                float eL = _echoL[_echoIdxL];
                float eR = _echoR[_echoIdxR];
                _echoL[_echoIdxL] = outL * 0.35f + eR * 0.22f;
                _echoR[_echoIdxR] = outR * 0.35f + eL * 0.22f;
                if (++_echoIdxL >= _echoL.Length) _echoIdxL = 0;
                if (++_echoIdxR >= _echoR.Length) _echoIdxR = 0;

                float finalL = (float)Math.Tanh((outL + eL * 0.22f) * _smoothGain * 1.15f);
                float finalR = (float)Math.Tanh((outR + eR * 0.22f) * _smoothGain * 1.15f);

                dst[f * 2] = (short)(finalL * 32000f);
                dst[f * 2 + 1] = (short)(finalR * 32000f);
            }
        }

        private static float CricketPulse(double lfo, double carrierPhase)
        {
            if (lfo > 0.38) return 0f;
            double sub = (lfo / 0.38) * 3.0;
            double frac = sub - Math.Floor(sub);
            double env = Math.Sin(frac * Math.PI);
            env *= env;
            return (float)(Math.Sin(carrierPhase) * env);
        }

        private float NextPinkL(float white)
        {
            _pL0 = 0.99886f * _pL0 + white * 0.0555179f;
            _pL1 = 0.99332f * _pL1 + white * 0.0750759f;
            _pL2 = 0.96900f * _pL2 + white * 0.1538520f;
            _pL3 = 0.86650f * _pL3 + white * 0.3104856f;
            _pL4 = 0.55000f * _pL4 + white * 0.5329522f;
            _pL5 = -0.7616f * _pL5 - white * 0.0168980f;
            float pink = _pL0 + _pL1 + _pL2 + _pL3 + _pL4 + _pL5 + _pL6 + white * 0.5362f;
            _pL6 = white * 0.115926f;
            return pink * 0.14f;
        }

        private float NextPinkR(float white)
        {
            _pR0 = 0.99886f * _pR0 + white * 0.0555179f;
            _pR1 = 0.99332f * _pR1 + white * 0.0750759f;
            _pR2 = 0.96900f * _pR2 + white * 0.1538520f;
            _pR3 = 0.86650f * _pR3 + white * 0.3104856f;
            _pR4 = 0.55000f * _pR4 + white * 0.5329522f;
            _pR5 = -0.7616f * _pR5 - white * 0.0168980f;
            float pink = _pR0 + _pR1 + _pR2 + _pR3 + _pR4 + _pR5 + _pR6 + white * 0.5362f;
            _pR6 = white * 0.115926f;
            return pink * 0.14f;
        }

        private double NextRand()
        {
            _rng ^= _rng << 13;
            _rng ^= _rng >> 17;
            _rng ^= _rng << 5;
            return (_rng & 0x00FFFFFF) / 16777216.0;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopThread = true;
            _bufDoneEvent.Set();
            if (_audioThread != null)
            {
                try { _audioThread.Join(600); } catch { }
                _audioThread = null;
            }
            _bufDoneEvent.Dispose();
        }

        private delegate void WaveOutProc(IntPtr hwo, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, WaveOutProc dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hwo);
    }
}
