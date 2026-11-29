using System;
using System.Collections.Generic;

namespace Cirrus
{
    public enum WeatherSceneKind
    {
        Clear,
        PartlyCloudy,
        Cloudy,
        Overcast,
        Fog,
        Drizzle,
        Rain,
        HeavyRain,
        Snow,
        HeavySnow,
        Thunderstorm
    }

    public class GeoLocation
    {
        public string Name { get; set; }
        public string Admin1 { get; set; }
        public string Country { get; set; }
        public string CountryCode { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public bool IsAutoDetected { get; set; }

        public string DisplayName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Name)) return "Unknown Location";
                if (!string.IsNullOrWhiteSpace(Admin1))
                {
                    if (!string.IsNullOrWhiteSpace(CountryCode) && CountryCode.Equals("US", StringComparison.OrdinalIgnoreCase))
                        return Name + ", " + AbbreviateUsState(Admin1);
                    if (!string.Equals(Admin1, Name, StringComparison.OrdinalIgnoreCase))
                        return Name + ", " + Admin1;
                }
                if (!string.IsNullOrWhiteSpace(Country))
                    return Name + ", " + Country;
                return Name;
            }
        }

        public string ShortName => string.IsNullOrWhiteSpace(Name) ? "Unknown" : Name;

        private static string AbbreviateUsState(string state)
        {
            if (string.IsNullOrWhiteSpace(state)) return "";
            if (state.Length <= 2) return state.ToUpperInvariant();
            switch (state.Trim().ToLowerInvariant())
            {
                case "alabama": return "AL";
                case "alaska": return "AK";
                case "arizona": return "AZ";
                case "arkansas": return "AR";
                case "california": return "CA";
                case "colorado": return "CO";
                case "connecticut": return "CT";
                case "delaware": return "DE";
                case "district of columbia": return "DC";
                case "florida": return "FL";
                case "georgia": return "GA";
                case "hawaii": return "HI";
                case "idaho": return "ID";
                case "illinois": return "IL";
                case "indiana": return "IN";
                case "iowa": return "IA";
                case "kansas": return "KS";
                case "kentucky": return "KY";
                case "louisiana": return "LA";
                case "maine": return "ME";
                case "maryland": return "MD";
                case "massachusetts": return "MA";
                case "michigan": return "MI";
                case "minnesota": return "MN";
                case "mississippi": return "MS";
                case "missouri": return "MO";
                case "montana": return "MT";
                case "nebraska": return "NE";
                case "nevada": return "NV";
                case "new hampshire": return "NH";
                case "new jersey": return "NJ";
                case "new mexico": return "NM";
                case "new york": return "NY";
                case "north carolina": return "NC";
                case "north dakota": return "ND";
                case "ohio": return "OH";
                case "oklahoma": return "OK";
                case "oregon": return "OR";
                case "pennsylvania": return "PA";
                case "rhode island": return "RI";
                case "south carolina": return "SC";
                case "south dakota": return "SD";
                case "tennessee": return "TN";
                case "texas": return "TX";
                case "utah": return "UT";
                case "vermont": return "VT";
                case "virginia": return "VA";
                case "washington": return "WA";
                case "west virginia": return "WV";
                case "wisconsin": return "WI";
                case "wyoming": return "WY";
                default: return state;
            }
        }
    }

    public class HourlyForecastItem
    {
        public DateTime LocalTime { get; set; }
        public double TempC { get; set; }
        public int PrecipProbability { get; set; }
        public double PrecipMm { get; set; }
        public int WeatherCode { get; set; }
        public bool IsDay { get; set; }
        public double WindKmh { get; set; }
    }

    public class DailyForecastItem
    {
        public DateTime Date { get; set; }
        public int WeatherCode { get; set; }
        public double MaxTempC { get; set; }
        public double MinTempC { get; set; }
        public int PrecipProbabilityMax { get; set; }
        public double UvIndexMax { get; set; }
        public DateTime Sunrise { get; set; }
        public DateTime Sunset { get; set; }
        public double WindMaxKmh { get; set; }
    }

    public class WeatherData
    {
        public GeoLocation Location { get; set; }
        public DateTime FetchedUtc { get; set; }
        public int UtcOffsetSeconds { get; set; }
        public string TimezoneAbbreviation { get; set; }

        public double TemperatureC { get; set; }
        public double FeelsLikeC { get; set; }
        public int HumidityPercent { get; set; }
        public double DewPointC { get; set; }
        public double WindSpeedKmh { get; set; }
        public double WindGustsKmh { get; set; }
        public int WindDirectionDeg { get; set; }
        public double PressureHpa { get; set; }
        public double VisibilityMeters { get; set; }
        public double UvIndex { get; set; }
        public int CloudCoverPercent { get; set; }
        public double PrecipitationMm { get; set; }
        public int WeatherCode { get; set; }
        public bool IsDay { get; set; }

        public DateTime Sunrise { get; set; }
        public DateTime Sunset { get; set; }

        public List<HourlyForecastItem> Hourly { get; set; } = new List<HourlyForecastItem>();
        public List<DailyForecastItem> Daily { get; set; } = new List<DailyForecastItem>();

        public bool IsOfflineFallback { get; set; }

        public DateTime LocationLocalNow
        {
            get { return DateTime.UtcNow.AddSeconds(UtcOffsetSeconds); }
        }

        public WeatherSceneKind SceneKind
        {
            get { return WeatherCodeHelper.ToSceneKind(WeatherCode, CloudCoverPercent); }
        }

        public string ConditionLabel
        {
            get { return WeatherCodeHelper.Describe(WeatherCode); }
        }
    }

    public static class WeatherCodeHelper
    {
        public static string Describe(int wmo)
        {
            switch (wmo)
            {
                case 0: return "Clear";
                case 1: return "Mostly Clear";
                case 2: return "Partly Cloudy";
                case 3: return "Overcast";
                case 45: return "Fog";
                case 48: return "Freezing Fog";
                case 51: return "Light Drizzle";
                case 53: return "Drizzle";
                case 55: return "Heavy Drizzle";
                case 56: return "Freezing Drizzle";
                case 57: return "Heavy Freezing Drizzle";
                case 61: return "Light Rain";
                case 63: return "Rain";
                case 65: return "Heavy Rain";
                case 66: return "Freezing Rain";
                case 67: return "Heavy Freezing Rain";
                case 71: return "Light Snow";
                case 73: return "Snow";
                case 75: return "Heavy Snow";
                case 77: return "Snow Grains";
                case 80: return "Light Showers";
                case 81: return "Rain Showers";
                case 82: return "Heavy Showers";
                case 85: return "Snow Showers";
                case 86: return "Heavy Snow Showers";
                case 95: return "Thunderstorm";
                case 96: return "Thunderstorm & Hail";
                case 99: return "Severe Thunderstorm";
                default: return "Fair";
            }
        }

        public static WeatherSceneKind ToSceneKind(int wmo, int cloudCover)
        {
            if (wmo >= 95) return WeatherSceneKind.Thunderstorm;
            if (wmo == 75 || wmo == 86) return WeatherSceneKind.HeavySnow;
            if (wmo >= 71 && wmo <= 77 || wmo == 85) return WeatherSceneKind.Snow;
            if (wmo == 65 || wmo == 67 || wmo == 82) return WeatherSceneKind.HeavyRain;
            if (wmo >= 61 && wmo <= 66 || wmo == 80 || wmo == 81) return WeatherSceneKind.Rain;
            if (wmo >= 51 && wmo <= 57) return WeatherSceneKind.Drizzle;
            if (wmo == 45 || wmo == 48) return WeatherSceneKind.Fog;
            if (wmo == 3) return WeatherSceneKind.Overcast;
            if (wmo == 2) return WeatherSceneKind.PartlyCloudy;
            if (wmo == 1) return cloudCover > 45 ? WeatherSceneKind.PartlyCloudy : WeatherSceneKind.Clear;
            if (wmo == 0)
            {
                if (cloudCover >= 70) return WeatherSceneKind.Cloudy;
                if (cloudCover >= 30) return WeatherSceneKind.PartlyCloudy;
                return WeatherSceneKind.Clear;
            }
            return WeatherSceneKind.PartlyCloudy;
        }

        public static string WindDirectionCompass(int deg)
        {
            string[] dirs = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
            int idx = (int)Math.Round(((deg % 360) + 360) % 360 / 22.5) % 16;
            return dirs[idx];
        }

        public static string UvDescription(double uv)
        {
            if (uv < 3) return "Low";
            if (uv < 6) return "Moderate";
            if (uv < 8) return "High";
            if (uv < 11) return "Very High";
            return "Extreme";
        }
    }
}
