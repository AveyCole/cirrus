# Cirrus

[Support on Ko-fi](https://ko-fi.com/aveycole) | [Buy Me a Coffee](https://buymeacoffee.com/aveycole)

A calm, animated weather app for Windows.

- **A living sky:** procedural clouds, sun glow and rays, stars, the real moon phase, aurora, fog, rain, snow and lightning, all drawn to match the current conditions and time of day.
- **Forecasts:** current conditions, an hourly forecast with a temperature curve, a 7-day outlook, and details (wind, humidity, UV, pressure, visibility, sunrise/sunset, moon).
- **Ambient sound:** a procedural soundscape that follows the weather (wind, rain, thunder, snow hush, birds, crickets), with a volume control.
- **Locations:** detects where you are (Windows Location, falling back to IP lookup), city search, and saved places. °F / °C.
- **No account or API key:** forecasts come from [Open-Meteo](https://open-meteo.com). Search uses Open-Meteo geocoding with a Nominatim fallback.

There's also a Nintendo 3DS version: [cirrus-3ds](https://github.com/AveyCole/cirrus-3ds).

## Install
Download `Cirrus.exe` from the [Releases](https://github.com/AveyCole/cirrus/releases) page and run it. It needs 64-bit Windows with .NET Framework 4.x, which is built into Windows 10 and 11. There's no installer.

Settings are saved to `%APPDATA%\CirrusWeather\settings.json`.

## Build
```powershell
.\build.ps1
```
It compiles with the C# compiler from Visual Studio 2017 Build Tools if present, otherwise the one that comes with .NET Framework (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`). It also rebuilds `Cirrus.ico` from `MakeIcon.cs`, then writes `Cirrus.exe`.

| File | Role |
|---|---|
| `MainForm.cs` | Window, layout, input, app flow |
| `WeatherSceneRenderer.cs` | The animated sky |
| `WeatherSoundEngine.cs` | Procedural ambient soundscape |
| `WeatherService.cs` | Open-Meteo forecasts, geocoding, location detection |
| `WeatherModels.cs` | Data types and weather-code mapping |
| `WeatherIcons.cs` | Condition icons |
| `SettingsStore.cs` | Settings persistence |
| `MakeIcon.cs` | Generates the app icon |

## Support
<p align="center">
  <img src="assets/cheddar-butt.jpg" width="260" alt="Gray and white cat yawning among dry oak leaves"><br>
  <em>Cheddar Butt</em>
</p>
<p align="center">
  <a href="https://ko-fi.com/aveycole">Support on Ko-fi</a> | <a href="https://buymeacoffee.com/aveycole">Buy Me a Coffee</a>
</p>