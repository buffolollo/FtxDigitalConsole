# FTX Digital Console

A modern Windows WPF console for amateur-radio audio work: a Yaesu-style
spectrum scope/waterfall, receive monitoring, WAV playback, live microphone
transmission, and direct CAT PTT. It has no dependency on any external
digital-mode engine.

Application icon: `Assets/app-icon.ico` (source PNG: `Assets/app-icon.png`).
The icon is set as both the executable icon and each window icon.

## Features

- **Yaesu-style Spectrum Scope / Waterfall** - opens in its own window from the
  **Waterfall** button. Green spectrum trace with grid, falling colour-mapped
  waterfall (frequency on X, time on Y), VFO/mode/status bar, frequency ruler,
  centre marker, and HOLD / SPAN / CENT-FIX / EXPD controls. The engine runs a
  2048-point Hann-windowed FFT with rolling AGC so the noise floor stays blue
  and strong signals turn yellow/red. Selectable spans (3/6/12/24 kHz), gain,
  and refresh rate: **5 / 10 / 15 / 20 / 30 / 60 fps**. Span changes are
  interpolated smoothly. The receive monitor is released while the scope owns
  the input and restored when the scope closes.
- **Dynamic VFO** - tactical frequency readout (`7.106.000`), band/mode/step
  badges, tuning strip, mouse wheel/drag tuning, keyboard arrows with
  hold-to-repeat acceleration, digit-group and step selectors, and band
  presets. Tuning intents are published as events and are preview-only until
  CAT is connected; when connected they send the Yaesu `FA.........;` command.
- **Volume / boost slider** (0-200%) for monitoring, playback and live-voice
  output; above 100% the PCM samples are amplified directly with clipping
  protection.
- **Receive monitoring** - route the radio's USB receive audio to a local PC
  playback device (`Start monitor` / `Stop monitor`). Receive-only, no PTT.
- **Audio recording** to WAV files under `bin\Debug\net10.0-windows\Recordings\`.
- **Audio transmission** of any WAV file, the last recording, or a selected
  recording, with CAT PTT.
- **Live voice** - route a computer microphone straight to the radio's USB
  transmit audio while holding PTT (`MIC - RADIO (PTT ON)` / `Stop voice`).
- **Manual PTT** with an `ARM TX` safety gate. `HALT` stops playback, voice
  routing, recording and PTT, but deliberately leaves the monitor running.

## Layout

```
FtxDigitalConsole/
  Assets/             application icon (ICO + PNG source)
  Audio/              audio engine, waterfall FFT engine
  Controls/           dynamic VFO control
  Models/             recording entries
  Radio/              CAT serial control and PTT
  Themes/             dark instrument UI theme
  ViewModels/         MVVM layer
```

## Radio setup used here

- Frequency / mode CAT: `COM4`, 38400 baud (CAT-1 / Enhanced COM port)
- PTT: `COM5`, 4800 baud (CAT-2 / Standard COM port)
- Receive audio input: `Microphone (USB Audio Device)`
- Transmit audio output: `Speakers (USB Audio Device)`

Change these in the UI if your COM port numbers differ.

## Build and run

Requires the **.NET 10 SDK** on the build machine (`global.json` pins SDK 10.0.404
with feature-band roll-forward).

```powershell
dotnet build FtxDigitalConsole.csproj
dotnet run --project FtxDigitalConsole.csproj
```

The executable is written to `bin\Debug\net10.0-windows\FtxDigitalConsole.exe`.

### Standalone build for another PC

Publish a self-contained, single-file Windows x64 executable:

```powershell
dotnet publish FtxDigitalConsole.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o publish\standalone
```

Copy `publish\standalone\FtxDigitalConsole.exe` to any Windows x64 PC and run it.
No .NET runtime installation is required there. The `publish/` output is
gitignored and is not part of the repository.
