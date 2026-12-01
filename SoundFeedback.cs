using System;
using System.IO;
using System.Media;
using System.Text;
using System.Threading;

namespace GeminiVoiceType
{
    public static class SoundFeedback
    {
        private static readonly byte[] StartWav = BuildTwoToneWav(660, 880, 55, 65, 0.16);
        private static readonly byte[] StopWav = BuildTwoToneWav(780, 540, 55, 65, 0.15);
        private static readonly byte[] ErrorWav = BuildTwoToneWav(310, 240, 80, 90, 0.18);

        public static void PlayStart()
        {
            PlayAsync(StartWav);
        }

        public static void PlayStop()
        {
            PlayAsync(StopWav);
        }

        public static void PlayError()
        {
            PlayAsync(ErrorWav);
        }

        private static void PlayAsync(byte[] wavData)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(wavData))
                    using (SoundPlayer player = new SoundPlayer(ms))
                    {
                        player.PlaySync();
                    }
                }
                catch
                {
                    // Ignore audio output errors
                }
            });
        }

        private static byte[] BuildTwoToneWav(double freq1, double freq2, int ms1, int ms2, double volume)
        {
            const int sampleRate = 22050;
            int samples1 = (sampleRate * ms1) / 1000;
            int samples2 = (sampleRate * ms2) / 1000;
            int totalSamples = samples1 + samples2;
            int dataBytes = totalSamples * 2;

            using (MemoryStream ms = new MemoryStream(44 + dataBytes))
            using (BinaryWriter writer = new BinaryWriter(ms, Encoding.ASCII))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataBytes);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1); // PCM
                writer.Write((short)1); // Mono
                writer.Write(sampleRate);
                writer.Write(sampleRate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataBytes);

                WriteTone(writer, freq1, samples1, sampleRate, volume);
                WriteTone(writer, freq2, samples2, sampleRate, volume);

                return ms.ToArray();
            }
        }

        private static void WriteTone(BinaryWriter writer, double freq, int samples, int sampleRate, double volume)
        {
            int fadeSamples = Math.Min(samples / 4, 220);
            for (int i = 0; i < samples; i++)
            {
                double env = 1.0;
                if (i < fadeSamples)
                {
                    env = (double)i / fadeSamples;
                }
                else if (i > samples - fadeSamples)
                {
                    env = (double)(samples - i) / fadeSamples;
                }

                double sample = Math.Sin(2.0 * Math.PI * freq * i / sampleRate) * volume * env;
                short pcm = (short)(sample * 32767.0);
                writer.Write(pcm);
            }
        }
    }
}
