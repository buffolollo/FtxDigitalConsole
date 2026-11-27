# FT8 / FT4 transceiver page

Opened with the **FT8 / FT4** button in the main window. It is a separate window
so the existing main layout and the spectrum scope are unaffected. Only one of
the two windows may be open at a time because both need the radio's audio input.

## Audio and decoding

- Input: the selected mono capture device, 48 kHz / 16-bit. The engine decimates
  to 12 kHz and decodes one complete 15 s (FT8) or 7.5 s (FT4) slot at a time.
- The codec is native C# (a C# port of the MIT-licensed `kgoba/ft8_lib`):
  Costas synchronisation, soft 8/4-FSK likelihoods, LDPC(174,91) belief
  propagation, CRC-14, standard 77-bit message packing/unpacking and GFSK
  synthesis. No WSJT-X installation or other external engine is required.
- Both panes show `UTC`, `dB` (SNR), `DT` (time offset), `Freq` (audio offset in
  Hz) and `Message`. Decodes are appended at the bottom with auto-scroll.
- Messages containing my call are highlighted in green; CQ rows are gold and
  73 rows are green. The Rx Frequency pane can be filtered with the frequency
  buttons (±750 Hz) and held with **Hold Rx**.
- The log shows one line per decoded slot:
  `Slot N: M decode(s), input -32.0 dBFS, peak 1020 Hz`. A peak near 1000–1500 Hz
  with a healthy input level confirms FT8 tones are reaching the app.

## Transmission

- **ENABLE TX** starts a loop aligned to UTC slot boundaries: transmit in one
  slot, listen in the next. With FT8 this is a 15 s transmit followed by a 15 s
  listen; with FT4 it is 7.5 s + 7.5 s. The listening slot is required to hear
  answers.
- While idle the loop repeats `CQ <MYCALL> <GRID4>`. When a station answers,
  Auto Seq selects the next message from the QSO state; **HALT TX** stops
  playback and releases PTT immediately.
- PTT is asserted through the same CAT-2 port as the main console and still
  requires **ARM TX** on the main window.
- Audio is generated at 1500 Hz with GFSK (BT 2.0 for FT8, BT 1.0 for FT4) and
  padded with silence to the full slot.

## Auto Seq (WSJT-X v3.0.2 order)

| State | Received | Transmitted next |
|---|---|---|
| CALLING | grid or report answer | `DX MYCALL REPORT` (Tx2) |
| REPLIED | plain report | `DX MYCALL R<report>` (Tx3) |
| REPORT / ROGER_REPORT | R report | `DX MYCALL RR73` (Tx4) |
| ROGERS | RR73 / 73 | `DX MYCALL 73` (Tx5) |
| SIGNOFF | 73 / RR73 | QSO complete, return to CQ |

Double-clicking a decode (or **Reply to selected**) sets the DX call/grid,
generates the standard messages and sends the grid reply (Tx1).

## Limitations

- Your callsign and grid are entered in the **Operator** fields on the main
  window and saved to a local `config.json` next to the executable. Nothing is
  hardcoded. Only the first four grid characters fit in a 77-bit message.
- FT8/FT4 are always USB on every band. Opening or starting the page forces USB
  and disables band-based LSB selection. The page never changes the CAT VFO
  frequency.
- Hashed callsigns need a hash lookup to resolve; otherwise they display as
  `<...>`. Contest/DXpedition/telemetry message types are not encoded.
- Decode performance depends on the capture device. The radio's USB audio
  device (the one carrying receiver audio) is required; a regular PC microphone
  generally will not decode FT8.
