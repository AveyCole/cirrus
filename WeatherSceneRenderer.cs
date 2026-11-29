using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Cirrus
{
    public sealed class WeatherSceneRenderer : IDisposable
    {
        private const int SkyBufW = 480;
        private const int SkyBufH = 270;

        public event Action<float> LightningStruck;

        private readonly Bitmap _skyBitmap;
        private readonly int[] _skyPixels;
        private readonly float[] _noiseGrid;
        private readonly Random _rng = new Random(42099);

        private float _curSolarElev = 0.45f;
        private float _curCloudCover = 0.35f;
        private float _curStorminess = 0.0f;
        private float _curRainIntensity = 0.0f;
        private float _curSnowIntensity = 0.0f;
        private float _curFogIntensity = 0.0f;
        private float _curAuroraIntensity = 0.0f;
        private float _curHeatHaze = 0.0f;
        private float _curWindSpeed = 12.0f;
        private float _curWindDirX = 1.0f;
        private bool _hasTarget = false;

        private float _tgtSolarElev = 0.45f;
        private float _tgtCloudCover = 0.35f;
        private float _tgtStorminess = 0.0f;
        private float _tgtRainIntensity = 0.0f;
        private float _tgtSnowIntensity = 0.0f;
        private float _tgtFogIntensity = 0.0f;
        private float _tgtAuroraIntensity = 0.0f;
        private float _tgtHeatHaze = 0.0f;
        private float _tgtWindSpeed = 12.0f;
        private float _tgtWindDirX = 1.0f;
        private float _sunAzimuth = 0.5f;
        private float _lunarPhase = 0.35f;        // 0 = New, 0.25 = First Quarter, 0.5 = Full, 0.75 = Last Quarter
        private float _lunarIllumination = 0.5f;  // 0..1 illuminated fraction
        private float _latitudeDeg = 34.7f;       // Used for Northern/Southern hemisphere moon orientation
        private Bitmap _moonBitmap;
        private float _moonCachePhase = -1f;
        private int _moonCacheHemi = 0;

        private float _time = 0f;
        private float _cloudScrollX = 0f;
        private float _cloudScrollY = 0f;
        private int _frameCounter = 0;

        private float _lightningTimer = 4.5f;
        private float _flashIntensity = 0f;
        private float _flashX = 0.5f;
        private int _flashSubFlickers = 0;
        private PointF[] _boltMain;
        private PointF[][] _boltBranches;

        private struct Star
        {
            public float X, Y, Size, Phase, Speed, Brightness;
            public byte R, G, B;
        }
        private readonly Star[] _stars;

        private struct RainDrop
        {
            public float X, Y, Z, Len, Speed;
        }
        private readonly RainDrop[] _rainDrops;

        private struct GlassBead
        {
            public float X, Y, Radius, Speed, WobblePhase, Alpha;
        }
        private readonly GlassBead[] _glassBeads;

        private struct SnowFlake
        {
            public float X, Y, Z, Size, Speed, SwayPhase, SwayAmp, SwayFreq;
        }
        private readonly SnowFlake[] _snowFlakes;

        private struct FogBand
        {
            public float Y, Height, Speed, Offset, Alpha;
        }
        private readonly FogBand[] _fogBands;

        public WeatherSceneRenderer()
        {
            _skyBitmap = new Bitmap(SkyBufW, SkyBufH, PixelFormat.Format32bppPArgb);
            _skyPixels = new int[SkyBufW * SkyBufH];

            _noiseGrid = new float[256 * 256];
            var nr = new Random(19980708);
            for (int i = 0; i < _noiseGrid.Length; i++)
                _noiseGrid[i] = (float)nr.NextDouble();

            _stars = new Star[190];
            for (int i = 0; i < _stars.Length; i++)
            {
                float y = (float)Math.Pow(_rng.NextDouble(), 1.45) * 0.72f;
                int tint = _rng.Next(10);
                byte r = 240, g = 244, b = 255;
                if (tint == 0) { r = 255; g = 224; b = 185; }
                else if (tint <= 2) { r = 198; g = 222; b = 255; }
                else if (tint == 3) { r = 255; g = 246; b = 215; }

                _stars[i] = new Star
                {
                    X = (float)_rng.NextDouble(),
                    Y = y,
                    Size = 0.7f + (float)Math.Pow(_rng.NextDouble(), 3.0) * 1.9f,
                    Phase = (float)(_rng.NextDouble() * Math.PI * 2),
                    Speed = 1.1f + (float)_rng.NextDouble() * 2.6f,
                    Brightness = 0.35f + (float)_rng.NextDouble() * 0.65f,
                    R = r, G = g, B = b
                };
            }

            _rainDrops = new RainDrop[360];
            for (int i = 0; i < _rainDrops.Length; i++)
            {
                float z = (float)_rng.NextDouble();
                _rainDrops[i] = new RainDrop
                {
                    X = (float)_rng.NextDouble(),
                    Y = (float)_rng.NextDouble(),
                    Z = z,
                    Len = 0.018f + z * 0.048f,
                    Speed = 0.75f + z * 1.25f
                };
            }

            _glassBeads = new GlassBead[42];
            for (int i = 0; i < _glassBeads.Length; i++)
            {
                _glassBeads[i] = new GlassBead
                {
                    X = (float)_rng.NextDouble(),
                    Y = (float)_rng.NextDouble(),
                    Radius = 1.6f + (float)Math.Pow(_rng.NextDouble(), 2.0) * 3.8f,
                    Speed = 0.004f + (float)_rng.NextDouble() * 0.022f,
                    WobblePhase = (float)(_rng.NextDouble() * Math.PI * 2),
                    Alpha = 0.25f + (float)_rng.NextDouble() * 0.45f
                };
            }

            _snowFlakes = new SnowFlake[260];
            for (int i = 0; i < _snowFlakes.Length; i++)
            {
                float z = (float)_rng.NextDouble();
                _snowFlakes[i] = new SnowFlake
                {
                    X = (float)_rng.NextDouble(),
                    Y = (float)_rng.NextDouble(),
                    Z = z,
                    Size = 1.2f + (float)Math.Pow(z, 1.8) * 6.5f,
                    Speed = 0.035f + z * 0.11f,
                    SwayPhase = (float)(_rng.NextDouble() * Math.PI * 2),
                    SwayAmp = 0.012f + (1f - z * 0.4f) * 0.025f,
                    SwayFreq = 0.6f + (float)_rng.NextDouble() * 1.1f
                };
            }

            _fogBands = new FogBand[7];
            for (int i = 0; i < _fogBands.Length; i++)
            {
                _fogBands[i] = new FogBand
                {
                    Y = 0.36f + i * 0.105f,
                    Height = 0.22f + (i % 3) * 0.06f,
                    Speed = (i % 2 == 0 ? 1f : -0.7f) * (0.012f + i * 0.003f),
                    Offset = (float)_rng.NextDouble(),
                    Alpha = 0.16f + (i / 7f) * 0.22f
                };
            }

            ComputeLunarPhase(DateTime.UtcNow);
            RebuildSkyBuffer();
        }

        public float CurrentSkyLuminance { get; private set; } = 0.42f;

        public void ApplyWeather(WeatherData data, bool snapImmediately = false, float? overrideSolarElev = null, float aurora = 0f, float heatHaze = 0f, float? overrideAzimuth = null)
        {
            if (data == null) return;

            if (data.Location != null)
                _latitudeDeg = (float)data.Location.Latitude;
            ComputeLunarPhase(DateTime.UtcNow);

            float elev;
            DateTime locNow = data.LocationLocalNow;
            double nowMin = locNow.TimeOfDay.TotalMinutes;
            double srMin = data.Sunrise != default(DateTime) ? data.Sunrise.TimeOfDay.TotalMinutes : 390;
            double ssMin = data.Sunset != default(DateTime) ? data.Sunset.TimeOfDay.TotalMinutes : 1080;
            if (ssMin <= srMin + 60) { srMin = 390; ssMin = 1080; }

            if (overrideSolarElev.HasValue)
            {
                elev = overrideSolarElev.Value;
                _sunAzimuth = overrideAzimuth.HasValue ? overrideAzimuth.Value : (elev > 0.35f ? 0.68f : 0.28f);
            }
            else if (nowMin >= srMin && nowMin <= ssMin)
            {
                double p = (nowMin - srMin) / (ssMin - srMin);
                elev = (float)Math.Sin(p * Math.PI);
                _sunAzimuth = (float)(0.16 + p * 0.68);
            }
            else
            {
                double distToHorizon = Math.Min(
                    Math.Min(Math.Abs(nowMin - srMin), Math.Abs(nowMin - (srMin + 1440))),
                    Math.Min(Math.Abs(nowMin - ssMin), Math.Abs(nowMin - (ssMin - 1440))));
                elev = -(float)Clamp(distToHorizon / 110.0, 0.02, 1.0);
                _sunAzimuth = 0.74f;
            }

            _tgtSolarElev = elev;
            _tgtWindSpeed = (float)Clamp(data.WindSpeedKmh, 2.0, 75.0);
            _tgtWindDirX = Math.Sin(data.WindDirectionDeg * Math.PI / 180.0) >= 0 ? 1f : -1f;

            float baseCloud = Clamp(data.CloudCoverPercent / 100f, 0f, 1f);
            float rain = 0f, snow = 0f, fog = 0f, storm = 0f;

            switch (data.SceneKind)
            {
                case WeatherSceneKind.Clear:
                    baseCloud = Math.Min(baseCloud, 0.16f);
                    break;
                case WeatherSceneKind.PartlyCloudy:
                    baseCloud = Clamp(Math.Max(baseCloud, 0.36f), 0.32f, 0.62f);
                    break;
                case WeatherSceneKind.Cloudy:
                    baseCloud = Clamp(Math.Max(baseCloud, 0.68f), 0.62f, 0.84f);
                    break;
                case WeatherSceneKind.Overcast:
                    baseCloud = Math.Max(baseCloud, 0.90f);
                    storm = 0.28f;
                    break;
                case WeatherSceneKind.Fog:
                    baseCloud = Math.Max(baseCloud, 0.72f);
                    fog = 0.92f;
                    break;
                case WeatherSceneKind.Drizzle:
                    baseCloud = Math.Max(baseCloud, 0.86f);
                    rain = 0.34f;
                    fog = 0.32f;
                    storm = 0.38f;
                    break;
                case WeatherSceneKind.Rain:
                    baseCloud = Math.Max(baseCloud, 0.92f);
                    rain = 0.68f;
                    fog = 0.24f;
                    storm = 0.58f;
                    break;
                case WeatherSceneKind.HeavyRain:
                    baseCloud = 1.0f;
                    rain = 1.0f;
                    fog = 0.36f;
                    storm = 0.78f;
                    break;
                case WeatherSceneKind.Snow:
                    baseCloud = Math.Max(baseCloud, 0.82f);
                    snow = 0.62f;
                    fog = 0.28f;
                    storm = 0.20f;
                    break;
                case WeatherSceneKind.HeavySnow:
                    baseCloud = 0.98f;
                    snow = 1.0f;
                    fog = 0.45f;
                    storm = 0.35f;
                    break;
                case WeatherSceneKind.Thunderstorm:
                    baseCloud = 1.0f;
                    rain = 0.96f;
                    fog = 0.30f;
                    storm = 1.0f;
                    break;
            }

            _tgtCloudCover = baseCloud;
            _tgtRainIntensity = rain;
            _tgtSnowIntensity = snow;
            _tgtFogIntensity = fog;
            _tgtStorminess = storm;
            _tgtAuroraIntensity = aurora;
            _tgtHeatHaze = heatHaze;

            if (storm < 0.75f || snapImmediately)
            {
                _flashIntensity = 0f;
                _flashSubFlickers = 0;
                _boltMain = null;
                _boltBranches = null;
            }

            if (snapImmediately || !_hasTarget)
            {
                _curSolarElev = _tgtSolarElev;
                _curCloudCover = _tgtCloudCover;
                _curRainIntensity = _tgtRainIntensity;
                _curSnowIntensity = _tgtSnowIntensity;
                _curFogIntensity = _tgtFogIntensity;
                _curStorminess = _tgtStorminess;
                _curAuroraIntensity = _tgtAuroraIntensity;
                _curHeatHaze = _tgtHeatHaze;
                _curWindSpeed = _tgtWindSpeed;
                _curWindDirX = _tgtWindDirX;
                _hasTarget = true;
                RebuildSkyBuffer();
            }
        }

        public void Update(float dt)
        {
            if (dt > 0.1f) dt = 0.1f;
            _time += dt;
            _frameCounter++;

            float lerp = 1f - (float)Math.Exp(-dt * 2.2f);
            _curSolarElev = Lerp(_curSolarElev, _tgtSolarElev, lerp);
            _curCloudCover = Lerp(_curCloudCover, _tgtCloudCover, lerp);
            _curRainIntensity = Lerp(_curRainIntensity, _tgtRainIntensity, lerp);
            _curSnowIntensity = Lerp(_curSnowIntensity, _tgtSnowIntensity, lerp);
            _curFogIntensity = Lerp(_curFogIntensity, _tgtFogIntensity, lerp);
            _curStorminess = Lerp(_curStorminess, _tgtStorminess, lerp);
            _curAuroraIntensity = Lerp(_curAuroraIntensity, _tgtAuroraIntensity, lerp);
            _curHeatHaze = Lerp(_curHeatHaze, _tgtHeatHaze, lerp);
            _curWindSpeed = Lerp(_curWindSpeed, _tgtWindSpeed, lerp);
            _curWindDirX = Lerp(_curWindDirX, _tgtWindDirX, lerp);

            float cloudVel = (0.010f + _curWindSpeed * 0.0012f) * (_curWindDirX >= 0 ? 1f : -1f);
            _cloudScrollX += cloudVel * dt;
            _cloudScrollY += 0.0035f * dt;

            if (_curRainIntensity > 0.02f)
            {
                float windSlant = _curWindDirX * (0.06f + _curWindSpeed * 0.0045f);
                for (int i = 0; i < _rainDrops.Length; i++)
                {
                    var r = _rainDrops[i];
                    float spd = r.Speed * (0.75f + _curRainIntensity * 0.7f);
                    r.Y += spd * dt;
                    r.X += windSlant * spd * dt;
                    if (r.Y > 1.08f)
                    {
                        r.Y = -0.06f - (float)_rng.NextDouble() * 0.12f;
                        r.X = (float)_rng.NextDouble();
                    }
                    if (r.X > 1.15f) r.X -= 1.3f;
                    if (r.X < -0.15f) r.X += 1.3f;
                    _rainDrops[i] = r;
                }

                for (int i = 0; i < _glassBeads.Length; i++)
                {
                    var b = _glassBeads[i];
                    b.Y += b.Speed * (0.5f + _curRainIntensity) * dt;
                    b.X += (float)Math.Sin(_time * 1.4f + b.WobblePhase) * 0.0015f * dt;
                    if (b.Y > 1.04f)
                    {
                        b.Y = -0.02f;
                        b.X = (float)_rng.NextDouble();
                    }
                    _glassBeads[i] = b;
                }
            }

            if (_curSnowIntensity > 0.02f)
            {
                float windDrift = _curWindDirX * (0.015f + _curWindSpeed * 0.0022f);
                for (int i = 0; i < _snowFlakes.Length; i++)
                {
                    var s = _snowFlakes[i];
                    float spd = s.Speed * (0.65f + _curSnowIntensity * 0.75f);
                    s.Y += spd * dt;
                    s.X += (windDrift * (0.4f + s.Z * 0.8f) + (float)Math.Sin(_time * s.SwayFreq + s.SwayPhase) * s.SwayAmp) * dt;
                    if (s.Y > 1.05f)
                    {
                        s.Y = -0.04f;
                        s.X = (float)_rng.NextDouble();
                    }
                    if (s.X > 1.08f) s.X -= 1.16f;
                    if (s.X < -0.08f) s.X += 1.16f;
                    _snowFlakes[i] = s;
                }
            }

            if (_curFogIntensity > 0.02f)
            {
                for (int i = 0; i < _fogBands.Length; i++)
                    _fogBands[i].Offset += _fogBands[i].Speed * dt;
            }

            if (_curStorminess > 0.82f)
            {
                _lightningTimer -= dt;
                if (_lightningTimer <= 0f)
                {
                    TriggerLightning();
                    _lightningTimer = 3.2f + (float)_rng.NextDouble() * 6.5f;
                }
            }

            if (_flashIntensity > 0.001f)
            {
                _flashIntensity *= (float)Math.Exp(-dt * 8.5f);
                if (_flashSubFlickers > 0 && _flashIntensity < 0.35f)
                {
                    _flashIntensity = 0.78f;
                    _flashSubFlickers--;
                }
            }
            else
            {
                _flashIntensity = 0f;
            }

            if ((_frameCounter & 1) == 0 || _flashIntensity > 0.08f)
            {
                RebuildSkyBuffer();
            }
        }

        private void TriggerLightning()
        {
            _flashX = 0.16f + (float)_rng.NextDouble() * 0.68f;
            _flashIntensity = 1.0f;
            _flashSubFlickers = _rng.Next(1, 3);
            LightningStruck?.Invoke(_flashX);

            int segs = 14;
            _boltMain = new PointF[segs + 1];
            float bx = _flashX;
            float by = 0.04f;
            float endY = 0.42f + (float)_rng.NextDouble() * 0.32f;
            _boltMain[0] = new PointF(bx, by);
            for (int i = 1; i <= segs; i++)
            {
                float t = (float)i / segs;
                bx += ((float)_rng.NextDouble() - 0.5f) * 0.045f;
                by = 0.04f + t * (endY - 0.04f);
                _boltMain[i] = new PointF(bx, by);
            }

            _boltBranches = new PointF[3][];
            for (int b = 0; b < 3; b++)
            {
                int startIdx = 2 + b * 3;
                var origin = _boltMain[Math.Min(startIdx, segs - 1)];
                int bSegs = 5;
                var br = new PointF[bSegs + 1];
                br[0] = origin;
                float dir = (b % 2 == 0 ? 1f : -1f);
                float px = origin.X, py = origin.Y;
                for (int j = 1; j <= bSegs; j++)
                {
                    px += dir * (0.012f + (float)_rng.NextDouble() * 0.025f);
                    py += 0.022f + (float)_rng.NextDouble() * 0.028f;
                    br[j] = new PointF(px, py);
                }
                _boltBranches[b] = br;
            }
        }

        public void ForceLightningForPreview()
        {
            TriggerLightning();
            RebuildSkyBuffer();
        }

        private void RebuildSkyBuffer()
        {
            float elev = _curSolarElev;
            float dayFactor = SmoothStep(-0.14f, 0.24f, elev);
            float goldenFactor = (float)Math.Exp(-Math.Pow((elev - 0.04f) / 0.14f, 2.0));
            float blueHour = (float)Math.Exp(-Math.Pow((elev + 0.12f) / 0.11f, 2.0));

            float zenR = Lerp(10f, 24f, dayFactor) + blueHour * 14f + goldenFactor * 26f;
            float zenG = Lerp(17f, 78f, dayFactor) + blueHour * 20f + goldenFactor * 16f;
            float zenB = Lerp(38f, 158f, dayFactor) + blueHour * 38f - goldenFactor * 12f;

            float midR = Lerp(18f, 62f, dayFactor) + blueHour * 28f + goldenFactor * 108f;
            float midG = Lerp(30f, 130f, dayFactor) + blueHour * 24f + goldenFactor * 42f;
            float midB = Lerp(62f, 202f, dayFactor) + blueHour * 36f - goldenFactor * 30f;

            float horR = Lerp(28f, 146f, dayFactor) + blueHour * 40f + goldenFactor * 142f + _curHeatHaze * 72f;
            float horG = Lerp(42f, 186f, dayFactor) + blueHour * 24f + goldenFactor * 38f + _curHeatHaze * 18f;
            float horB = Lerp(78f, 222f, dayFactor) + blueHour * 26f - goldenFactor * 74f - _curHeatHaze * 64f;
            midR += _curHeatHaze * 42f;
            midG += _curHeatHaze * 10f;
            midB -= _curHeatHaze * 38f;

            float overcastAmt = SmoothStep(0.55f, 1.0f, _curCloudCover) * 0.65f + _curStorminess * 0.35f;
            float stormDim = _curStorminess * 0.42f;
            float fogLift = _curFogIntensity * (0.25f + 0.52f * dayFactor);
            float snowTint = _curSnowIntensity * (0.20f + 0.45f * dayFactor);

            float moodR = Lerp(24f, 102f, dayFactor) * (1f - stormDim) + fogLift * 66f + snowTint * 48f;
            float moodG = Lerp(32f, 114f, dayFactor) * (1f - stormDim) + fogLift * 72f + snowTint * 56f;
            float moodB = Lerp(48f, 132f, dayFactor) * (1f - stormDim) + fogLift * 78f + snowTint * 68f;

            float moodBlend = Clamp(overcastAmt * 0.78f + _curFogIntensity * 0.55f, 0f, 0.88f);
            zenR = Lerp(zenR, moodR * 0.70f, moodBlend);
            zenG = Lerp(zenG, moodG * 0.75f, moodBlend);
            zenB = Lerp(zenB, moodB * 0.86f, moodBlend);

            midR = Lerp(midR, moodR * 0.95f, moodBlend);
            midG = Lerp(midG, moodG * 0.98f, moodBlend);
            midB = Lerp(midB, moodB * 1.04f, moodBlend);

            horR = Lerp(horR, moodR * 1.22f, moodBlend);
            horG = Lerp(horG, moodG * 1.23f, moodBlend);
            horB = Lerp(horB, moodB * 1.26f, moodBlend);

            float sunX = _sunAzimuth;
            float sunY = elev >= -0.06f
                ? Clamp(0.50f - elev * 0.34f, 0.16f, 0.52f)
                : 0.20f;

            float lightR = Lerp(150f, 255f, dayFactor) + goldenFactor * 36f;
            float lightG = Lerp(175f, 244f, dayFactor) - goldenFactor * 44f;
            float lightB = Lerp(220f, 224f, dayFactor) - goldenFactor * 110f;
            lightR = Clamp(lightR, 80f, 255f);
            lightG = Clamp(lightG, 90f, 255f);
            lightB = Clamp(lightB, 90f, 255f);

            float cLitR = Lerp(64f, 252f, dayFactor) * (1f - _curStorminess * 0.34f) + goldenFactor * 52f;
            float cLitG = Lerp(78f, 252f, dayFactor) * (1f - _curStorminess * 0.33f) - goldenFactor * 22f;
            float cLitB = Lerp(108f, 255f, dayFactor) * (1f - _curStorminess * 0.26f) - goldenFactor * 74f;

            float cShdR = Lerp(22f, 118f, dayFactor) * (1f - _curStorminess * 0.45f) + goldenFactor * 26f;
            float cShdG = Lerp(30f, 134f, dayFactor) * (1f - _curStorminess * 0.44f) - goldenFactor * 8f;
            float cShdB = Lerp(52f, 166f, dayFactor) * (1f - _curStorminess * 0.36f) - goldenFactor * 14f;

            float cloudThreshold = Lerp(0.68f, 0.18f, _curCloudCover);
            float cloudSoftness = Lerp(0.18f, 0.34f, _curCloudCover);
            float scrollX = _cloudScrollX;
            float scrollY = _cloudScrollY;
            float flash = _flashIntensity;
            float flashX = _flashX;
            float sunVisibility = dayFactor * (1f - _curStorminess * 0.85f) * (1f - _curFogIntensity * 0.7f);

            CurrentSkyLuminance = Clamp((midR * 0.299f + midG * 0.587f + midB * 0.114f) / 255f, 0.05f, 0.92f);

            Parallel.For(0, SkyBufH, y =>
            {
                float v = (float)y / (SkyBufH - 1);
                float sr, sg, sb;
                if (v < 0.52f)
                {
                    float t = v / 0.52f;
                    t = t * t * (3f - 2f * t);
                    sr = Lerp(zenR, midR, t);
                    sg = Lerp(zenG, midG, t);
                    sb = Lerp(zenB, midB, t);
                }
                else
                {
                    float t = (v - 0.52f) / 0.48f;
                    sr = Lerp(midR, horR, t);
                    sg = Lerp(midG, horG, t);
                    sb = Lerp(midB, horB, t);
                }

                float perspZ = 1.0f / (0.22f + (1.0f - v) * 1.35f);
                float horizonFade = SmoothStep(0.96f, 0.56f, v);
                int rowOffset = y * SkyBufW;

                for (int x = 0; x < SkyBufW; x++)
                {
                    float u = (float)x / (SkyBufW - 1);

                    float dx = (u - sunX) * 1.55f;
                    float dy = (v - sunY);
                    float distSq = dx * dx + dy * dy;
                    float mieGlow = (float)Math.Exp(-distSq * 14.0f) * sunVisibility * (0.24f + goldenFactor * 0.22f)
                                  + (float)Math.Exp(-distSq * 65.0f) * sunVisibility * 0.26f;

                    float r = sr + lightR * mieGlow;
                    float g = sg + lightG * mieGlow;
                    float b = sb + lightB * mieGlow;

                    if (horizonFade > 0.005f)
                    {
                        float px = (u - 0.5f) * perspZ * 2.25f + scrollX;
                        float py = perspZ * 1.25f + scrollY;

                        float warp = ValueNoise(px * 0.85f + 5.2f, py * 0.85f + 3.1f) * 0.38f;
                        float n1 = Fbm5(px + warp, py - warp * 0.5f);
                        float density = SmoothStep(cloudThreshold, cloudThreshold + cloudSoftness, n1);

                        if (_curCloudCover < 0.55f && v < 0.65f)
                        {
                            float cirrus = Fbm3(px * 0.48f + 11.3f, py * 2.4f + scrollX * 0.35f);
                            float cMask = SmoothStep(0.60f, 0.84f, cirrus) * (0.26f + _curCloudCover * 0.38f);
                            density = Math.Max(density, cMask);
                        }

                        if (density > 0.004f)
                        {
                            float sDirX = (sunX - u) * 0.16f;
                            float sDirY = (sunY - v) * 0.14f - 0.10f;
                            float nTowardLight = Fbm3(px + warp + sDirX, py - warp * 0.5f + sDirY);
                            float selfLit = Clamp(0.54f + (n1 - nTowardLight) * 3.1f - density * 0.24f, 0.06f, 1.0f);

                            float rim = (float)Math.Exp(-distSq * 14.0f) * (1f - density * 0.55f) * sunVisibility * (0.45f + goldenFactor * 0.45f);

                            float cr = Lerp(cShdR, cLitR, selfLit) + lightR * rim;
                            float cg = Lerp(cShdG, cLitG, selfLit) + lightG * rim;
                            float cb = Lerp(cShdB, cLitB, selfLit) + lightB * rim;

                            if (flash > 0.01f)
                            {
                                float ldx = (u - flashX) * 2.0f;
                                float ldy = (v - 0.22f) * 1.7f;
                                float lGlow = (float)Math.Exp(-(ldx * ldx + ldy * ldy) * 3.2f) * flash;
                                cr += 195f * lGlow;
                                cg += 208f * lGlow;
                                cb += 255f * lGlow;
                            }

                            float alpha = Clamp(density * horizonFade * (0.84f + _curCloudCover * 0.16f), 0f, 0.96f);
                            r = Lerp(r, cr, alpha);
                            g = Lerp(g, cg, alpha);
                            b = Lerp(b, cb, alpha);
                        }
                    }

                    // Seamless volumetric Aurora Borealis curtains (when aurora active at night)
                    if (_curAuroraIntensity > 0.01f && v < 0.78f)
                    {
                        float aTime = _time;
                        float band1Y = 0.24f + (float)Math.Sin(u * 5.2f + aTime * 0.28f) * 0.065f
                                             + (float)Math.Cos(u * 9.8f - aTime * 0.19f) * 0.025f;
                        float band2Y = 0.35f + (float)Math.Sin(u * 4.1f - aTime * 0.22f + 1.9f) * 0.075f
                                             + (float)Math.Sin(u * 8.4f + aTime * 0.16f) * 0.022f;

                        // Vertical curtain rays: crisp glowing bottom edge fading upward softly
                        float d1 = v - band1Y;
                        float c1 = d1 < 0f
                            ? (float)Math.Exp(d1 * 5.8f)
                            : (float)Math.Exp(-d1 * 24.0f);
                        float d2 = v - band2Y;
                        float c2 = d2 < 0f
                            ? (float)Math.Exp(d2 * 5.2f)
                            : (float)Math.Exp(-d2 * 22.0f);

                        float rayStreak = 0.52f + 0.48f * Fbm3(u * 11.5f + aTime * 0.09f, v * 1.4f + 3.7f);
                        float horizFade = SmoothStep(0.02f, 0.22f, u) * SmoothStep(0.98f, 0.78f, u);
                        float a1 = c1 * rayStreak * horizFade * _curAuroraIntensity * 0.78f;
                        float a2 = c2 * (0.45f + 0.55f * Fbm3(u * 9.0f - aTime * 0.07f + 7.1f, v * 1.6f)) * horizFade * _curAuroraIntensity * 0.62f;

                        // Emerald green lower edge blending upward into cyan & soft violet
                        float upShift1 = Clamp(-d1 * 4.5f, 0f, 1f);
                        r += a1 * Lerp(40f, 128f, upShift1) + a2 * 135f;
                        g += a1 * Lerp(238f, 115f, upShift1) + a2 * 185f;
                        b += a1 * Lerp(168f, 240f, upShift1) + a2 * 245f;
                    }

                    if (v > 0.62f)
                    {
                        float ve = (v - 0.62f) / 0.38f;
                        ve = ve * ve * 0.38f;
                        r *= (1f - ve * 0.68f);
                        g *= (1f - ve * 0.62f);
                        b *= (1f - ve * 0.50f);
                    }

                    int ir = r < 0 ? 0 : (r > 255 ? 255 : (int)r);
                    int ig = g < 0 ? 0 : (g > 255 ? 255 : (int)g);
                    int ib = b < 0 ? 0 : (b > 255 ? 255 : (int)b);
                    _skyPixels[rowOffset + x] = (255 << 24) | (ir << 16) | (ig << 8) | ib;
                }
            });

            var bd = _skyBitmap.LockBits(new Rectangle(0, 0, SkyBufW, SkyBufH), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                Marshal.Copy(_skyPixels, 0, bd.Scan0, _skyPixels.Length);
            }
            finally
            {
                _skyBitmap.UnlockBits(bd);
            }
        }

        public void Render(Graphics g, int width, int height)
        {
            if (width <= 2 || height <= 2) return;

            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_skyBitmap, new Rectangle(0, 0, width, height));

            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float dayFactor = SmoothStep(-0.10f, 0.18f, _curSolarElev);
            float nightFactor = SmoothStep(0.01f, -0.18f, _curSolarElev);

            if (nightFactor > 0.04f && _curCloudCover < 0.92f)
                DrawStarsAndMoon(g, width, height, nightFactor);

            if (dayFactor > 0.04f && _curStorminess < 0.7f && _curFogIntensity < 0.7f)
                DrawSunAndRays(g, width, height, dayFactor);

            if (_curFogIntensity > 0.04f)
                DrawFog(g, width, height, dayFactor);

            if (_flashIntensity > 0.04f && _boltMain != null)
                DrawLightning(g, width, height);

            if (_curRainIntensity > 0.03f)
                DrawRain(g, width, height, dayFactor);

            if (_curSnowIntensity > 0.03f)
                DrawSnow(g, width, height);

            using (var topGrad = new LinearGradientBrush(new Rectangle(0, 0, width, Math.Max(1, height / 4)),
                Color.FromArgb(46, 8, 14, 24), Color.FromArgb(0, 8, 14, 24), LinearGradientMode.Vertical))
            {
                g.FillRectangle(topGrad, 0, 0, width, height / 4);
            }
        }

        private void DrawStarsAndMoon(Graphics g, int w, int h, float nightFactor)
        {
            float clearFactor = Clamp(1f - _curCloudCover * 1.15f, 0f, 1f) * nightFactor;
            if (clearFactor > 0.02f)
            {
                for (int i = 0; i < _stars.Length; i++)
                {
                    var s = _stars[i];
                    float twinkle = 0.58f + 0.42f * (float)Math.Sin(_time * s.Speed + s.Phase);
                    int alpha = (int)(clearFactor * s.Brightness * twinkle * 225f);
                    if (alpha < 6) continue;
                    using (var br = new SolidBrush(Color.FromArgb(alpha, s.R, s.G, s.B)))
                    {
                        float sx = s.X * w;
                        float sy = s.Y * h;
                        g.FillEllipse(br, sx - s.Size * 0.5f, sy - s.Size * 0.5f, s.Size, s.Size);
                    }
                }
            }

            float moonVis = nightFactor * Clamp(1f - _curCloudCover * 0.85f, 0f, 1f);
            if (moonVis > 0.05f)
            {
                EnsureMoonBitmap();
                float mx = w * 0.76f;
                float my = h * 0.20f;
                float rad = Math.Max(18f, Math.Min(w, h) * 0.032f);

                // Scale atmospheric moonlight halo naturally with true illuminated fraction
                float glowScale = 0.14f + 0.86f * _lunarIllumination;
                DrawRadialGlow(g, mx, my, rad * 5.2f, Color.FromArgb((int)(58 * moonVis * glowScale), 185, 210, 255));
                DrawRadialGlow(g, mx, my, rad * 2.2f, Color.FromArgb((int)(96 * moonVis * glowScale), 224, 236, 255));

                if (_moonBitmap != null)
                {
                    var oldInterp = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    using (var ia = new ImageAttributes())
                    {
                        var cm = new ColorMatrix { Matrix33 = Clamp(moonVis, 0f, 1f) };
                        ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                        var dst = new Rectangle((int)Math.Round(mx - rad), (int)Math.Round(my - rad),
                                                (int)Math.Round(rad * 2f), (int)Math.Round(rad * 2f));
                        g.DrawImage(_moonBitmap, dst, 0, 0, _moonBitmap.Width, _moonBitmap.Height, GraphicsUnit.Pixel, ia);
                    }
                    g.InterpolationMode = oldInterp;
                }
            }
        }

        private void EnsureMoonBitmap()
        {
            int hemi = _latitudeDeg >= 0f ? 1 : -1;
            if (_moonBitmap != null && Math.Abs(_moonCachePhase - _lunarPhase) < 0.002f && _moonCacheHemi == hemi)
                return;

            _moonCachePhase = _lunarPhase;
            _moonCacheHemi = hemi;

            const int sz = 128;
            if (_moonBitmap == null)
                _moonBitmap = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);

            // 3D Sun direction relative to Earth-Moon line from true lunar phase angle:
            // phase=0 (New): sun behind moon (0, 0, -1)
            // phase=0.25 (First Quarter): sun to the right (+1, 0, 0) in Northern Hemisphere
            // phase=0.50 (Full): sun behind observer (0, 0, +1)
            // phase=0.75 (Last Quarter): sun to the left (-1, 0, 0) in Northern Hemisphere
            double theta = _lunarPhase * Math.PI * 2.0;
            float sx = (float)Math.Sin(theta) * hemi;
            float sy = -0.10f; // subtle natural ecliptic tilt
            float szVec = -(float)Math.Cos(theta);
            float slen = (float)Math.Sqrt(sx * sx + sy * sy + szVec * szVec);
            sx /= slen; sy /= slen; szVec /= slen;

            int[] px = new int[sz * sz];
            float half = (sz - 1) * 0.5f;
            float invR = 1.0f / (half - 2.0f);

            for (int y = 0; y < sz; y++)
            {
                float ny = (y - half) * invR;
                int row = y * sz;
                for (int x = 0; x < sz; x++)
                {
                    float nx = (x - half) * invR;
                    float r2 = nx * nx + ny * ny;
                    if (r2 >= 1.04f)
                    {
                        px[row + x] = 0;
                        continue;
                    }

                    float r = (float)Math.Sqrt(r2);
                    float edgeAlpha = SmoothStep(1.015f, 0.955f, r);
                    float nz = r2 < 1.0f ? (float)Math.Sqrt(1.0f - r2) : 0.0f;

                    // Realistic lunar regolith texture (maria basins + bright highlands)
                    float nMaria = Fbm5(nx * 2.15f + 4.3f, ny * 2.15f + 8.1f);
                    float nFine = Fbm3(nx * 6.8f + 19.2f, ny * 6.8f + 2.7f);
                    float mariaMask = SmoothStep(0.46f, 0.66f, nMaria);
                    float albedo = Lerp(0.68f, 0.99f, mariaMask) * (0.90f + 0.14f * nFine);
                    // Slight realistic limb brightening/softening
                    float limb = 0.86f + 0.14f * (float)Math.Sqrt(Math.Max(0f, nz));

                    // True 3D spherical terminator lighting (Lommel-Seeliger-like lunar reflection)
                    float ndotl = nx * sx + ny * sy + nz * szVec;
                    float term = SmoothStep(-0.045f, 0.085f, ndotl);
                    float regolith = ndotl > 0f ? (float)Math.Pow(ndotl, 0.34) : 0f;
                    float sunLight = term * (0.38f + 0.62f * regolith);

                    // Subtle cool Earthshine on the unlit lunar hemisphere
                    float earthshine = (1f - term) * 0.065f * (0.75f + 0.25f * albedo);

                    float litR = (242f * albedo * limb) * sunLight + 96f * earthshine;
                    float litG = (245f * albedo * limb) * sunLight + 118f * earthshine;
                    float litB = (252f * albedo * limb) * sunLight + 162f * earthshine;

                    // Alpha: lit hemisphere fully opaque, dark hemisphere softly translucent so it blends naturally with night sky
                    float discAlpha = edgeAlpha * Lerp(0.38f, 0.97f, term);

                    int a = (int)Clamp(discAlpha * 255f, 0f, 255f);
                    // Premultiplied ARGB32
                    float pm = a / 255f;
                    int ir = (int)Clamp(litR * pm, 0f, 255f);
                    int ig = (int)Clamp(litG * pm, 0f, 255f);
                    int ib = (int)Clamp(litB * pm, 0f, 255f);
                    px[row + x] = (a << 24) | (ir << 16) | (ig << 8) | ib;
                }
            }

            var bd = _moonBitmap.LockBits(new Rectangle(0, 0, sz, sz), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(px, 0, bd.Scan0, px.Length); }
            finally { _moonBitmap.UnlockBits(bd); }
        }

        public float CurrentLunarPhase => _lunarPhase;
        public float CurrentLunarIllumination => _lunarIllumination;

        public void SetLunarPhaseOverrideForPreview(float phase01, float latDeg = 34.7f)
        {
            _latitudeDeg = latDeg;
            _lunarPhase = ((phase01 % 1f) + 1f) % 1f;
            _lunarIllumination = (float)(0.5 * (1.0 - Math.Cos(_lunarPhase * Math.PI * 2.0)));
            EnsureMoonBitmap();
        }

        public Bitmap GetMoonBitmapCopy()
        {
            EnsureMoonBitmap();
            return _moonBitmap != null ? new Bitmap(_moonBitmap) : null;
        }

        public static string DescribeLunarPhase(float phase01)
        {
            float p = ((phase01 % 1f) + 1f) % 1f;
            if (p < 0.03f || p >= 0.97f) return "New Moon";
            if (p < 0.22f) return "Waxing Crescent";
            if (p < 0.28f) return "First Quarter";
            if (p < 0.47f) return "Waxing Gibbous";
            if (p < 0.53f) return "Full Moon";
            if (p < 0.72f) return "Waning Gibbous";
            if (p < 0.78f) return "Last Quarter";
            return "Waning Crescent";
        }

        private void DrawSunAndRays(Graphics g, int w, int h, float dayFactor)
        {
            float vis = dayFactor * Clamp(1f - _curCloudCover * 0.78f, 0.08f, 1f) * (1f - _curFogIntensity * 0.85f);
            if (vis < 0.04f) return;

            float golden = (float)Math.Exp(-Math.Pow((_curSolarElev - 0.04f) / 0.14f, 2.0));
            float sx = w * _sunAzimuth;
            float sy = h * Clamp(0.50f - _curSolarElev * 0.34f, 0.16f, 0.52f);
            float rad = Math.Max(16f, Math.Min(w, h) * 0.025f);

            int gr = 255;
            int gg = (int)Lerp(248f, 194f, golden);
            int gb = (int)Lerp(226f, 128f, golden);

            DrawRadialGlow(g, sx, sy, rad * 4.4f, Color.FromArgb((int)(46 * vis), gr, gg, gb));
            DrawRadialGlow(g, sx, sy, rad * 2.1f, Color.FromArgb((int)(110 * vis), 255, Math.Min(255, gg + 15), Math.Min(255, gb + 22)));

            float coreVis = vis * Clamp(1f - _curCloudCover * 1.1f, 0f, 1f);
            if (coreVis > 0.05f)
                DrawRadialGlow(g, sx, sy, rad * 1.05f, Color.FromArgb((int)(225 * coreVis), 255, 253, 244));

            if (_curCloudCover > 0.22f && _curCloudCover < 0.78f)
            {
                float rayAlpha = (float)Math.Sin((_curCloudCover - 0.22f) / 0.56f * Math.PI) * vis * 0.13f;
                if (rayAlpha > 0.01f)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        float angle = (float)(0.65 + i * 0.28 + Math.Sin(_time * 0.12f + i) * 0.04);
                        float rayLen = Math.Max(w, h) * 0.65f;
                        float spread = 0.07f;
                        var pts = new[]
                        {
                            new PointF(sx, sy),
                            new PointF(sx + (float)Math.Cos(angle - spread) * rayLen, sy + (float)Math.Sin(angle - spread) * rayLen),
                            new PointF(sx + (float)Math.Cos(angle + spread) * rayLen, sy + (float)Math.Sin(angle + spread) * rayLen)
                        };
                        using (var br = new LinearGradientBrush(
                            new PointF(sx, sy),
                            new PointF(sx + (float)Math.Cos(angle) * rayLen, sy + (float)Math.Sin(angle) * rayLen),
                            Color.FromArgb((int)(rayAlpha * 255), gr, gg, gb),
                            Color.FromArgb(0, gr, gg, gb)))
                        {
                            g.FillPolygon(br, pts);
                        }
                    }
                }
            }
        }

        private void DrawFog(Graphics g, int w, int h, float dayFactor)
        {
            int fr = (int)Lerp(80f, 212f, dayFactor);
            int fg = (int)Lerp(94f, 220f, dayFactor);
            int fb = (int)Lerp(114f, 228f, dayFactor);

            for (int i = 0; i < _fogBands.Length; i++)
            {
                var band = _fogBands[i];
                float y = band.Y * h;
                float bh = band.Height * h;
                float cx = ((band.Offset % 1f) + 1f) % 1f * w;
                int a = (int)(band.Alpha * _curFogIntensity * 165f);
                if (a < 4) continue;

                DrawRadialGlow(g, cx, y + bh * 0.5f, w * 0.52f, Color.FromArgb(a, fr, fg, fb), 0.32f);
                DrawRadialGlow(g, cx - w, y + bh * 0.5f, w * 0.52f, Color.FromArgb(a, fr, fg, fb), 0.32f);
            }
        }

        private void DrawLightning(Graphics g, int w, int h)
        {
            int flashA = (int)(_flashIntensity * 42f);
            if (flashA > 2)
            {
                using (var br = new SolidBrush(Color.FromArgb(flashA, 220, 232, 255)))
                    g.FillRectangle(br, 0, 0, w, h);
            }

            if (_flashIntensity < 0.25f) return;

            var mainPts = new PointF[_boltMain.Length];
            for (int i = 0; i < _boltMain.Length; i++)
                mainPts[i] = new PointF(_boltMain[i].X * w, _boltMain[i].Y * h);

            float boltA = Clamp((_flashIntensity - 0.2f) * 1.25f, 0f, 1f);
            using (var outerPen = new Pen(Color.FromArgb((int)(boltA * 85), 175, 200, 255), 8.0f) { LineJoin = LineJoin.Round })
            using (var midPen = new Pen(Color.FromArgb((int)(boltA * 185), 220, 232, 255), 3.2f) { LineJoin = LineJoin.Round })
            using (var corePen = new Pen(Color.FromArgb((int)(boltA * 255), 255, 255, 255), 1.4f) { LineJoin = LineJoin.Round })
            {
                g.DrawLines(outerPen, mainPts);
                g.DrawLines(midPen, mainPts);
                g.DrawLines(corePen, mainPts);
            }

            if (_boltBranches != null)
            {
                using (var brGlow = new Pen(Color.FromArgb((int)(boltA * 65), 175, 200, 255), 4.0f) { LineJoin = LineJoin.Round })
                using (var brCore = new Pen(Color.FromArgb((int)(boltA * 185), 240, 246, 255), 1.1f) { LineJoin = LineJoin.Round })
                {
                    foreach (var br in _boltBranches)
                    {
                        var pts = new PointF[br.Length];
                        for (int j = 0; j < br.Length; j++)
                            pts[j] = new PointF(br[j].X * w, br[j].Y * h);
                        g.DrawLines(brGlow, pts);
                        g.DrawLines(brCore, pts);
                    }
                }
            }
        }

        private void DrawRain(Graphics g, int w, int h, float dayFactor)
        {
            int activeCount = (int)(_rainDrops.Length * Clamp(_curRainIntensity * 1.15f, 0.15f, 1f));
            float windSlant = _curWindDirX * (0.06f + _curWindSpeed * 0.0045f);
            int cr = (int)Lerp(175f, 228f, dayFactor);
            int cg = (int)Lerp(192f, 236f, dayFactor);
            int cb = (int)Lerp(218f, 248f, dayFactor);

            for (int i = 0; i < activeCount; i++)
            {
                var r = _rainDrops[i];
                float x1 = r.X * w;
                float y1 = r.Y * h;
                float dy = r.Len * h * (0.7f + _curRainIntensity * 0.55f);
                float dx = windSlant * dy;
                int a = (int)((26 + r.Z * 74) * _curRainIntensity);
                if (a < 5) continue;

                using (var pen = new Pen(Color.FromArgb(a, cr, cg, cb), 0.7f + r.Z * 0.9f))
                    g.DrawLine(pen, x1, y1, x1 + dx, y1 + dy);
            }

            int beadCount = (int)(_glassBeads.Length * Clamp(_curRainIntensity, 0.2f, 1f));
            for (int i = 0; i < beadCount; i++)
            {
                var b = _glassBeads[i];
                float bx = b.X * w;
                float by = b.Y * h;
                float br = b.Radius;
                int a = (int)(b.Alpha * _curRainIntensity * 95f);
                if (a < 5) continue;

                using (var body = new SolidBrush(Color.FromArgb(a / 3, 220, 235, 250)))
                    g.FillEllipse(body, bx - br, by - br * 1.15f, br * 2f, br * 2.3f);
                using (var spec = new SolidBrush(Color.FromArgb(Math.Min(150, a + 28), 255, 255, 255)))
                    g.FillEllipse(spec, bx - br * 0.45f, by + br * 0.25f, br * 0.9f, br * 0.65f);
            }
        }

        private void DrawSnow(Graphics g, int w, int h)
        {
            int activeCount = (int)(_snowFlakes.Length * Clamp(_curSnowIntensity * 1.1f, 0.2f, 1f));
            for (int i = 0; i < activeCount; i++)
            {
                var s = _snowFlakes[i];
                float sx = s.X * w;
                float sy = s.Y * h;
                float sz = s.Size;

                if (s.Z > 0.78f)
                {
                    int baseA = (int)Clamp((0.40f + (1f - s.Z) * 1.1f) * _curSnowIntensity * 120f, 8f, 150f);
                    float r1 = sz * 1.45f;
                    float r2 = sz * 0.92f;
                    float r3 = sz * 0.45f;
                    using (var b1 = new SolidBrush(Color.FromArgb(baseA / 4, 242, 248, 255)))
                        g.FillEllipse(b1, sx - r1, sy - r1, r1 * 2f, r1 * 2f);
                    using (var b2 = new SolidBrush(Color.FromArgb(baseA / 2, 246, 251, 255)))
                        g.FillEllipse(b2, sx - r2, sy - r2, r2 * 2f, r2 * 2f);
                    using (var b3 = new SolidBrush(Color.FromArgb(baseA, 255, 255, 255)))
                        g.FillEllipse(b3, sx - r3, sy - r3, r3 * 2f, r3 * 2f);
                }
                else
                {
                    int a = (int)Clamp((65 + s.Z * 145) * _curSnowIntensity, 10f, 230f);
                    using (var br = new SolidBrush(Color.FromArgb(a, 244, 249, 255)))
                        g.FillEllipse(br, sx - sz * 0.5f, sy - sz * 0.5f, sz, sz);
                }
            }
        }

        private static void DrawRadialGlow(Graphics g, float cx, float cy, float radius, Color centerColor, float yScale = 1.0f)
        {
            if (radius < 1f || centerColor.A < 2) return;
            float rx = radius;
            float ry = radius * yScale;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
                using (var pgb = new PathGradientBrush(path))
                {
                    pgb.CenterPoint = new PointF(cx, cy);
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new[] { Color.FromArgb(0, centerColor.R, centerColor.G, centerColor.B) };
                    g.FillPath(pgb, path);
                }
            }
        }

        public void ComputeLunarPhase(DateTime utcNow)
        {
            // Jean Meeus (Astronomical Algorithms, Ch. 48) lunar phase & illuminated fraction
            // Accurate to ~0.5% illumination, accounting for lunar & solar orbital eccentricity
            double unixDays = (utcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
            double jd = unixDays + 2440587.5;
            double T = (jd - 2451545.0) / 36525.0;
            const double D2R = Math.PI / 180.0;

            double D = 297.8501921 + 445267.1114034 * T - 0.0018819 * T * T;
            double M = 357.5291092 + 35999.0502909 * T - 0.0001536 * T * T;
            double Mp = 134.9633964 + 477198.8675055 * T + 0.0087414 * T * T;

            double Dr = (D % 360.0) * D2R;
            double Mr = (M % 360.0) * D2R;
            double Mpr = (Mp % 360.0) * D2R;

            // True ecliptic elongation (degrees): 0=New, 90=First Quarter, 180=Full, 270=Last Quarter
            double trueElong = D
                + 6.289 * Math.Sin(Mpr)
                - 2.100 * Math.Sin(Mr)
                + 1.274 * Math.Sin(2.0 * Dr - Mpr)
                + 0.658 * Math.Sin(2.0 * Dr)
                + 0.214 * Math.Sin(2.0 * Mpr)
                + 0.110 * Math.Sin(Dr);

            double normDeg = ((trueElong % 360.0) + 360.0) % 360.0;
            _lunarPhase = (float)(normDeg / 360.0);

            // Phase angle i (0 = Full Moon, 180 = New Moon) -> exact illuminated fraction
            double phaseAngleRad = (180.0 - normDeg) * D2R;
            _lunarIllumination = (float)(0.5 * (1.0 + Math.Cos(phaseAngleRad)));
        }

        private float ValueNoise(float x, float y)
        {
            int ix = (int)Math.Floor(x);
            int iy = (int)Math.Floor(y);
            float fx = x - ix;
            float fy = y - iy;
            float ux = fx * fx * (3f - 2f * fx);
            float uy = fy * fy * (3f - 2f * fy);

            int x0 = ix & 255;
            int y0 = iy & 255;
            int x1 = (x0 + 1) & 255;
            int y1 = (y0 + 1) & 255;

            int row0 = y0 << 8;
            int row1 = y1 << 8;

            float a = _noiseGrid[row0 | x0];
            float b = _noiseGrid[row0 | x1];
            float c = _noiseGrid[row1 | x0];
            float d = _noiseGrid[row1 | x1];

            return a + (b - a) * ux + (c - a) * uy + (a - b - c + d) * ux * uy;
        }

        private float Fbm5(float x, float y)
        {
            float sum = 0f;
            sum += ValueNoise(x, y) * 0.48f;
            x = x * 2.04f + 17.1f; y = y * 2.04f + 31.7f;
            sum += ValueNoise(x, y) * 0.25f;
            x = x * 2.03f + 43.3f; y = y * 2.03f + 19.2f;
            sum += ValueNoise(x, y) * 0.14f;
            x = x * 2.02f + 11.7f; y = y * 2.02f + 53.9f;
            sum += ValueNoise(x, y) * 0.08f;
            x = x * 2.01f + 29.4f; y = y * 2.01f + 71.3f;
            sum += ValueNoise(x, y) * 0.05f;
            return sum;
        }

        private float Fbm3(float x, float y)
        {
            float sum = 0f;
            sum += ValueNoise(x, y) * 0.58f;
            x = x * 2.05f + 17.1f; y = y * 2.05f + 31.7f;
            sum += ValueNoise(x, y) * 0.28f;
            x = x * 2.03f + 43.3f; y = y * 2.03f + 19.2f;
            sum += ValueNoise(x, y) * 0.14f;
            return sum;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Clamp((x - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        public void Dispose()
        {
            _skyBitmap.Dispose();
            if (_moonBitmap != null) { _moonBitmap.Dispose(); _moonBitmap = null; }
        }
    }
}
