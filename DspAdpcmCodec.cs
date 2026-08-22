//-------------------------------------------------------------------------------------------------------------------------------
//   _____                       _____      _                     _____  _____   _____ __  __
//  / ____|                     / ____|    | |              /\   |  __ \|  __ \ / ____|  \/  |
// | |  __  __ _ _ __ ___   ___| |    _   _| |__   ___     /  \  | |  | | |__) | |    | \  / |
// | | |_ |/ _` | '_ ` _ \ / _ \ |   | | | | '_ \ / _ \   / /\ \ | |  | |  ___/| |    | |\/| |
// | |__| | (_| | | | | | |  __/ |___| |_| | |_) |  __/  / ____ \| |__| | |    | |____| |  | |
//  \_____|\__,_|_| |_| |_|\___|\_____\__,_|_.__/ \___| /_/    \_\_____/|_|     \_____|_|  |_|
//
//-------------------------------------------------------------------------------------------------------------------------------
// GameCube DSP ADPCM Codec
//-------------------------------------------------------------------------------------------------------------------------------
using System;

namespace DspAdpcmTool
{
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    internal sealed class DspContext
    {
        internal short[] Coefficients;
        internal ushort Gain;
        internal ushort PredictorScale;
        internal ushort LoopPredictorScale;

        internal short History1;
        internal short History2;
        internal short LoopHistory1;
        internal short LoopHistory2;
    }

    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    internal static class DspAdpcmCodec
    {
        internal const int SamplesPerFrame = 14;

        private const int BytesPerFrame = 8;
        private const int NibblesPerFrame = 16;
        private const int HeaderNibblesPerFrame = 2;

        //-------------------------------------------------------------------------------------------------------------------------------
        internal static int SampleToNibble(int sample)
        {
            int completeFrames = sample / SamplesPerFrame;
            int sampleInFrame = sample % SamplesPerFrame;

            return completeFrames * NibblesPerFrame + sampleInFrame + HeaderNibblesPerFrame;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        internal static int SampleCountToNibbleCount(int sampleCount)
        {
            int completeFrames = sampleCount / SamplesPerFrame;
            int remainingSamples = sampleCount % SamplesPerFrame;
            int remainingNibbles = remainingSamples == 0
                ? 0
                : remainingSamples + HeaderNibblesPerFrame;

            return completeFrames * NibblesPerFrame + remainingNibbles;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        internal static int SampleCountToByteCount(int sampleCount)
        {
            int nibbleCount = SampleCountToNibbleCount(sampleCount);
            return (nibbleCount + 1) / 2;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        internal static byte[] Encode(short[] pcm, out DspContext context)
        {
            short[] coefs = DspAdpcmCoefficients.Calculate(pcm);
            byte[] output = new byte[SampleCountToByteCount(pcm.Length)];
            short[] frame = new short[16];
            byte[] encodedFrame = new byte[BytesPerFrame];
            int history2 = 0;
            int history1 = 0;
            int outputOffset = 0;

            for (int sourceOffset = 0; sourceOffset < pcm.Length; sourceOffset += SamplesPerFrame)
            {
                int samplesInFrame = Math.Min(SamplesPerFrame, pcm.Length - sourceOffset);

                frame[0] = (short)history2;
                frame[1] = (short)history1;
                Array.Copy(pcm, sourceOffset, frame, 2, samplesInFrame);
                Array.Clear(frame, 2 + samplesInFrame, SamplesPerFrame - samplesInFrame);

                // The reference encoder always analyzes all 14 positions in the
                // final frame after zero-padding, while only writing the bytes
                // that contain real samples.
                EncodeFrame(frame, SamplesPerFrame, encodedFrame, coefs);

                int encodedBytes = SampleCountToByteCount(samplesInFrame);
                Array.Copy(encodedFrame, 0, output, outputOffset, encodedBytes);
                outputOffset += encodedBytes;

                history2 = frame[14];
                history1 = frame[15];
            }

            context = new DspContext
            {
                Coefficients = coefs,
                PredictorScale = output.Length == 0 ? (ushort)0 : output[0]
            };
            return output;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void EncodeFrame(short[] pcm, int count, byte[] output, short[] coefs)
        {
            const int PredictorCount = 8;

            int bestPredictor = 0;
            double bestError = double.MaxValue;
            int[][] decodedSamples = new int[PredictorCount][];
            int[][] encodedNibbles = new int[PredictorCount][];
            int[] scalePowers = new int[PredictorCount];

            for (int predictor = 0; predictor < PredictorCount; predictor++)
            {
                decodedSamples[predictor] = new int[16];
                encodedNibbles[predictor] = new int[SamplesPerFrame];

                double error;
                EncodePredictor(
                    pcm,
                    count,
                    coefs[predictor * 2],
                    coefs[predictor * 2 + 1],
                    decodedSamples[predictor],
                    encodedNibbles[predictor],
                    out scalePowers[predictor],
                    out error);

                if (error < bestError)
                {
                    bestError = error;
                    bestPredictor = predictor;
                }
            }

            for (int sample = 0; sample < count; sample++)
            {
                pcm[sample + 2] = (short)decodedSamples[bestPredictor][sample + 2];
            }

            output[0] = (byte)((bestPredictor << 4) | scalePowers[bestPredictor]);

            for (int sample = count; sample < SamplesPerFrame; sample++)
            {
                encodedNibbles[bestPredictor][sample] = 0;
            }

            for (int pair = 0; pair < 7; pair++)
            {
                int highNibble = encodedNibbles[bestPredictor][pair * 2] & 0x0F;
                int lowNibble = encodedNibbles[bestPredictor][pair * 2 + 1] & 0x0F;
                output[pair + 1] = (byte)((highNibble << 4) | lowNibble);
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void EncodePredictor(short[] input, int count, short c0, short c1, int[] pcm, int[] adpcm, out int scalePower, out double totalError)
        {
            pcm[0] = input[0];
            pcm[1] = input[1];

            int maxDistance = 0;
            int maxOverflow;

            for (int sample = 0; sample < count; sample++)
            {
                int predictedSample = (input[sample] * c1 + input[sample + 1] * c0) / 2048;
                int distance = Clamp16(input[sample + 2] - predictedSample);

                if (Math.Abs(distance) > Math.Abs(maxDistance))
                {
                    maxDistance = distance;
                }
            }

            scalePower = 0;
            while (scalePower <= 12 && (maxDistance > 7 || maxDistance < -8))
            {
                maxDistance /= 2;
                scalePower++;
            }

            scalePower = scalePower <= 1 ? -1 : scalePower - 2;

            do
            {
                scalePower++;
                int scale = (1 << scalePower) * 2048;
                totalError = 0;
                maxOverflow = 0;

                for (int sample = 0; sample < count; sample++)
                {
                    int predicted = pcm[sample] * c1 + pcm[sample + 1] * c0;

                    // Preserve the encoder's intentional intermediate integer
                    // truncation before the scale division.
                    int distance = ((input[sample + 2] << 11) - predicted) / 2048;
                    double scaledDistance = (double)distance / (1 << scalePower);
                    int unboundedNibble = distance > 0
                        ? (int)(scaledDistance + 0.4999999f)
                        : (int)(scaledDistance - 0.4999999f);
                    int nibble = Math.Max(-8, Math.Min(7, unboundedNibble));

                    if (nibble != unboundedNibble)
                    {
                        int overflow = Math.Abs(unboundedNibble - nibble);
                        maxOverflow = Math.Max(maxOverflow, overflow);
                    }

                    adpcm[sample] = nibble;
                    pcm[sample + 2] = Clamp16((predicted + nibble * scale + 1024) >> 11);

                    double error = input[sample + 2] - pcm[sample + 2];
                    totalError += error * error;
                }

                for (int overflow = maxOverflow + 8; overflow > 256; overflow >>= 1)
                {
                    if (++scalePower >= 12)
                    {
                        scalePower = 11;
                    }
                }
            } while (scalePower < 12 && maxOverflow > 1);
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static int Clamp16(int value)
        {
            return Math.Max(short.MinValue, Math.Min(short.MaxValue, value));
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        internal static void SetLoopContext(byte[] adpcm, int sample, DspContext context)
        {
            int history1 = 0;
            int history2 = 0;
            int decodedSamples = 0;
            int frameOffset = 0;

            while (decodedSamples < sample)
            {
                byte predictorScale = adpcm[frameOffset++];
                int predictor = predictorScale >> 4;
                int scalePower = predictorScale & 0x0F;
                int coefficient1 = context.Coefficients[predictor * 2];
                int coefficient2 = context.Coefficients[predictor * 2 + 1];
                int samplesInFrame = Math.Min(SamplesPerFrame, sample - decodedSamples);

                for (int sampleInFrame = 0; sampleInFrame < samplesInFrame; sampleInFrame++)
                {
                    int packedNibbles = adpcm[frameOffset + sampleInFrame / 2];
                    int nibble = (sampleInFrame & 1) == 0
                        ? packedNibbles >> 4
                        : packedNibbles & 0x0F;

                    if (nibble >= 8)
                    {
                        nibble -= 16;
                    }

                    int decoded = Clamp16(
                        (((nibble << scalePower) << 11)
                        + 1024
                        + coefficient1 * history1
                        + coefficient2 * history2) >> 11);

                    history2 = history1;
                    history1 = decoded;
                }

                frameOffset += 7;
                decodedSamples += samplesInFrame;
            }

            int nibbleAddress = SampleToNibble(sample);
            int frameByte = nibbleAddress / NibblesPerFrame * BytesPerFrame;
            context.LoopPredictorScale = frameByte < adpcm.Length ? adpcm[frameByte] : (ushort)0;
            context.LoopHistory1 = (short)history1;
            context.LoopHistory2 = (short)history2;
        }
    }
}
