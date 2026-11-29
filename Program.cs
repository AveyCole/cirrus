using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Cirrus
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Length >= 2 && args[0].Equals("--verify-render", StringComparison.OrdinalIgnoreCase))
            {
                RunVerificationRender(args[1]);
                return;
            }

            Application.Run(new MainForm(false));
        }

        private static void RunVerificationRender(string outDir)
        {
            Directory.CreateDirectory(outDir);
            try
            {
                // Verify negative multi-monitor LPARAM decoding (e.g. X=-800, Y=-200)
                int packed = (unchecked((ushort)(-200)) << 16) | unchecked((ushort)(-800));
                Point decoded = MainForm.DecodeLParamScreenPoint(new IntPtr(packed));
                if (decoded.X != -800 || decoded.Y != -200)
                    throw new Exception("Multi-monitor LPARAM decode failed: " + decoded);

                var svc = new WeatherService();
                if (!WeatherService.IsAdministrativeSubdivisionName("Township of Big Rock"))
                    throw new Exception("Failed to reject 'Township of Big Rock'");

                string city, region;
                WeatherService.ParseLocationQuery("Little Rock, AR", out city, out region);
                string sampleGeoJson = @"{""results"":[
                    {""name"":""Little Rock"",""admin1"":""California"",""country"":""United States"",""country_code"":""US"",""latitude"":34.52,""longitude"":-117.99},
                    {""name"":""Little Rock"",""admin1"":""Arkansas"",""country"":""United States"",""country_code"":""US"",""latitude"":34.7465,""longitude"":-92.2896}
                ]}";
                var geoRes = svc.ParseOpenMeteoGeocodingResponse(sampleGeoJson, region);
                if (geoRes.Count == 0 || geoRes[0].DisplayName != "Little Rock, AR")
                    throw new Exception("Geocoding parse/rank failed");

                string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:00");
                string todayIso = DateTime.Now.ToString("yyyy-MM-dd");
                string sampleForecastJson = @"{
                    ""utc_offset_seconds"": -21600,
                    ""timezone_abbreviation"": ""CST"",
                    ""current"": { ""temperature_2m"": 6.1, ""relative_humidity_2m"": 55, ""apparent_temperature"": 0.6, ""is_day"": 1, ""precipitation"": 0.0, ""weather_code"": 3, ""cloud_cover"": 100, ""surface_pressure"": 1003.0, ""wind_speed_10m"": 21.0, ""wind_direction_10m"": 315, ""wind_gusts_10m"": 46.0, ""dew_point_2m"": -2.2, ""visibility"": 24140, ""uv_index"": 0 },
                    ""hourly"": { ""time"": [""" + nowIso + @"""], ""temperature_2m"": [6.1], ""precipitation_probability"": [10], ""precipitation"": [0.0], ""weather_code"": [3], ""is_day"": [1], ""wind_speed_10m"": [21.0] },
                    ""daily"": { ""time"": [""" + todayIso + @"""], ""weather_code"": [3], ""temperature_2m_max"": [10.0], ""temperature_2m_min"": [1.0], ""sunrise"": [""" + todayIso + @"T06:54""], ""sunset"": [""" + todayIso + @"T17:01""], ""uv_index_max"": [3.0], ""precipitation_probability_max"": [25], ""wind_speed_10m_max"": [28.0] }
                }";
                var parsedForecast = svc.ParseOpenMeteoForecastResponse(sampleForecastJson, geoRes[0]);
                if (parsedForecast.Hourly.Count < 1 || parsedForecast.Daily.Count < 1)
                    throw new Exception("Forecast parse failed");

                using (var form = new MainForm(true))
                {
                    form.ApplyPreviewScene("Starry Clear Night", WeatherSceneKind.Clear, -0.55f, false, 0f, 0f, 0.76f, 8.0, 5.0);
                    using (var bmp = form.RenderSnapshotToBitmap(1120, 740))
                        bmp.Save(Path.Combine(outDir, "tonight_moon_sky.png"), System.Drawing.Imaging.ImageFormat.Png);
                }

                // Render 8-phase lunar contact sheet to visually verify every phase geometry (Northern Hemisphere)
                using (var r = new WeatherSceneRenderer())
                using (var sheet = new Bitmap(880, 150))
                using (var g = Graphics.FromImage(sheet))
                using (var fnt = new Font("Segoe UI", 8.5f))
                {
                    g.Clear(Color.FromArgb(12, 18, 34));
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    float[] phases = { 0.00f, 0.125f, 0.25f, 0.375f, 0.50f, 0.625f, 0.75f, 0.875f };
                    for (int i = 0; i < phases.Length; i++)
                    {
                        r.SetLunarPhaseOverrideForPreview(phases[i], 34.7f);
                        using (var mb = r.GetMoonBitmapCopy())
                            g.DrawImage(mb, 15 + i * 108, 16, 80, 80);
                        string lbl = WeatherSceneRenderer.DescribeLunarPhase(phases[i]);
                        using (var br = new SolidBrush(Color.FromArgb(215, 230, 245)))
                            g.DrawString(lbl, fnt, br, 8 + i * 108, 108);
                    }
                    sheet.Save(Path.Combine(outDir, "moon_phases_sheet.png"), System.Drawing.Imaging.ImageFormat.Png);

                    r.ComputeLunarPhase(DateTime.UtcNow);
                    string tonightDesc = WeatherSceneRenderer.DescribeLunarPhase(r.CurrentLunarPhase)
                        + " (" + Math.Round(r.CurrentLunarIllumination * 100) + "%, phase=" + r.CurrentLunarPhase.ToString("0.000") + ")";
                    File.WriteAllText(Path.Combine(outDir, "verify_status.txt"),
                        "OK | tonight=" + tonightDesc + " | lparam=" + decoded.X + "," + decoded.Y + " | geo=" + geoRes[0].DisplayName);
                }
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(outDir, "verify_error.txt"), ex.ToString());
            }
        }
    }
}
