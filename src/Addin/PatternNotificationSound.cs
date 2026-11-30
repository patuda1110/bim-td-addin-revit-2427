using System;
using System.IO;
using System.Runtime.InteropServices;

namespace BimTd.Revit
{
    internal static class PatternNotificationSound
    {
        static readonly byte[] Tone = CreateTone();
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
        static extern bool PlaySound(byte[] sound, IntPtr module, uint flags);

        internal static bool TryPlay()
        {
            try { return PlaySound(Tone, IntPtr.Zero, 0x0004 | 0x0002 | 0x0010); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("BIM TD notification sound: " + ex.Message); return false; }
        }

        static byte[] CreateTone()
        {
            const int rate = 22050, samples = 2646;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); writer.Write(36 + samples * 2);
                writer.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
                writer.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); writer.Write(samples * 2);
                for (int i = 0; i < samples; i++)
                {
                    double t = (double)i / rate;
                    double envelope = Math.Min(1.0, i / 160.0) * Math.Pow(1.0 - (double)i / samples, 2);
                    writer.Write((short)(32767 * 0.055 * envelope * Math.Sin(2 * Math.PI * 784 * t)));
                }
                writer.Flush(); return stream.ToArray();
            }
        }
    }
}
