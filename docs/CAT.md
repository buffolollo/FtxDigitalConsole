# CAT control

`Radio/CatController.cs` owns two serial ports:

- **Frequency/mode port** (CAT-1 / Enhanced): 38400 baud by default.
- **PTT port** (CAT-2 / Standard): 4800 baud, `TX1;` / `TX0;`, verified with
  `TX;`.

## Frequency

- `FA<9 digits>;` sets VFO-A (main), `FB<9 digits>;` sets VFO-B. `FA;` / `FB;`
  read them back.
- The main window polls the selected VFO every 500 ms while CAT is connected, so
  turning the radio's dial updates the app and the open spectrum/FT8 window.
- Replies must be exactly `FA<9 digits>;` or `FB<9 digits>;`. This prevents stray
  mode/status bytes from being interpreted as a bogus frequency.
- UI tuning briefly suppresses polling so the radio and app do not fight.

## Mode

- Read: `MD0;` → `MD01;` LSB, `MD02;` USB, `MD03;` CW, `MD04;` FM, `MD05;` AM.
- Set: `MD01;` LSB, `MD02;` USB.
- Standard FT8/FT4 messages are sent via `FT02;`.

## Sideband convention

- Normal voice operation: LSB below 10 MHz (160/80/40/30 m), USB on 20 m and
  higher. The LSB/USB buttons in the main window and scope override this.
- The FT8/FT4 page always forces USB, including on 40 m, because FT8 is USB on
  every band.
- The spectrum scope places USB audio to the right of the carrier marker and
  LSB audio to the left, so the centre marker always represents the tuned
  frequency.

## PTT safety

Manual, recorded-audio, live-voice and FT8/FT4 transmission all use the same
`ARM TX` gate. `HALT` on the main window stops playback/routing/recording and
drops PTT; `HALT TX` in the FT8 page stops only the digital transmitter.
