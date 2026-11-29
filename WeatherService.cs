using System;
using System.Collections;
using System.Collections.Generic;
using System.Device.Location;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Cirrus
{
    public class WeatherService
    {
        private static readonly HttpClient Http;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        private static readonly Dictionary<string, string> UsStates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AL"] = "Alabama", ["AK"] = "Alaska", ["AZ"] = "Arizona", ["AR"] = "Arkansas", ["CA"] = "California",
            ["CO"] = "Colorado", ["CT"] = "Connecticut", ["DE"] = "Delaware", ["DC"] = "District of Columbia",
            ["FL"] = "Florida", ["GA"] = "Georgia", ["HI"] = "Hawaii", ["ID"] = "Idaho", ["IL"] = "Illinois",
            ["IN"] = "Indiana", ["IA"] = "Iowa", ["KS"] = "Kansas", ["KY"] = "Kentucky", ["LA"] = "Louisiana",
            ["ME"] = "Maine", ["MD"] = "Maryland", ["MA"] = "Massachusetts", ["MI"] = "Michigan", ["MN"] = "Minnesota",
            ["MS"] = "Mississippi", ["MO"] = "Missouri", ["MT"] = "Montana", ["NE"] = "Nebraska", ["NV"] = "Nevada",
            ["NH"] = "New Hampshire", ["NJ"] = "New Jersey", ["NM"] = "New Mexico", ["NY"] = "New York",
            ["NC"] = "North Carolina", ["ND"] = "North Dakota", ["OH"] = "Ohio", ["OK"] = "Oklahoma", ["OR"] = "Oregon",
            ["PA"] = "Pennsylvania", ["RI"] = "Rhode Island", ["SC"] = "South Carolina", ["SD"] = "South Dakota",
            ["TN"] = "Tennessee", ["TX"] = "Texas", ["UT"] = "Utah", ["VT"] = "Vermont", ["VA"] = "Virginia",
            ["WA"] = "Washington", ["WV"] = "West Virginia", ["WI"] = "Wisconsin", ["WY"] = "Wyoming"
        };

        static WeatherService()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            }

            Http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            Http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "CirrusWeatherDesktop/1.1 (Windows)");
            Http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        }

        public async Task<GeoLocation> DetectCurrentLocationAsync(CancellationToken ct = default(CancellationToken))
        {
            var winCoord = await TryWindowsLocationAsync(2800).ConfigureAwait(false);
            if (winCoord != null && !double.IsNaN(winCoord.Latitude) && !double.IsNaN(winCoord.Longitude))
            {
                var loc = await ReverseGeocodeAsync(winCoord.Latitude, winCoord.Longitude, ct).ConfigureAwait(false);
                if (loc != null)
                {
                    loc.IsAutoDetected = true;
                    return loc;
                }
                return new GeoLocation
                {
                    Name = "Current Location",
                    Latitude = winCoord.Latitude,
                    Longitude = winCoord.Longitude,
                    IsAutoDetected = true
                };
            }

            var ipLoc = await TryIpWhoIsAsync(ct).ConfigureAwait(false);
            if (ipLoc != null) return ipLoc;

            ipLoc = await TryGeoJsAsync(ct).ConfigureAwait(false);
            if (ipLoc != null) return ipLoc;

            ipLoc = await TryIpApiAsync(ct).ConfigureAwait(false);
            if (ipLoc != null) return ipLoc;

            return null;
        }

        private Task<GeoCoordinate> TryWindowsLocationAsync(int timeoutMs)
        {
            var tcs = new TaskCompletionSource<GeoCoordinate>();
            try
            {
                var watcher = new GeoCoordinateWatcher(GeoPositionAccuracy.Default);
                var timer = new Timer(_ =>
                {
                    try { watcher.Stop(); watcher.Dispose(); } catch { }
                    tcs.TrySetResult(null);
                }, null, timeoutMs, Timeout.Infinite);

                watcher.PositionChanged += (s, e) =>
                {
                    if (e.Position != null && e.Position.Location != null && !e.Position.Location.IsUnknown)
                    {
                        timer.Dispose();
                        try { watcher.Stop(); watcher.Dispose(); } catch { }
                        tcs.TrySetResult(e.Position.Location);
                    }
                };
                watcher.StatusChanged += (s, e) =>
                {
                    if (e.Status == GeoPositionStatus.Disabled)
                    {
                        timer.Dispose();
                        try { watcher.Stop(); watcher.Dispose(); } catch { }
                        tcs.TrySetResult(null);
                    }
                };

                if (watcher.Permission == GeoPositionPermission.Denied)
                {
                    timer.Dispose();
                    watcher.Dispose();
                    tcs.TrySetResult(null);
                }
                else
                {
                    watcher.Start(true);
                    if (watcher.Position != null && watcher.Position.Location != null && !watcher.Position.Location.IsUnknown)
                    {
                        timer.Dispose();
                        try { watcher.Stop(); watcher.Dispose(); } catch { }
                        tcs.TrySetResult(watcher.Position.Location);
                    }
                }
            }
            catch
            {
                tcs.TrySetResult(null);
            }
            return tcs.Task;
        }

        public static bool IsAdministrativeSubdivisionName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string low = name.Trim().ToLowerInvariant();
            return low.Contains("township") || low.EndsWith(" precinct") || low.EndsWith(" county")
                || low.StartsWith("county of ") || low.EndsWith(" parish")
                || low.EndsWith(" district") || low.EndsWith(" census division");
        }

        private async Task<GeoLocation> ReverseGeocodeAsync(double lat, double lon, CancellationToken ct)
        {
            var nom = await TryNominatimReverseAsync(lat, lon, ct).ConfigureAwait(false);
            if (nom != null) return nom;

            try
            {
                string url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={0:F4}&longitude={1:F4}&localityLanguage=en",
                    lat, lon);
                var resp = await Http.GetStringAsync(url).ConfigureAwait(false);
                var d = _json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null) return null;

                string city = GetStr(d, "city");
                string locality = GetStr(d, "locality");
                string admin1 = GetStr(d, "principalSubdivision");

                if (IsAdministrativeSubdivisionName(city))
                    city = !IsAdministrativeSubdivisionName(locality) ? locality : "";

                if (string.IsNullOrWhiteSpace(city) && d.ContainsKey("localityInfo") && d["localityInfo"] is Dictionary<string, object> li)
                {
                    var admins = GetArr(li, "administrative");
                    if (admins != null)
                    {
                        for (int i = admins.Count - 1; i >= 0; i--)
                        {
                            var ad = admins[i] as Dictionary<string, object>;
                            if (ad == null) continue;
                            int level = GetInt(ad, "adminLevel", 0);
                            string nm = GetStr(ad, "name");
                            if (level >= 7 && level <= 9 && !IsAdministrativeSubdivisionName(nm))
                            {
                                city = nm;
                                break;
                            }
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(city)) city = !string.IsNullOrWhiteSpace(locality) ? locality : admin1;
                if (string.IsNullOrWhiteSpace(city)) city = "Current Location";

                return new GeoLocation
                {
                    Name = city,
                    Admin1 = admin1,
                    Country = GetStr(d, "countryName"),
                    CountryCode = GetStr(d, "countryCode"),
                    Latitude = lat,
                    Longitude = lon,
                    IsAutoDetected = true
                };
            }
            catch
            {
                return null;
            }
        }

        private async Task<GeoLocation> TryNominatimReverseAsync(double lat, double lon, CancellationToken ct)
        {
            try
            {
                string url = string.Format(CultureInfo.InvariantCulture,
                    "https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={0:F5}&lon={1:F5}&zoom=10&addressdetails=1&accept-language=en",
                    lat, lon);
                var resp = await Http.GetStringAsync(url).ConfigureAwait(false);
                var d = _json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null || !d.ContainsKey("address") || !(d["address"] is Dictionary<string, object> addr))
                    return null;

                string city = FirstCleanCity(addr, "city", "town", "village", "municipality", "hamlet", "suburb", "neighbourhood");
                if (string.IsNullOrWhiteSpace(city)) return null;

                string state = GetStr(addr, "state");
                string country = GetStr(addr, "country");
                string cc = GetStr(addr, "country_code").ToUpperInvariant();

                return new GeoLocation
                {
                    Name = city,
                    Admin1 = state,
                    Country = country,
                    CountryCode = cc,
                    Latitude = lat,
                    Longitude = lon,
                    IsAutoDetected = true
                };
            }
            catch
            {
                return null;
            }
        }

        private static string FirstCleanCity(Dictionary<string, object> addr, params string[] keys)
        {
            foreach (var k in keys)
            {
                string v = GetStr(addr, k);
                if (!string.IsNullOrWhiteSpace(v) && !IsAdministrativeSubdivisionName(v))
                    return v;
            }
            return "";
        }

        private async Task<GeoLocation> TryIpWhoIsAsync(CancellationToken ct)
        {
            try
            {
                var resp = await Http.GetStringAsync("https://ipwho.is/").ConfigureAwait(false);
                var d = _json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null || !GetBool(d, "success", true)) return null;
                double lat = GetDouble(d, "latitude", double.NaN);
                double lon = GetDouble(d, "longitude", double.NaN);
                if (double.IsNaN(lat) || double.IsNaN(lon)) return null;
                return new GeoLocation
                {
                    Name = GetStr(d, "city"),
                    Admin1 = GetStr(d, "region"),
                    Country = GetStr(d, "country"),
                    CountryCode = GetStr(d, "country_code"),
                    Latitude = lat,
                    Longitude = lon,
                    IsAutoDetected = true
                };
            }
            catch { return null; }
        }

        private async Task<GeoLocation> TryGeoJsAsync(CancellationToken ct)
        {
            try
            {
                var resp = await Http.GetStringAsync("https://get.geojs.io/v1/ip/geo.json").ConfigureAwait(false);
                var d = _json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null) return null;
                double lat = GetDouble(d, "latitude", double.NaN);
                double lon = GetDouble(d, "longitude", double.NaN);
                if (double.IsNaN(lat) || double.IsNaN(lon)) return null;
                return new GeoLocation
                {
                    Name = GetStr(d, "city"),
                    Admin1 = GetStr(d, "region"),
                    Country = GetStr(d, "country"),
                    CountryCode = GetStr(d, "country_code"),
                    Latitude = lat,
                    Longitude = lon,
                    IsAutoDetected = true
                };
            }
            catch { return null; }
        }

        private async Task<GeoLocation> TryIpApiAsync(CancellationToken ct)
        {
            try
            {
                var resp = await Http.GetStringAsync("http://ip-api.com/json/").ConfigureAwait(false);
                var d = _json.Deserialize<Dictionary<string, object>>(resp);
                if (d == null) return null;
                double lat = GetDouble(d, "lat", double.NaN);
                double lon = GetDouble(d, "lon", double.NaN);
                if (double.IsNaN(lat) || double.IsNaN(lon)) return null;
                return new GeoLocation
                {
                    Name = GetStr(d, "city"),
                    Admin1 = GetStr(d, "regionName"),
                    Country = GetStr(d, "country"),
                    CountryCode = GetStr(d, "countryCode"),
                    Latitude = lat,
                    Longitude = lon,
                    IsAutoDetected = true
                };
            }
            catch { return null; }
        }

        public static void ParseLocationQuery(string rawQuery, out string cityPart, out string regionHint)
        {
            cityPart = (rawQuery ?? "").Trim();
            regionHint = "";
            if (string.IsNullOrWhiteSpace(cityPart)) return;

            int comma = cityPart.IndexOf(',');
            if (comma > 0)
            {
                regionHint = cityPart.Substring(comma + 1).Trim();
                cityPart = cityPart.Substring(0, comma).Trim();
                return;
            }

            var parts = cityPart.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                string last = parts[parts.Length - 1];
                if (last.Length == 2 && UsStates.ContainsKey(last))
                {
                    regionHint = last;
                    cityPart = string.Join(" ", parts, 0, parts.Length - 1);
                }
            }
        }

        private static bool MatchesRegionHint(GeoLocation loc, string regionHint)
        {
            if (string.IsNullOrWhiteSpace(regionHint)) return true;
            string hint = regionHint.Trim();
            string expandedState;
            bool isUsStateAbbr = UsStates.TryGetValue(hint, out expandedState);

            string admin = loc.Admin1 ?? "";
            string country = loc.Country ?? "";
            string cc = loc.CountryCode ?? "";

            if (isUsStateAbbr)
            {
                if (cc.Equals("US", StringComparison.OrdinalIgnoreCase) &&
                    (admin.Equals(expandedState, StringComparison.OrdinalIgnoreCase) ||
                     admin.Equals(hint, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            if (admin.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (country.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (cc.Equals(hint, StringComparison.OrdinalIgnoreCase)) return true;
            if ((hint.Equals("USA", StringComparison.OrdinalIgnoreCase) || hint.Equals("US", StringComparison.OrdinalIgnoreCase)) &&
                cc.Equals("US", StringComparison.OrdinalIgnoreCase)) return true;
            if (hint.Equals("UK", StringComparison.OrdinalIgnoreCase) && cc.Equals("GB", StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        public async Task<List<GeoLocation>> SearchLocationsAsync(string query, CancellationToken ct = default(CancellationToken))
        {
            var results = new List<GeoLocation>();
            if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
                return results;

            string cityPart, regionHint;
            ParseLocationQuery(query, out cityPart, out regionHint);

            if (!string.IsNullOrWhiteSpace(cityPart))
            {
                try
                {
                    string encoded = Uri.EscapeDataString(cityPart);
                    string url = "https://geocoding-api.open-meteo.com/v1/search?name=" + encoded + "&count=20&language=en&format=json";
                    var resp = await Http.GetStringAsync(url).ConfigureAwait(false);
                    var parsed = ParseOpenMeteoGeocodingResponse(resp, regionHint);
                    results.AddRange(parsed);
                }
                catch { }
            }

            if (results.Count == 0 || (!string.IsNullOrWhiteSpace(regionHint) && !results.Any(r => MatchesRegionHint(r, regionHint))))
            {
                var nomResults = await TryNominatimSearchAsync(query.Trim(), ct).ConfigureAwait(false);
                foreach (var nr in nomResults)
                {
                    if (!results.Any(x => x.DisplayName.Equals(nr.DisplayName, StringComparison.OrdinalIgnoreCase)))
                        results.Insert(0, nr);
                }
            }

            if (results.Count == 0)
            {
                string qLow = query.Trim();
                foreach (var fallback in BuiltInCities())
                {
                    if (fallback.DisplayName.IndexOf(qLow, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (!string.IsNullOrWhiteSpace(cityPart) && fallback.Name.IndexOf(cityPart, StringComparison.OrdinalIgnoreCase) >= 0 && MatchesRegionHint(fallback, regionHint)))
                    {
                        results.Add(fallback);
                    }
                }
            }

            return results.Take(8).ToList();
        }

        public List<GeoLocation> ParseOpenMeteoGeocodingResponse(string jsonResp, string regionHint)
        {
            var results = new List<GeoLocation>();
            var root = _json.Deserialize<Dictionary<string, object>>(jsonResp);
            var arr = GetArr(root, "results");
            if (arr == null) return results;

            var allMatches = new List<GeoLocation>();
            foreach (var item in arr)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                allMatches.Add(new GeoLocation
                {
                    Name = GetStr(d, "name"),
                    Admin1 = GetStr(d, "admin1"),
                    Country = GetStr(d, "country"),
                    CountryCode = GetStr(d, "country_code"),
                    Latitude = GetDouble(d, "latitude", 0),
                    Longitude = GetDouble(d, "longitude", 0),
                    IsAutoDetected = false
                });
            }

            if (!string.IsNullOrWhiteSpace(regionHint))
            {
                var filtered = allMatches.Where(l => MatchesRegionHint(l, regionHint)).ToList();
                results.AddRange(filtered);
                if (results.Count < 4)
                {
                    foreach (var m in allMatches)
                        if (!results.Contains(m) && results.Count < 8) results.Add(m);
                }
            }
            else
            {
                results.AddRange(allMatches.Take(8));
            }
            return results;
        }

        private async Task<List<GeoLocation>> TryNominatimSearchAsync(string query, CancellationToken ct)
        {
            var list = new List<GeoLocation>();
            try
            {
                string url = "https://nominatim.openstreetmap.org/search?q=" + Uri.EscapeDataString(query) + "&format=jsonv2&addressdetails=1&limit=6&accept-language=en";
                var resp = await Http.GetStringAsync(url).ConfigureAwait(false);
                var arr = _json.DeserializeObject(resp) as IList;
                if (arr == null) return list;

                foreach (var item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    double lat = GetDouble(d, "lat", double.NaN);
                    double lon = GetDouble(d, "lon", double.NaN);
                    if (double.IsNaN(lat) || double.IsNaN(lon)) continue;

                    var addr = d.ContainsKey("address") ? d["address"] as Dictionary<string, object> : null;
                    string name = addr != null
                        ? FirstCleanCity(addr, "city", "town", "village", "municipality", "hamlet", "county")
                        : "";
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = GetStr(d, "name");
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            string disp = GetStr(d, "display_name");
                            int comma = disp.IndexOf(',');
                            name = comma > 0 ? disp.Substring(0, comma).Trim() : disp;
                        }
                    }

                    string admin1 = addr != null ? GetStr(addr, "state") : "";
                    string country = addr != null ? GetStr(addr, "country") : "";
                    string cc = addr != null ? GetStr(addr, "country_code").ToUpperInvariant() : "";

                    list.Add(new GeoLocation
                    {
                        Name = name,
                        Admin1 = admin1,
                        Country = country,
                        CountryCode = cc,
                        Latitude = lat,
                        Longitude = lon,
                        IsAutoDetected = false
                    });
                }
            }
            catch { }
            return list;
        }

        public async Task<WeatherData> FetchWeatherAsync(GeoLocation location, CancellationToken ct = default(CancellationToken))
        {
            if (location == null) throw new ArgumentNullException(nameof(location));

            string url = string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}" +
                "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,precipitation,weather_code,cloud_cover,surface_pressure,wind_speed_10m,wind_direction_10m,wind_gusts_10m,dew_point_2m,visibility,uv_index" +
                "&hourly=temperature_2m,precipitation_probability,precipitation,weather_code,is_day,wind_speed_10m" +
                "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max,precipitation_probability_max,wind_speed_10m_max" +
                "&timezone=auto&forecast_days=7",
                location.Latitude, location.Longitude);

            var resp = await Http.GetStringAsync(url).ConfigureAwait(false);
            return ParseOpenMeteoForecastResponse(resp, location);
        }

        public WeatherData ParseOpenMeteoForecastResponse(string resp, GeoLocation location)
        {
            var root = _json.Deserialize<Dictionary<string, object>>(resp);
            if (root == null) throw new InvalidOperationException("Empty weather response.");

            var data = new WeatherData
            {
                Location = location,
                FetchedUtc = DateTime.UtcNow,
                UtcOffsetSeconds = GetInt(root, "utc_offset_seconds", (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds),
                TimezoneAbbreviation = GetStr(root, "timezone_abbreviation")
            };

            if (root.ContainsKey("current") && root["current"] is Dictionary<string, object> cur)
            {
                data.TemperatureC = GetDouble(cur, "temperature_2m", 20);
                data.FeelsLikeC = GetDouble(cur, "apparent_temperature", data.TemperatureC);
                data.HumidityPercent = GetInt(cur, "relative_humidity_2m", 50);
                data.DewPointC = GetDouble(cur, "dew_point_2m", data.TemperatureC - 6);
                data.IsDay = GetInt(cur, "is_day", 1) == 1;
                data.PrecipitationMm = GetDouble(cur, "precipitation", 0);
                data.WeatherCode = GetInt(cur, "weather_code", 0);
                data.CloudCoverPercent = GetInt(cur, "cloud_cover", 25);
                data.PressureHpa = GetDouble(cur, "surface_pressure", 1013.25);
                data.WindSpeedKmh = GetDouble(cur, "wind_speed_10m", 10);
                data.WindGustsKmh = GetDouble(cur, "wind_gusts_10m", data.WindSpeedKmh);
                data.WindDirectionDeg = GetInt(cur, "wind_direction_10m", 220);
                data.VisibilityMeters = GetDouble(cur, "visibility", 16000);
                data.UvIndex = GetDouble(cur, "uv_index", 0);
            }

            if (root.ContainsKey("daily") && root["daily"] is Dictionary<string, object> daily)
            {
                var times = GetArr(daily, "time");
                var codes = GetArr(daily, "weather_code");
                var maxT = GetArr(daily, "temperature_2m_max");
                var minT = GetArr(daily, "temperature_2m_min");
                var sr = GetArr(daily, "sunrise");
                var ss = GetArr(daily, "sunset");
                var uv = GetArr(daily, "uv_index_max");
                var pp = GetArr(daily, "precipitation_probability_max");
                var wMax = GetArr(daily, "wind_speed_10m_max");

                int count = times != null ? times.Count : 0;
                for (int i = 0; i < count; i++)
                {
                    var item = new DailyForecastItem
                    {
                        Date = ParseIsoDate(ArrStr(times, i)),
                        WeatherCode = ArrInt(codes, i, 0),
                        MaxTempC = ArrDouble(maxT, i, 20),
                        MinTempC = ArrDouble(minT, i, 10),
                        Sunrise = ParseIsoDate(ArrStr(sr, i)),
                        Sunset = ParseIsoDate(ArrStr(ss, i)),
                        UvIndexMax = ArrDouble(uv, i, 3),
                        PrecipProbabilityMax = ArrInt(pp, i, 0),
                        WindMaxKmh = ArrDouble(wMax, i, 12)
                    };
                    data.Daily.Add(item);
                }

                if (data.Daily.Count > 0)
                {
                    data.Sunrise = data.Daily[0].Sunrise;
                    data.Sunset = data.Daily[0].Sunset;
                }
            }

            if (root.ContainsKey("hourly") && root["hourly"] is Dictionary<string, object> hourly)
            {
                var times = GetArr(hourly, "time");
                var temps = GetArr(hourly, "temperature_2m");
                var pprob = GetArr(hourly, "precipitation_probability");
                var pmm = GetArr(hourly, "precipitation");
                var codes = GetArr(hourly, "weather_code");
                var isDay = GetArr(hourly, "is_day");
                var winds = GetArr(hourly, "wind_speed_10m");

                DateTime locNow = data.LocationLocalNow;
                DateTime floorNow = new DateTime(locNow.Year, locNow.Month, locNow.Day, locNow.Hour, 0, 0);

                int count = times != null ? times.Count : 0;
                for (int i = 0; i < count; i++)
                {
                    DateTime t = ParseIsoDate(ArrStr(times, i));
                    if (t < floorNow) continue;
                    data.Hourly.Add(new HourlyForecastItem
                    {
                        LocalTime = t,
                        TempC = ArrDouble(temps, i, data.TemperatureC),
                        PrecipProbability = ArrInt(pprob, i, 0),
                        PrecipMm = ArrDouble(pmm, i, 0),
                        WeatherCode = ArrInt(codes, i, data.WeatherCode),
                        IsDay = ArrInt(isDay, i, 1) == 1,
                        WindKmh = ArrDouble(winds, i, data.WindSpeedKmh)
                    });
                    if (data.Hourly.Count >= 24) break;
                }

                if (data.Hourly.Count == 0 && count > 0)
                {
                    for (int i = 0; i < Math.Min(24, count); i++)
                    {
                        data.Hourly.Add(new HourlyForecastItem
                        {
                            LocalTime = ParseIsoDate(ArrStr(times, i)),
                            TempC = ArrDouble(temps, i, data.TemperatureC),
                            PrecipProbability = ArrInt(pprob, i, 0),
                            PrecipMm = ArrDouble(pmm, i, 0),
                            WeatherCode = ArrInt(codes, i, data.WeatherCode),
                            IsDay = ArrInt(isDay, i, 1) == 1,
                            WindKmh = ArrDouble(winds, i, data.WindSpeedKmh)
                        });
                    }
                }
            }

            return data;
        }

        public static WeatherData CreateOfflineDemoWeather(GeoLocation location = null, WeatherSceneKind? forcedScene = null)
        {
            var loc = location ?? new GeoLocation
            {
                Name = "Little Rock",
                Admin1 = "Arkansas",
                Country = "United States",
                CountryCode = "US",
                Latitude = 34.7465,
                Longitude = -92.2896,
                IsAutoDetected = false
            };

            DateTime now = DateTime.Now;
            DateTime today = now.Date;
            DateTime sunrise = today.AddHours(6).AddMinutes(48);
            DateTime sunset = today.AddHours(17).AddMinutes(22);
            bool isDay = now >= sunrise && now <= sunset;

            int wmo = 2;
            int clouds = 48;
            double tempC = 14.5;
            double wind = 18.0;
            int humid = 62;

            if (forcedScene.HasValue)
            {
                switch (forcedScene.Value)
                {
                    case WeatherSceneKind.Clear: wmo = 0; clouds = 8; tempC = 22.0; wind = 10; humid = 44; break;
                    case WeatherSceneKind.PartlyCloudy: wmo = 2; clouds = 45; tempC = 18.5; wind = 14; humid = 55; break;
                    case WeatherSceneKind.Cloudy: wmo = 2; clouds = 72; tempC = 15.0; wind = 16; humid = 66; break;
                    case WeatherSceneKind.Overcast: wmo = 3; clouds = 96; tempC = 12.0; wind = 20; humid = 76; break;
                    case WeatherSceneKind.Fog: wmo = 45; clouds = 85; tempC = 9.5; wind = 6; humid = 96; break;
                    case WeatherSceneKind.Drizzle: wmo = 53; clouds = 90; tempC = 11.0; wind = 15; humid = 88; break;
                    case WeatherSceneKind.Rain: wmo = 63; clouds = 95; tempC = 12.5; wind = 24; humid = 91; break;
                    case WeatherSceneKind.HeavyRain: wmo = 65; clouds = 100; tempC = 11.5; wind = 34; humid = 95; break;
                    case WeatherSceneKind.Snow: wmo = 73; clouds = 88; tempC = -2.5; wind = 18; humid = 84; break;
                    case WeatherSceneKind.HeavySnow: wmo = 75; clouds = 98; tempC = -5.5; wind = 32; humid = 90; break;
                    case WeatherSceneKind.Thunderstorm: wmo = 95; clouds = 100; tempC = 17.0; wind = 42; humid = 89; break;
                }
            }

            var data = new WeatherData
            {
                Location = loc,
                FetchedUtc = DateTime.UtcNow,
                UtcOffsetSeconds = (int)TimeZoneInfo.Local.GetUtcOffset(now).TotalSeconds,
                TimezoneAbbreviation = "LOCAL",
                TemperatureC = tempC,
                FeelsLikeC = tempC - 1.2,
                HumidityPercent = humid,
                DewPointC = tempC - (100 - humid) * 0.2,
                WindSpeedKmh = wind,
                WindGustsKmh = wind * 1.45,
                WindDirectionDeg = 235,
                PressureHpa = wmo >= 61 ? 1004.5 : 1018.2,
                VisibilityMeters = wmo == 45 ? 1200 : (wmo >= 63 ? 6500 : 16000),
                UvIndex = isDay ? (wmo <= 2 ? 4.2 : 1.4) : 0,
                CloudCoverPercent = clouds,
                PrecipitationMm = wmo >= 51 ? 2.4 : 0.0,
                WeatherCode = wmo,
                IsDay = isDay,
                Sunrise = sunrise,
                Sunset = sunset,
                IsOfflineFallback = !forcedScene.HasValue
            };

            DateTime hStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0);
            int[] sampleCodes = { wmo, wmo, 2, 2, 1, 0, 0, 1, 2, 3, 61, 63, 2, 1, 0, 0, 1, 2, 2, 1, 0, 0, 1, 2 };
            for (int i = 0; i < 24; i++)
            {
                DateTime ht = hStart.AddHours(i);
                double diurnal = i == 0 ? 0.0 : Math.Sin((ht.Hour - 9) * Math.PI / 12.0) * 4.5 - Math.Sin((hStart.Hour - 9) * Math.PI / 12.0) * 4.5;
                bool hDay = ht.TimeOfDay >= sunrise.TimeOfDay && ht.TimeOfDay <= sunset.TimeOfDay;
                int hc = i < 4 ? wmo : sampleCodes[i % sampleCodes.Length];
                data.Hourly.Add(new HourlyForecastItem
                {
                    LocalTime = ht,
                    TempC = tempC + diurnal,
                    PrecipProbability = hc >= 51 ? 65 : (hc == 3 ? 20 : 5),
                    PrecipMm = hc >= 61 ? 1.8 : 0,
                    WeatherCode = hc,
                    IsDay = hDay,
                    WindKmh = wind * (0.8 + 0.3 * Math.Sin(i * 0.5))
                });
            }

            int[] dayCodes = { wmo, 2, 61, 63, 1, 0, 2 };
            double[] dayHi = { tempC + 3.5, tempC + 2.0, tempC - 1.0, tempC - 2.5, tempC + 1.5, tempC + 4.5, tempC + 3.0 };
            double[] dayLo = { tempC - 4.5, tempC - 5.0, tempC - 6.0, tempC - 7.0, tempC - 5.5, tempC - 3.0, tempC - 4.0 };
            int[] dayPop = { wmo >= 51 ? 75 : 15, 20, 60, 80, 10, 5, 25 };

            for (int i = 0; i < 7; i++)
            {
                DateTime d = today.AddDays(i);
                data.Daily.Add(new DailyForecastItem
                {
                    Date = d,
                    WeatherCode = dayCodes[i],
                    MaxTempC = dayHi[i],
                    MinTempC = dayLo[i],
                    PrecipProbabilityMax = dayPop[i],
                    UvIndexMax = dayCodes[i] <= 2 ? 5.0 : 2.0,
                    Sunrise = d.AddHours(6).AddMinutes(48 + i),
                    Sunset = d.AddHours(17).AddMinutes(22 - i),
                    WindMaxKmh = wind + i * 1.2
                });
            }

            return data;
        }

        public static List<GeoLocation> BuiltInCities()
        {
            return new List<GeoLocation>
            {
                new GeoLocation { Name = "Little Rock", Admin1 = "Arkansas", Country = "United States", CountryCode = "US", Latitude = 34.7465, Longitude = -92.2896 },
                new GeoLocation { Name = "New York", Admin1 = "New York", Country = "United States", CountryCode = "US", Latitude = 40.7128, Longitude = -74.0060 },
                new GeoLocation { Name = "Chicago", Admin1 = "Illinois", Country = "United States", CountryCode = "US", Latitude = 41.8781, Longitude = -87.6298 },
                new GeoLocation { Name = "Los Angeles", Admin1 = "California", Country = "United States", CountryCode = "US", Latitude = 34.0522, Longitude = -118.2437 },
                new GeoLocation { Name = "Dallas", Admin1 = "Texas", Country = "United States", CountryCode = "US", Latitude = 32.7767, Longitude = -96.7970 },
                new GeoLocation { Name = "Seattle", Admin1 = "Washington", Country = "United States", CountryCode = "US", Latitude = 47.6062, Longitude = -122.3321 },
                new GeoLocation { Name = "Miami", Admin1 = "Florida", Country = "United States", CountryCode = "US", Latitude = 25.7617, Longitude = -80.1918 },
                new GeoLocation { Name = "Denver", Admin1 = "Colorado", Country = "United States", CountryCode = "US", Latitude = 39.7392, Longitude = -104.9903 },
                new GeoLocation { Name = "Nashville", Admin1 = "Tennessee", Country = "United States", CountryCode = "US", Latitude = 36.1627, Longitude = -86.7816 },
                new GeoLocation { Name = "London", Admin1 = "England", Country = "United Kingdom", CountryCode = "GB", Latitude = 51.5072, Longitude = -0.1276 },
                new GeoLocation { Name = "Tokyo", Admin1 = "Tokyo", Country = "Japan", CountryCode = "JP", Latitude = 35.6762, Longitude = 139.6503 }
            };
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            return d != null && d.ContainsKey(k) && d[k] != null ? Convert.ToString(d[k], CultureInfo.InvariantCulture) : "";
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return def;
            try { return Convert.ToBoolean(d[k], CultureInfo.InvariantCulture); } catch { return def; }
        }

        private static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return def;
            try { return Convert.ToInt32(Math.Round(Convert.ToDouble(d[k], CultureInfo.InvariantCulture))); } catch { return def; }
        }

        private static double GetDouble(Dictionary<string, object> d, string k, double def)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return def;
            try { return Convert.ToDouble(d[k], CultureInfo.InvariantCulture); } catch { return def; }
        }

        private static IList GetArr(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k)) return null;
            return d[k] as IList;
        }

        private static string ArrStr(IList arr, int i)
        {
            if (arr == null || i < 0 || i >= arr.Count || arr[i] == null) return "";
            return Convert.ToString(arr[i], CultureInfo.InvariantCulture);
        }

        private static int ArrInt(IList arr, int i, int def)
        {
            if (arr == null || i < 0 || i >= arr.Count || arr[i] == null) return def;
            try { return Convert.ToInt32(Math.Round(Convert.ToDouble(arr[i], CultureInfo.InvariantCulture))); } catch { return def; }
        }

        private static double ArrDouble(IList arr, int i, double def)
        {
            if (arr == null || i < 0 || i >= arr.Count || arr[i] == null) return def;
            try { return Convert.ToDouble(arr[i], CultureInfo.InvariantCulture); } catch { return def; }
        }

        private static DateTime ParseIsoDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return DateTime.Now;
            DateTime dt;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt;
            return DateTime.Now;
        }
    }
}
