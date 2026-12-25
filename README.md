
# GUI 

A super lightweight, native C# .NET 8 WinForms application, a superior replacement for vibranceGUI, supporting multi-GPU, Gamma, and Black Boost.

## Requirements

- Windows 10 or 11, 64-bit.
- **.NET Desktop Runtime 8 or newer, x64**: <https://dotnet.microsoft.com/download/dotnet>. Pick *.NET Desktop Runtime*, not the plain *.NET Runtime* or ASP.NET Core.

## Color filter and per-map colors (CS2)

- **Color** (every game): Temperature, Tint, High/Low key, Contrast, Highlights, Shadows, Split tone (teal shadows, orange highlights) and Fade (faded film) on top of Vibrance, Gamma and Black Boost, with a few presets to start from, including cinematic ones: *Teal & Orange*, *Old Film*, *Cold Night*, *Positive Film*, *Negative Film*, *Bleach Bypass*, *Retro*. The last four and *Vivid* also set Vibrance. **Save** next to the preset list keeps your own mix (color sliders and Vibrance) as a preset for every game and map. Screenshots and recordings usually do not show these colors.
- **Per map** (CS2): in the cs2.exe profile pick a map, tick *Own colors for this map* and set it up. The colors switch by themselves when the map changes; other maps and the main menu use the default. Needs the CS2 **Setup** (GSI config).
- Everything goes through the gamma ramp and the driver's (or on Intel / AMD, Windows') vibrance, nothing touches the game. While Windows blocks the gamma ramp (e.g. HDR), none of the Color sliders are applied.
