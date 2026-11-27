# FTX Digital Console

A modern Windows WPF console for amateur-radio audio work: a Yaesu-style
spectrum scope/waterfall, receive monitoring, WAV playback, live microphone
transmission, and direct CAT PTT. It has no dependency on any external
digital-mode engine.

Application icon: `Assets/app-icon.ico` (source PNG: `Assets/app-icon.png`).
The icon is set as both the executable icon and each window icon.

Detailed guides: [documentation index](docs/README.md) ·
[FT8 / FT4](docs/FT8-FT4.md) · [local config](docs/CONFIG.md) · [CAT control](docs/CAT.md) ·
[spectrum / waterfall](docs/SPECTRUM-WATERFALL.md) ·
[build & publish](docs/BUILD.md).

## Features

- **Yaesu-style Spectrum Scope / Waterfall** - opens in its own window from the
  **Waterfall** button. Cyan spectrum trace with a 5 kHz/10 dB graticule and a
  crisp, falling colour-mapped waterfall (frequency on X, time on Y), VFO/mode/
  status bar, aligned frequency ruler with the tuned frequency at centre, centre
  marker, and HOLD / SPAN / CENT-FIX / EXPD controls. The waterfall is a true
  row-by-row history: each 4096-point Hann-windowed FFT frame (60 frames/s with
  80 % overlap) writes exactly one 1:1 device-pixel row into a fixed-size ring
  buffer, so narrow carriers, CW bursts and noise texture stay sharp. A shared
  frequency-to-X mapping keeps the trace, grid, ruler and centre marker aligned.
  Stereo endpoints are captured and analysed with a complex FFT; the engine
  detects whether they carry true quadrature data or simply duplicated/stereo
  AF (mirror-symmetric spectra) and falls back to a one-sided analytic spectrum
  in the latter case, so signals are never mirrored. The occupied band is
  locked to the centre marker after a short acquisition so the display has no
  dead half. A full-spectrum AGC with an 85 dB window and a
  navy -> blue -> cyan -> green -> yellow -> orange -> red palette keep the
  noise floor grainy and the peaks distinct. Selectable spans (3/6/12/24 kHz),
  gain, and refresh rate: **5 / 10 / 15 / 20 / 30 / 60 fps**.
  The receive monitor is released while the scope owns the input and restored
  when the scope closes.
- **Dynamic VFO** - tactical frequency readout (`7.106.000`), band/mode/step
  badges, tuning strip, mouse wheel/drag tuning, keyboard arrows with
  hold-to-repeat acceleration, digit-group and step selectors, and band
  presets (40 m = 7.074 MHz). Tuning intents are published as events and are preview-only until
  CAT is connected; when connected they send the Yaesu `FA.........;` command.
  While CAT is connected the dial is polled in the background (every 500 ms),
  so turning the radio's VFO automatically updates the app and the open
  spectrum scope; UI tuning briefly suppresses the poller to avoid feedback.
  Sideband follows the band automatically (LSB below 10 MHz, USB above), is
  sent to the radio via the correct Yaesu mode commands `MD01;`/`MD02;`, and
  can be overridden with the LSB/USB buttons in the main window or the spectrum
  scope; manual selection turns auto mode off. The scope places USB audio to
  the right of the carrier marker and LSB audio to the left. A CAT VFO selector
  chooses `FA;` (VFO-A / main) or `FB;` (VFO-B); by default the app follows the
  main VFO only. CAT frequency replies must be exactly `FA<9 digits>;` or
  `FB<9 digits>;` so stray mode/status bytes can never be read as 120 MHz.
- **Volume / boost slider** (0-200%) for monitoring, playback and live-voice
  output; above 100% the PCM samples are amplified directly with clipping
  protection.
- **Receive monitoring** - route the radio's USB receive audio to a local PC
  playback device (`Start monitor` / `Stop monitor`). Receive-only, no PTT.
- **Native FT8 / FT4 transceiver page** - opens from the **FT8 / FT4** button as
  a separate window. A self-contained C# codec (Costas sync, soft FSK
  likelihoods, LDPC(174,91) belief propagation, CRC-14, message pack/unpack and
  GFSK waveform synthesis) runs on captured radio audio; no WSJT-X or other
  digital-mode engine is required. Its two WSJT-X-style panes (Band Activity
  and Rx Frequency) show UTC, dB, DT, Freq and Message columns, CQ/73 colour
  highlighting, receive frequency filters with Hold Rx, and bottom-anchored
  auto-scroll. Double-click a decode to reply; **Auto Seq** then follows the
  standard WSJT-X FT8/FT4 sequence (grid reply, report, R report, RR73, 73)
  using standard 77-bit messages. **ENABLE TX** starts a continuous loop (one
  15 s FT8 or 7.5 s FT4 transmit slot followed by a listening slot), keys PTT
  through CAT (ARM TX on the main window is still required), plays the GFSK
  waveform at 1500 Hz, and **HALT TX** stops immediately. While idle it repeats
  CQ automatically; when a station answers, Auto Seq advances through report,
  R report, RR73 and 73, then returns to CQ.
  Your call/grid are entered in the **Operator** fields and stored in a local
  `config.json` next to the executable (gitignored); no operator details are
  compiled into the app. Only the first four grid characters fit in a 77-bit
  message. FT8/FT4 are always USB on every band, so opening or
  starting the digital page forces USB (band-based LSB is disabled); the 40 m
  VFO preset is 7.074 MHz. This page does not change the CAT VFO frequency.
  The codec is a C# port of the MIT-licensed
  `kgoba/ft8_lib` reference, with sequencing following WSJT-X v3.0.2.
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
  Digital/            native FT8/FT4 codec, GFSK transmitter, licence notice
  Models/             recording entries
  Radio/              CAT serial control, PTT, band plan
  Themes/             dark instrument UI theme
  ViewModels/         MVVM layer
  docs/               detailed operation and build guides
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
