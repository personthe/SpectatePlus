using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpectatePlus
{
    // One .mp4 being written. Everything to do with Windows happens on its own thread.
    internal class Video
    {
        private struct Piece { public byte[] Data; public long Time, Length; public bool Sound, Swap; }

        private readonly Queue<Piece> _queue = new Queue<Piece>();
        private readonly Queue<byte[]> _spare = new Queue<byte[]>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Thread _thread;
        private readonly string _file;
        private readonly int _w, _h, _fps;
        private readonly Sound _sound;
        private int _waiting;
        private volatile bool _closing;
        public volatile bool Failed;

        public Video(string file, int w, int h, int fps, Stopwatch clock)
        {
            _file = file; _w = w; _h = h; _fps = fps;
            try { _sound = new Sound(clock, delegate(byte[] data, long time, long length) { Add(new Piece { Data = data, Time = time, Length = length, Sound = true }); }); }
            catch (Exception e) { Plugin.Log.LogWarning("Recording without sound: " + e.Message); }
            _thread = new Thread(Run) { IsBackground = true, Name = "SPECTATE+ recording" };
            _thread.Start();
        }

        private void Add(Piece piece)
        {
            if (_closing || Failed) return;
            lock (_queue)
            {
                _queue.Enqueue(piece);
                if (!piece.Sound) _waiting++;
            }
            _wake.Set();
        }

        // every frame while recording: keeps the sound hooked up through level changes
        public void Listen(bool mic)
        {
            if (_sound != null) _sound.Listen(mic);
        }

        // bottom row first, as the graphics card holds it; Windows wants the top row first
        public void Picture(IntPtr pixels, int pitch, bool swap, double seconds)
        {
            int row = _w * 4;
            byte[] data = null;
            lock (_queue)
            {
                if (_waiting >= 8) return;          // the encoder is behind: drop this one
                if (_spare.Count > 0) data = _spare.Dequeue();
            }
            if (data == null) data = new byte[row * _h];
            for (int y = 0; y < _h; y++)
                Marshal.Copy(new IntPtr(pixels.ToInt64() + (long)(_h - 1 - y) * pitch), data, y * row, row);
            Add(new Piece { Data = data, Time = (long)(seconds * 10000000.0), Length = 10000000L / _fps, Swap = swap });
        }

        public void Close()
        {
            if (_sound != null) _sound.Dispose();
            _closing = true;
            _wake.Set();
            if (!_thread.Join(5000)) Plugin.Log.LogWarning("The video is still being finished.");
        }

        private void Run()
        {
            Writer writer = null;
            int written = 0;
            try
            {
                writer = new Writer(_file, _w, _h, _fps, _sound != null ? _sound.Rate : 0);
                while (true)
                {
                    Piece piece = new Piece();
                    lock (_queue) if (_queue.Count > 0) piece = _queue.Dequeue();
                    if (piece.Data == null)
                    {
                        if (_closing) break;
                        _wake.WaitOne(100);
                        continue;
                    }
                    if (piece.Swap)
                        for (int i = 0; i + 2 < piece.Data.Length; i += 4)
                        {
                            byte red = piece.Data[i];
                            piece.Data[i] = piece.Data[i + 2];
                            piece.Data[i + 2] = red;
                        }
                    writer.Write(piece.Sound, piece.Data, piece.Time, piece.Length);
                    if (piece.Sound) continue;
                    written++;
                    lock (_queue) { _waiting--; _spare.Enqueue(piece.Data); }
                }
                if (written > 0) { writer.Finish(); Plugin.Log.LogInfo("Saved " + _file + " (" + written + " frames)"); }
                else { writer.Dispose(); writer = null; File.Delete(_file); Plugin.Log.LogWarning("No picture arrived, so no video was saved."); }
            }
            catch (Exception e)
            {
                Failed = true;
                Plugin.Log.LogWarning("Recording failed: " + e.Message);
            }
            finally { if (writer != null) writer.Dispose(); }
        }
    }

    // Windows Media Foundation's file writer, called straight through its function tables.
    internal class Writer : IDisposable
    {
        [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint how);
        [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll")] private static extern int MFShutdown();
        [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr attributes, uint size);
        [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint size, out IntPtr buffer);
        [DllImport("mfreadwrite.dll")] private static extern int MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr stream, IntPtr attributes, out IntPtr writer);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetInt(IntPtr self, ref Guid key, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetLong(IntPtr self, ref Guid key, ulong value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetId(IntPtr self, ref Guid key, ref Guid value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int AddStreamFn(IntPtr self, IntPtr type, out uint stream);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetInputFn(IntPtr self, uint stream, IntPtr type, IntPtr parameters);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Plain(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int WriteFn(IntPtr self, uint stream, IntPtr sample);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int LockFn(IntPtr self, out IntPtr data, IntPtr max, IntPtr length);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetLengthFn(IntPtr self, uint length);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetTimeFn(IntPtr self, long time);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int AddBufferFn(IntPtr self, IntPtr buffer);

        private static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            Bitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
            FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
            Aspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
            Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
            ByteRate = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Align = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"),
            Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), Video = new Guid("73646976-0000-0010-8000-00aa00389b71"),
            Audio = new Guid("73647561-0000-0010-8000-00aa00389b71"), H264 = new Guid("34363248-0000-0010-8000-00aa00389b71"),
            Rgb32 = new Guid("00000016-0000-0010-8000-00aa00389b71"), Aac = new Guid("00001610-0000-0010-8000-00aa00389b71"),
            Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71"), Hardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0"),
            NoThrottle = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");

        private IntPtr _writer;
        private uint _picture, _sound;
        private readonly bool _withSound;
        private bool _started;

        public Writer(string file, int w, int h, int fps, int rate)
        {
            CoInitializeEx(IntPtr.Zero, 0);                 // fine if it already is
            Check(MFStartup(0x00020070, 0));
            _started = true;
            IntPtr options;
            Check(MFCreateAttributes(out options, 2));
            Set(options, Hardware, 1u);
            Set(options, NoThrottle, 1u);
            int opened = MFCreateSinkWriterFromURL(file, IntPtr.Zero, options, out _writer);
            Release(options);
            Check(opened);

            uint bits = (uint)Math.Max(4000000L, 12000000L * w * h / (1920 * 1080));
            var made = PictureType(H264, w, h, fps);
            Set(made, Bitrate, bits);
            Check(Of<AddStreamFn>(_writer, 3)(_writer, made, out _picture));
            Release(made);
            var given = PictureType(Rgb32, w, h, fps);
            Set(given, Stride, (uint)(w * 4));
            Check(Of<SetInputFn>(_writer, 4)(_writer, _picture, given, IntPtr.Zero));
            Release(given);

            if (rate > 0)
            {
                var aac = SoundType(Aac, rate);
                Set(aac, ByteRate, 24000u);
                Check(Of<AddStreamFn>(_writer, 3)(_writer, aac, out _sound));
                Release(aac);
                var pcm = SoundType(Pcm, rate);
                Set(pcm, Align, 4u);
                Set(pcm, ByteRate, (uint)(rate * 4));
                Check(Of<SetInputFn>(_writer, 4)(_writer, _sound, pcm, IntPtr.Zero));
                Release(pcm);
                _withSound = true;
            }
            Check(Of<Plain>(_writer, 5)(_writer));
        }

        private static IntPtr PictureType(Guid format, int w, int h, int fps)
        {
            IntPtr type;
            Check(MFCreateMediaType(out type));
            Set(type, MajorType, Video);
            Set(type, Subtype, format);
            Set(type, FrameSize, (ulong)(uint)w << 32 | (uint)h);
            Set(type, FrameRate, (ulong)(uint)fps << 32 | 1u);
            Set(type, Aspect, 1UL << 32 | 1u);
            Set(type, Interlace, 2u);                       // progressive
            return type;
        }

        private static IntPtr SoundType(Guid format, int rate)
        {
            IntPtr type;
            Check(MFCreateMediaType(out type));
            Set(type, MajorType, Audio);
            Set(type, Subtype, format);
            Set(type, Channels, 2u);
            Set(type, SampleRate, (uint)rate);
            Set(type, Bits, 16u);
            return type;
        }

        public void Write(bool sound, byte[] data, long time, long length)
        {
            if (sound && !_withSound) return;
            IntPtr buffer;
            Check(MFCreateMemoryBuffer((uint)data.Length, out buffer));
            IntPtr sample = IntPtr.Zero;
            try
            {
                IntPtr at;
                Check(Of<LockFn>(buffer, 3)(buffer, out at, IntPtr.Zero, IntPtr.Zero));
                Marshal.Copy(data, 0, at, data.Length);
                Check(Of<Plain>(buffer, 4)(buffer));
                Check(Of<SetLengthFn>(buffer, 6)(buffer, (uint)data.Length));
                Check(MFCreateSample(out sample));
                Check(Of<AddBufferFn>(sample, 42)(sample, buffer));
                Check(Of<SetTimeFn>(sample, 36)(sample, time));
                Check(Of<SetTimeFn>(sample, 38)(sample, length));
                Check(Of<WriteFn>(_writer, 6)(_writer, sound ? _sound : _picture, sample));
            }
            finally
            {
                Release(sample);
                Release(buffer);
            }
        }

        public void Finish() => Check(Of<Plain>(_writer, 11)(_writer));

        public void Dispose()
        {
            Release(_writer);
            _writer = IntPtr.Zero;
            if (_started) MFShutdown();
            _started = false;
        }

        private static T Of<T>(IntPtr self, int slot) where T : class
        {
            IntPtr table = Marshal.ReadIntPtr(self);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(T));
        }

        private static void Set(IntPtr attributes, Guid key, uint value) => Check(Of<SetInt>(attributes, 21)(attributes, ref key, value));
        private static void Set(IntPtr attributes, Guid key, ulong value) => Check(Of<SetLong>(attributes, 22)(attributes, ref key, value));
        private static void Set(IntPtr attributes, Guid key, Guid value) => Check(Of<SetId>(attributes, 24)(attributes, ref key, ref value));

        private static void Release(IntPtr thing)
        {
            if (thing != IntPtr.Zero) Of<ReleaseFn>(thing, 2)(thing);
        }

        private static void Check(int result)
        {
            if (result < 0) throw new InvalidOperationException("Windows video error 0x" + result.ToString("X8"));
        }
    }
}
