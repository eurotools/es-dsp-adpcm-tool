[![License](https://img.shields.io/github/license/eurotools/es_dsp_adpcm_tool)](https://www.gnu.org/licenses/gpl-3.0.html)
[![Issues](https://img.shields.io/github/issues/eurotools/es_dsp_adpcm_tool)](https://github.com/eurotools/es_dsp_adpcm_tool/issues)
[![GitHub Release](https://img.shields.io/github/v/release/eurotools/es_dsp_adpcm_tool)](https://github.com/eurotools/es_dsp_adpcm_tool/releases/latest)

# GameCube DSP ADPCM Tool

A command-line utility for encoding and decoding audio between 16-bit PCM WAV and the Nintendo GameCube/Wii DSP ADPCM format.

## Features

- Encode mono or stereo 16-bit PCM WAV files into DSP ADPCM.
- Decode DSP ADPCM files back into 16-bit PCM WAV.
- Support for sample-accurate loop points.
- Standard 96-byte DSP headers with big-endian values.
- Correct handling of partial final ADPCM frames.

## Supported input

WAV files used for encoding must contain uncompressed 16-bit PCM audio with one or two channels. Any valid sample rate can be used.

## Usage

### Encoding

```console
DSPADPCM.exe -E input.wav output.dsp
```

To encode a looped sound, specify the loop start and end positions in PCM samples:

```console
DSPADPCM.exe -E input.wav output.dsp -L1000-20000
```

The loop option uses the following syntax:

```text
-L<start>-<end>
```

For mono input, the requested output file contains the encoded channel.

For stereo input, the channels are stored as two standard mono DSP files:

- `output.dsp`: left channel.
- `output_R.dsp`: right channel.

### Decoding

```console
DSPADPCM.exe -D input.dsp output.wav
```

If a matching `input_R.dsp` file is present, both channels are decoded into a stereo WAV. Otherwise, the output is mono.

The decoder validates the sample rate, frame predictor and scale values, encoded data length, and matching metadata between stereo channel files.

## Exit codes

- `0`: conversion completed successfully.
- `1`: command-line, input, output, format, or conversion error.

## Download

Get the latest release here:

[![GitHub All Releases](https://img.shields.io/github/v/release/eurotools/es_dsp_adpcm_tool?style=for-the-badge)](https://github.com/eurotools/es_dsp_adpcm_tool/releases/latest)

