# Spectrum scope and waterfall

Opened with the **Waterfall** button. The upper polyline and the lower waterfall
share one frequency-to-X mapping, so the trace, graticule, ruler and centre
marker stay aligned.

## FFT source

- 4096-point Hann-windowed FFT, 80 % overlap, 60 frames/s published by
  `Audio/WaterfallEngine.cs`.
- Stereo endpoints are examined before being treated as I/Q:
  - correlated channels → duplicated/stereo AF → one-sided analytic spectrum;
  - mirror-symmetric spectrum → stereo AF → one-sided analytic spectrum;
  - otherwise → true complex I/Q spectrum (signed frequencies).
- This removes the artificial left/right mirror that a real mono FFT would
  otherwise produce. For audio-derived spectra the occupied band is centred on
  the marker after acquisition and then locked, so history is not sheared.

## Rendering

- The bitmap is recreated at the exact device-pixel size of its host grid, with
  `Stretch=None` and nearest-neighbour sampling. One FFT frame becomes one
  crisp row; history is a fixed-size circular buffer (no per-frame allocation).
- Rendering is driven by `CompositionTarget.Rendering` and paced by an
  accumulator, so 30/60 fps settings are met without duplicate rows.
- Column values are the peak of all FFT bins covered by the column, keeping
  narrow CW/digital carriers visible.
- AGC uses the whole spectrum (5th-percentile noise floor) with an 85 dB window,
  6 dB offset and γ 1.25. The palette runs navy → blue → cyan → green → yellow →
  orange → red, so only strong peaks become warm colours.
- Controls: HOLD, SPAN (3/6/12/24 kHz), CENT/FIX, EXPD/SET, gain and refresh
  rate (5–60 fps). Live LSB/USB and dial changes from CAT are reflected in the
  header and ruler.
