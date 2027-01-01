using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpectatePlus
{
    // Your default microphone, for recordings. Windows' own recording calls are used, so it does not
    // take the microphone away from anything in the game that is also listening.
    internal class Mic : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort Align, Bits, Extra; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr device, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr device);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr device);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr device);

        private static readonly int Size = Marshal.SizeOf(typeof(Header));
        private static readonly int FlagsAt = (int)Marshal.OffsetOf(typeof(Header), "Flags");
        private static readonly int RecordedAt = (int)Marshal.OffsetOf(typeof(Header), "Recorded");

        private readonly IntPtr[] _headers = new IntPtr[20];
        private readonly Queue<short> _heard = new Queue<short>();
        private readonly int _most;
        private IntPtr _device;

        public Mic(int rate)
        {
            _most = rate / 5;
            var format = new Format { Tag = 1, Channels = 1, Rate = (uint)rate, BytesPerSecond = (uint)rate * 2, Align = 2, Bits = 16 };
            int result = waveInOpen(out _device, 0xFFFFFFFF, ref format, IntPtr.Zero, IntPtr.Zero, 0);
            if (result != 0) throw new InvalidOperationException("Windows would not open the microphone (" + result + ")");
            int bytes = rate / 100 * 2;
            for (int i = 0; i < _headers.Length; i++)
            {
                var header = new Header { Data = Marshal.AllocHGlobal(bytes), Length = (uint)bytes };
                _headers[i] = Marshal.AllocHGlobal(Size);
                Marshal.StructureToPtr(header, _headers[i], false);
                waveInPrepareHeader(_device, _headers[i], Size);
                waveInAddBuffer(_device, _headers[i], Size);
            }
            waveInStart(_device);
        }

        // adds what has been said to 16-bit stereo sound
        public void Mix(byte[] stereo)
        {
            lock (_heard)
            {
                if (_device == IntPtr.Zero) return;
                Collect();
                while (_heard.Count > _most) _heard.Dequeue();
                for (int at = 0; at + 3 < stereo.Length && _heard.Count > 0; at += 4)
                {
                    int said = _heard.Dequeue();
                    Add(stereo, at, said);
                    Add(stereo, at + 2, said);
                }
            }
        }

        private static void Add(byte[] data, int at, int said)
        {
            int v = Math.Max(-32768, Math.Min(32767, (short)(data[at] | data[at + 1] << 8) + said));
            data[at] = (byte)v;
            data[at + 1] = (byte)(v >> 8);
        }

        // Windows fills the buffers in turn; the full ones are read in the order they were handed over
        private int _next;

        private void Collect()
        {
            for (int i = 0; i < _headers.Length; i++)
            {
                IntPtr header = _headers[_next];
                if ((Marshal.ReadInt32(header, FlagsAt) & 1) == 0) return;
                IntPtr data = Marshal.ReadIntPtr(header);
                int bytes = Marshal.ReadInt32(header, RecordedAt);
                for (int b = 0; b + 1 < bytes; b += 2) _heard.Enqueue(Marshal.ReadInt16(data, b));
                waveInAddBuffer(_device, header, Size);
                _next = (_next + 1) % _headers.Length;
            }
        }

        public void Dispose()
        {
            lock (_heard)
            {
                if (_device == IntPtr.Zero) return;
                waveInReset(_device);
                foreach (var header in _headers)
                {
                    if (header == IntPtr.Zero) continue;
                    waveInUnprepareHeader(_device, header, Size);
                    Marshal.FreeHGlobal(Marshal.ReadIntPtr(header));
                    Marshal.FreeHGlobal(header);
                }
                waveInClose(_device);
                _device = IntPtr.Zero;
            }
        }
    }
}
