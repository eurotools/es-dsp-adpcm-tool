//-------------------------------------------------------------------------------------------------------------------------------
//   _____                       _____      _                     _____  _____   _____ __  __
//  / ____|                     / ____|    | |              /\   |  __ \|  __ \ / ____|  \/  |
// | |  __  __ _ _ __ ___   ___| |    _   _| |__   ___     /  \  | |  | | |__) | |    | \  / |
// | | |_ |/ _` | '_ ` _ \ / _ \ |   | | | | '_ \ / _ \   / /\ \ | |  | |  ___/| |    | |\/| |
// | |__| | (_| | | | | | |  __/ |___| |_| | |_) |  __/  / ____ \| |__| | |    | |____| |  | |
//  \_____|\__,_|_| |_| |_|\___|\_____\__,_|_.__/ \___| /_/    \_\_____/|_|     \_____|_|  |_|
//
//-------------------------------------------------------------------------------------------------------------------------------
// Command Line and DSP File Operations
//-------------------------------------------------------------------------------------------------------------------------------
using NAudio.Wave;
using System;
using System.IO;
using System.Text;

namespace DspAdpcmTool
{
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    internal static class CliProgram
    {
        private const int HeaderSize = 96;
        //-------------------------------------------------------------------------------------------------------------------------------
        //-------------------------------------------------------------------------------------------------------------------------------
        //-------------------------------------------------------------------------------------------------------------------------------
        private sealed class DspFile
        {
            internal int Samples;
            internal int Rate;
            internal uint LoopStart;
            internal uint LoopEnd;
            internal bool Looped;
            internal DspContext Context;
            internal byte[] Data;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        //-------------------------------------------------------------------------------------------------------------------------------
        //-------------------------------------------------------------------------------------------------------------------------------
        private sealed class EncodedChannelInfo
        {
            internal DspContext Context;
            internal uint NibbleCount;
            internal uint LoopStartNibble;
            internal uint PlaybackEndNibble;
            internal uint CurrentNibble;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 0 || IsHelp(args[0]))
                {
                    Usage();
                    return args.Length == 0 ? 1 : 0;
                }

                if (args.Length < 3)
                {
                    Usage();
                    return 1;
                }

                if (args[0].Equals("-E", StringComparison.OrdinalIgnoreCase))
                {
                    return Encode(args);
                }

                if (args[0].Equals("-D", StringComparison.OrdinalIgnoreCase))
                {
                    return Decode(args);
                }

                Console.Error.WriteLine("Unknown mode: " + args[0]);
                Usage();
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("DSPADPCM: " + ex.Message);
                return 1;
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static bool IsHelp(string argument)
        {
            return argument.IndexOf("help", StringComparison.OrdinalIgnoreCase) >= 0
                || argument.IndexOf('?') >= 0;
        }
        //-------------------------------------------------------------------------------------------------------------------------------
        private static void Usage()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  DSPADPCM -E <input.wav> <output.dsp> [-L<start>-<end>]");
            Console.WriteLine("  DSPADPCM -D <input.dsp> <output.wav>");
        }
        //-------------------------------------------------------------------------------------------------------------------------------
        private static int Encode(string[] args)
        {
            string input = args[1];
            string output = Path.ChangeExtension(args[2], ".dsp");
            uint loopStart = 0;
            uint loopEnd = 0;
            bool looped = false;

            for (int i = 3; i < args.Length; i++)
            {
                if (!args[i].StartsWith("-L", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string[] loopPoints = args[i].Substring(2).Split('-');
                bool validLoop = loopPoints.Length == 2
                    && uint.TryParse(loopPoints[0], out loopStart)
                    && uint.TryParse(loopPoints[1], out loopEnd);

                if (!validLoop)
                {
                    throw new ArgumentException("Invalid loop; expected -L<start>-<end>.");
                }

                looped = true;
            }

            using (WaveFileReader reader = new WaveFileReader(input))
            {
                ValidateInputFormat(reader.WaveFormat);

                int channels = reader.WaveFormat.Channels;
                byte[] rawPcm = ReadAllBytes(reader);
                short[][] pcmChannels = DeinterleavePcm(rawPcm, channels);
                int sampleFrames = pcmChannels[0].Length;

                ValidateLoop(looped, loopStart, loopEnd, sampleFrames);

                EncodedChannelInfo leftChannel = WriteChannel(
                    output,
                    pcmChannels[0],
                    reader.WaveFormat.SampleRate,
                    looped,
                    loopStart,
                    loopEnd);

                if (channels == 2)
                {
                    string rightOutput = Path.Combine(
                        Path.GetDirectoryName(output) ?? "",
                        Path.GetFileNameWithoutExtension(output) + "_R.dsp");
                    WriteChannel(
                        rightOutput,
                        pcmChannels[1],
                        reader.WaveFormat.SampleRate,
                        looped,
                        loopStart,
                        loopEnd);
                }

                WriteReport(
                    input,
                    sampleFrames,
                    reader.WaveFormat.SampleRate,
                    looped,
                    leftChannel);
                Console.WriteLine(channels == 1 ? "Encoded mono DSP." : "Encoded stereo as left output plus _R.dsp.");
            }
            return 0;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void ValidateInputFormat(WaveFormat format)
        {
            if (format.Encoding != WaveFormatEncoding.Pcm || format.BitsPerSample != 16)
            {
                throw new InvalidDataException("Input must be 16-bit PCM WAV.");
            }

            if (format.Channels < 1 || format.Channels > 2)
            {
                throw new InvalidDataException("Only mono and stereo WAV files are supported.");
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static byte[] ReadAllBytes(WaveFileReader reader)
        {
            byte[] data = new byte[checked((int)reader.Length)];
            int totalRead = 0;

            while (totalRead < data.Length)
            {
                int bytesRead = reader.Read(data, totalRead, data.Length - totalRead);
                if (bytesRead == 0)
                {
                    break;
                }

                totalRead += bytesRead;
            }

            if (totalRead == data.Length)
            {
                return data;
            }

            byte[] truncated = new byte[totalRead];
            Array.Copy(data, truncated, totalRead);
            return truncated;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static short[][] DeinterleavePcm(byte[] interleavedPcm, int channelCount)
        {
            const int BytesPerSample = 2;
            int sampleFrames = interleavedPcm.Length / (BytesPerSample * channelCount);
            short[][] channels = new short[channelCount][];

            for (int channel = 0; channel < channelCount; channel++)
            {
                channels[channel] = new short[sampleFrames];
            }

            for (int sampleFrame = 0; sampleFrame < sampleFrames; sampleFrame++)
            {
                for (int channel = 0; channel < channelCount; channel++)
                {
                    int byteOffset = (sampleFrame * channelCount + channel) * BytesPerSample;
                    channels[channel][sampleFrame] = BitConverter.ToInt16(interleavedPcm, byteOffset);
                }
            }

            return channels;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void ValidateLoop(bool looped, uint loopStart, uint loopEnd, int sampleFrames)
        {
            if (looped && (loopStart >= sampleFrames || loopEnd > sampleFrames || loopEnd <= loopStart))
            {
                throw new ArgumentOutOfRangeException(
                    "loop",
                    "Loop points must satisfy 0 <= start < end <= sample count.");
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static EncodedChannelInfo WriteChannel(
            string path,
            short[] pcm,
            int rate,
            bool looped,
            uint loopStart,
            uint loopEnd)
        {
            DspContext context;
            byte[] data = DspAdpcmCodec.Encode(pcm, out context);

            if (looped)
            {
                DspAdpcmCodec.SetLoopContext(data, (int)loopStart, context);
            }

            uint nibbleCount = (uint)DspAdpcmCodec.SampleCountToNibbleCount(pcm.Length);
            uint endNibble = nibbleCount == 0 ? 0 : nibbleCount - 1;
            uint playbackEndNibble = looped ? (uint)DspAdpcmCodec.SampleToNibble((int)loopEnd) : endNibble;
            uint playbackStartNibble = (uint)DspAdpcmCodec.SampleToNibble(looped ? (int)loopStart : 0);

            using (BinaryWriter writer = new BinaryWriter(File.Create(path)))
            {
                WriteUInt32BigEndian(writer, (uint)pcm.Length);
                WriteUInt32BigEndian(writer, nibbleCount);
                WriteUInt32BigEndian(writer, (uint)rate);
                WriteUInt16BigEndian(writer, looped ? (ushort)1 : (ushort)0);
                WriteUInt16BigEndian(writer, 0);
                WriteUInt32BigEndian(writer, playbackStartNibble);
                WriteUInt32BigEndian(writer, playbackEndNibble);
                WriteUInt32BigEndian(writer, 2);

                foreach (short coefficient in context.Coefficients)
                {
                    WriteInt16BigEndian(writer, coefficient);
                }

                WriteUInt16BigEndian(writer, context.Gain);
                WriteUInt16BigEndian(writer, context.PredictorScale);
                WriteInt16BigEndian(writer, context.History1);
                WriteInt16BigEndian(writer, context.History2);
                WriteUInt16BigEndian(writer, context.LoopPredictorScale);
                WriteInt16BigEndian(writer, context.LoopHistory1);
                WriteInt16BigEndian(writer, context.LoopHistory2);

                for (int i = 0; i < 11; i++)
                {
                    WriteUInt16BigEndian(writer, 0);
                }

                writer.Write(data);
            }

            return new EncodedChannelInfo
            {
                Context = context,
                NibbleCount = nibbleCount,
                LoopStartNibble = playbackStartNibble,
                PlaybackEndNibble = playbackEndNibble,
                CurrentNibble = 2
            };
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void WriteReport(
            string input,
            int sampleCount,
            int sampleRate,
            bool looped,
            EncodedChannelInfo channel)
        {
            string path = Path.GetFileNameWithoutExtension(input) + ".txt";
            Encoding encoding = new UTF8Encoding(false);

            using (StreamWriter writer = new StreamWriter(path, false, encoding))
            {
                writer.NewLine = "\r\n";
                writer.WriteLine();
                writer.WriteLine("Header size: 96 bytes");
                writer.WriteLine();
                writer.WriteLine("Sample     : '{0}'", input);
                writer.WriteLine("Length     : {0} samples", sampleCount);
                writer.WriteLine("Num nibbles: {0} ADPCM nibbles", channel.NibbleCount);
                writer.WriteLine("Sample Rate: {0} Hz", sampleRate);
                writer.WriteLine("Loop Flag  : {0}", looped ? "LOOPED" : "NOT LOOPED");
                writer.WriteLine();
                writer.WriteLine(
                    "Start Addr : 0x{0:X8} + ARAM_offset (ADPCM nibble mode)",
                    channel.LoopStartNibble);
                writer.WriteLine(
                    "End Addr   : 0x{0:X8} + ARAM_offset (ADPCM nibble mode)",
                    channel.PlaybackEndNibble);
                writer.WriteLine(
                    "Curr Addr  : 0x{0:X8} + ARAM_offset (ADPCM nibble mode)",
                    channel.CurrentNibble);
                writer.WriteLine();

                for (int predictor = 0; predictor < 8; predictor++)
                {
                    short coefficient1 = channel.Context.Coefficients[predictor * 2];
                    short coefficient2 = channel.Context.Coefficients[predictor * 2 + 1];
                    writer.WriteLine(
                        "a1[{0}]: 0x{1:X4} a2[{0}]: 0x{2:X4} ",
                        predictor,
                        coefficient1,
                        coefficient2);
                }

                writer.WriteLine();
                writer.WriteLine("Gain      : 0x{0:X4}", channel.Context.Gain);
                writer.WriteLine("Pred/Scale: 0x{0:X4}", channel.Context.PredictorScale);
                writer.WriteLine("y[n-1]    : 0x{0:X4}", channel.Context.History1);
                writer.WriteLine("y[n-2]    : 0x{0:X4}", channel.Context.History2);
                writer.WriteLine();
                writer.WriteLine("Loop Pred/Scale: 0x{0:X4}", channel.Context.LoopPredictorScale);
                writer.WriteLine("Loop y[n-1]    : 0x{0:X4}", channel.Context.LoopHistory1);
                writer.WriteLine("Loop y[n-2]    : 0x{0:X4}", channel.Context.LoopHistory2);
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static int Decode(string[] args)
        {
            DspFile leftChannel = ReadDsp(args[1]);
            string rightPath = Path.Combine(
                Path.GetDirectoryName(args[1]) ?? "",
                Path.GetFileNameWithoutExtension(args[1]) + "_R.dsp");
            DspFile rightChannel = File.Exists(rightPath) ? ReadDsp(rightPath) : null;

            if (rightChannel != null
                && (rightChannel.Samples != leftChannel.Samples
                    || rightChannel.Rate != leftChannel.Rate
                    || rightChannel.Looped != leftChannel.Looped
                    || rightChannel.LoopStart != leftChannel.LoopStart
                    || rightChannel.LoopEnd != leftChannel.LoopEnd))
            {
                throw new InvalidDataException("Stereo DSP channels do not match.");
            }

            short[] leftPcm = DecodeChannel(leftChannel);
            short[] rightPcm = rightChannel == null ? null : DecodeChannel(rightChannel);
            int channelCount = rightPcm == null ? 1 : 2;
            byte[] interleavedPcm = InterleavePcm(leftPcm, rightPcm);

            WaveFormat outputFormat = new WaveFormat(leftChannel.Rate, 16, channelCount);
            using (WaveFileWriter writer = new WaveFileWriter(args[2], outputFormat))
            {
                writer.Write(interleavedPcm, 0, interleavedPcm.Length);
            }

            Console.WriteLine(channelCount == 1 ? "Decoded mono WAV." : "Decoded stereo WAV.");
            return 0;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static byte[] InterleavePcm(short[] left, short[] right)
        {
            int channelCount = right == null ? 1 : 2;
            byte[] output = new byte[left.Length * channelCount * 2];

            for (int sample = 0; sample < left.Length; sample++)
            {
                WriteInt16LittleEndian(output, (sample * channelCount) * 2, left[sample]);

                if (right != null)
                {
                    WriteInt16LittleEndian(output, (sample * channelCount + 1) * 2, right[sample]);
                }
            }

            return output;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static DspFile ReadDsp(string path)
        {
            using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.BaseStream.Length < HeaderSize)
                {
                    throw new InvalidDataException("DSP file is too short.");
                }

                DspFile file = new DspFile
                {
                    Samples = checked((int)ReadUInt32BigEndian(reader))
                };

                ReadUInt32BigEndian(reader); // ADPCM nibble count
                file.Rate = checked((int)ReadUInt32BigEndian(reader));
                file.Looped = ReadUInt16BigEndian(reader) != 0;
                ReadUInt16BigEndian(reader); // Format: always zero for DSP ADPCM
                file.LoopStart = ReadUInt32BigEndian(reader);
                file.LoopEnd = ReadUInt32BigEndian(reader);
                ReadUInt32BigEndian(reader); // Current playback address

                file.Context = new DspContext { Coefficients = new short[16] };
                for (int i = 0; i < file.Context.Coefficients.Length; i++)
                {
                    file.Context.Coefficients[i] = (short)ReadUInt16BigEndian(reader);
                }

                file.Context.Gain = ReadUInt16BigEndian(reader);
                file.Context.PredictorScale = ReadUInt16BigEndian(reader);
                file.Context.History1 = (short)ReadUInt16BigEndian(reader);
                file.Context.History2 = (short)ReadUInt16BigEndian(reader);
                file.Context.LoopPredictorScale = ReadUInt16BigEndian(reader);
                file.Context.LoopHistory1 = (short)ReadUInt16BigEndian(reader);
                file.Context.LoopHistory2 = (short)ReadUInt16BigEndian(reader);

                reader.BaseStream.Position = HeaderSize;
                file.Data = reader.ReadBytes((int)(reader.BaseStream.Length - HeaderSize));

                if (file.Rate <= 0 || file.Rate > 384000)
                {
                    throw new InvalidDataException("DSP file has an invalid sample rate.");
                }

                int requiredBytes = DspAdpcmCodec.SampleCountToByteCount(file.Samples);
                if (file.Data.Length < requiredBytes)
                {
                    throw new InvalidDataException("DSP file is truncated.");
                }

                return file;
            }
        }
        //-------------------------------------------------------------------------------------------------------------------------------
        private static short[] DecodeChannel(DspFile f)
        {
            short[] pcm = new short[f.Samples];
            int outputPosition = 0;
            int frameOffset = 0;
            int history1 = f.Context.History1;
            int history2 = f.Context.History2;

            while (outputPosition < pcm.Length)
            {
                byte predictorScale = f.Data[frameOffset++];
                int predictor = predictorScale >> 4;
                int scalePower = predictorScale & 0x0F;

                if (predictor > 7 || scalePower > 12)
                {
                    throw new InvalidDataException("DSP frame has an invalid predictor or scale value.");
                }
                int coefficient1 = f.Context.Coefficients[predictor * 2];
                int coefficient2 = f.Context.Coefficients[predictor * 2 + 1];
                int samplesInFrame = Math.Min(DspAdpcmCodec.SamplesPerFrame, pcm.Length - outputPosition);

                for (int sampleInFrame = 0; sampleInFrame < samplesInFrame; sampleInFrame++)
                {
                    int packedNibbles = f.Data[frameOffset + sampleInFrame / 2];
                    int nibble = (sampleInFrame & 1) == 0
                        ? packedNibbles >> 4
                        : packedNibbles & 0x0F;

                    if (nibble >= 8)
                    {
                        nibble -= 16;
                    }

                    int decoded = (((nibble << scalePower) << 11)
                        + 1024
                        + coefficient1 * history1
                        + coefficient2 * history2) >> 11;
                    decoded = Math.Max(short.MinValue, Math.Min(short.MaxValue, decoded));

                    pcm[outputPosition++] = (short)decoded;
                    history2 = history1;
                    history1 = decoded;
                }

                frameOffset += 7;
            }

            return pcm;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void WriteInt16LittleEndian(byte[] destination, int offset, short value)
        {
            destination[offset] = (byte)value;
            destination[offset + 1] = (byte)(value >> 8);
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void WriteUInt16BigEndian(BinaryWriter writer, ushort value)
        {
            writer.Write((byte)(value >> 8));
            writer.Write((byte)value);
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void WriteInt16BigEndian(BinaryWriter writer, short value)
        {
            WriteUInt16BigEndian(writer, unchecked((ushort)value));
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void WriteUInt32BigEndian(BinaryWriter writer, uint value)
        {
            writer.Write((byte)(value >> 24));
            writer.Write((byte)(value >> 16));
            writer.Write((byte)(value >> 8));
            writer.Write((byte)value);
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static ushort ReadUInt16BigEndian(BinaryReader reader)
        {
            return (ushort)((reader.ReadByte() << 8) | reader.ReadByte());
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static uint ReadUInt32BigEndian(BinaryReader reader)
        {
            return ((uint)reader.ReadByte() << 24)
                | ((uint)reader.ReadByte() << 16)
                | ((uint)reader.ReadByte() << 8)
                | reader.ReadByte();
        }
    }
}
