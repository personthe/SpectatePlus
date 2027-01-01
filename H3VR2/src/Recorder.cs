using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace SpectatePlus
{
    // Screenshots and videos of the spectator picture, saved to retubed-media on the desktop. Videos are
    // H.264/AAC .mp4 written by Windows itself, with the game's sound.
    internal class Recorder : MonoBehaviour
    {
        public static RenderTexture Source;                 // the spectator picture, set by the rig
        public static Recorder Main;

        private const int Fps = 60;

        private Video _video;
        private RenderTexture _frame;
        private Stopwatch _clock;
        private double _next;
        private float _shotAt = -10f;

        public bool Recording => _video != null && !_video.Failed;
        public double Seconds => _clock != null ? _clock.Elapsed.TotalSeconds : 0.0;
        public bool ShotTaken => Time.unscaledTime - _shotAt < 1.2f;
        public bool Failed => _video != null && _video.Failed;

        private void Awake()
        {
            Main = this;
            Application.quitting += Stop;
        }

        private void OnDestroy()
        {
            Application.quitting -= Stop;
            Stop();
        }

        private static string NewFile(string extension)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "retubed-media");
            Directory.CreateDirectory(folder);
            string name = "retubed " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"), file = Path.Combine(folder, name + extension);
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, name + " " + i + extension);
            return file;
        }

        public void Screenshot()
        {
            if (Source == null) return;
            try
            {
                int w = Source.width, h = Source.height;
                var copy = Copy(w, h);
                Graphics.Blit(Source, copy);
                string file = NewFile(".png");
                AsyncGPUReadback.Request(copy, 0, request =>
                {
                    RenderTexture.ReleaseTemporary(copy);
                    if (request.hasError) { Plugin.Log.LogWarning("Screenshot could not be read back."); return; }
                    var pixels = request.GetData<byte>().ToArray();
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                            File.WriteAllBytes(file, ImageConversion.EncodeArrayToPNG(pixels, GraphicsFormat.B8G8R8A8_SRGB, (uint)w, (uint)h));
                            Plugin.Log.LogInfo("Saved " + file);
                        }
                        catch (Exception e) { Plugin.Log.LogWarning("Screenshot not saved: " + e.Message); }
                    });
                });
                _shotAt = Time.unscaledTime;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Screenshot not saved: " + e.Message); }
        }

        private static RenderTexture Copy(int w, int h)
        {
            return RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.BGRA32, RenderTextureReadWrite.sRGB);
        }

        public void Toggle()
        {
            if (_video != null) { Stop(); return; }
            if (Source == null) return;
            try
            {
                // the window's shape, no bigger than 1080p, and even both ways as H.264 needs
                float k = Mathf.Min(1f, Mathf.Min(1920f / Source.width, 1080f / Source.height));
                int w = (int)(Source.width * k) & ~1, h = (int)(Source.height * k) & ~1;
                _frame = new RenderTexture(w, h, 0, RenderTextureFormat.BGRA32, RenderTextureReadWrite.sRGB);
                _clock = Stopwatch.StartNew();
                _next = 0.0;
                _video = new Video(NewFile(".mp4"), w, h, Fps, _clock);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not start recording: " + e.Message);
                Stop();
            }
        }

        public void Stop()
        {
            if (_video != null) _video.Close();
            _video = null;
            _clock = null;
            if (_frame != null) { _frame.Release(); Destroy(_frame); _frame = null; }
        }

        private void LateUpdate()
        {
            var video = _video;
            if (video == null || video.Failed || Source == null) return;
            double now = _clock.Elapsed.TotalSeconds;
            if (now < _next) return;
            _next = Math.Max(_next + 1.0 / Fps, now);
            Graphics.Blit(Source, _frame);
            video.Listen(Plugin.RecordMic.Value);
            AsyncGPUReadback.Request(_frame, 0, request =>
            {
                if (!request.hasError) video.Picture(request.GetData<byte>(), now);
            });
        }
    }

    // One .mp4 being written. Everything to do with Windows happens on its own thread.
    internal class Video
    {
        private struct Piece { public byte[] Data; public long Time, Length; public bool Sound; }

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
            try { _sound = new Sound(clock, (data, time, length) => Add(new Piece { Data = data, Time = time, Length = length, Sound = true })); }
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

        public void Listen(bool mic)
        {
            if (_sound != null) _sound.Listen(mic);
        }

        // bottom row first, as Unity hands it over; Windows wants the top row first
        public void Picture(NativeArray<byte> pixels, double seconds)
        {
            int row = _w * 4;
            if (pixels.Length < row * _h) return;
            byte[] data = null;
            lock (_queue)
            {
                if (_waiting >= 8) return;          // the encoder is behind: drop this one
                if (_spare.Count > 0) data = _spare.Dequeue();
            }
            if (data == null) data = new byte[row * _h];
            for (int y = 0; y < _h; y++) NativeArray<byte>.Copy(pixels, (_h - 1 - y) * row, data, y * row, row);
            Add(new Piece { Data = data, Time = (long)(seconds * 10000000.0), Length = 10000000L / _fps });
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
                    Piece piece = default;
                    lock (_queue) if (_queue.Count > 0) piece = _queue.Dequeue();
                    if (piece.Data == null)
                    {
                        if (_closing) break;
                        _wake.WaitOne(100);
                        continue;
                    }
                    writer.Write(piece.Sound, piece.Data, piece.Time, piece.Length);
                    if (piece.Sound) continue;
                    written++;
                    lock (_queue) { _waiting--; _spare.Enqueue(piece.Data); }
                }
                if (written > 0) { writer.Finish(); Plugin.Log.LogInfo("Saved " + _file + " (" + written + " frames)"); }
                else { writer.Dispose(); writer = null; File.Delete(_file); }
            }
            catch (Exception e)
            {
                Failed = true;
                Plugin.Log.LogWarning("Recording failed: " + e.Message);
            }
            finally { if (writer != null) writer.Dispose(); }
        }
    }

    // The game's sound as it leaves FMOD, as 16-bit stereo.
    internal class Sound : IDisposable
    {
        public readonly int Rate;
        private readonly FMOD.DSP_READ_CALLBACK _read;      // kept so FMOD's pointer to it stays good
        private readonly Action<byte[], long, long> _heard;
        private readonly Stopwatch _clock;
        private FMOD.ChannelGroup _master;
        private FMOD.DSP _dsp;
        private float[] _samples = new float[8192];
        private long _start = -1, _frames;
        private volatile Mic _mic;
        private bool _micFailed;

        public void Listen(bool on)
        {
            if (!on)
            {
                var old = _mic;
                _mic = null;
                if (old != null) old.Dispose();
                _micFailed = false;
            }
            else if (_mic == null && !_micFailed)
            {
                try { _mic = new Mic(Rate); }
                catch (Exception e) { _micFailed = true; Plugin.Log.LogWarning("Recording without your microphone: " + e.Message); }
            }
        }

        public Sound(Stopwatch clock, Action<byte[], long, long> heard)
        {
            _clock = clock;
            _heard = heard;
            var system = FMODUnity.RuntimeManager.CoreSystem;
            Check(system.getSoftwareFormat(out Rate, out _, out _));
            if (Rate != 48000 && Rate != 44100) throw new InvalidOperationException("sound is at " + Rate + " Hz");
            _read = Read;
            var description = new FMOD.DSP_DESCRIPTION { name = new byte[32], numinputbuffers = 1, numoutputbuffers = 1, read = _read };
            Check(system.createDSP(ref description, out _dsp));
            Check(system.getMasterChannelGroup(out _master));
            Check(_master.addDSP(FMOD.CHANNELCONTROL_DSP_INDEX.HEAD, _dsp));
        }

        private static void Check(FMOD.RESULT result)
        {
            if (result != FMOD.RESULT.OK) throw new InvalidOperationException("FMOD " + result);
        }

        // on FMOD's own thread: pass the sound on untouched and keep a copy
        private FMOD.RESULT Read(ref FMOD.DSP_STATE state, IntPtr input, IntPtr output, uint length, int channels, ref int outChannels)
        {
            try
            {
                int frames = (int)length, count = frames * channels;
                if (_samples.Length < count) _samples = new float[count];
                Marshal.Copy(input, _samples, 0, count);
                Marshal.Copy(_samples, 0, output, count);
                outChannels = channels;
                var data = new byte[frames * 4];
                for (int i = 0; i < frames; i++)
                {
                    int at = i * channels;
                    float left = _samples[at], right = channels > 1 ? _samples[at + 1] : left;
                    if (channels > 2) { float centre = _samples[at + 2] * 0.707f; left += centre; right += centre; }
                    Put(data, i * 4, left);
                    Put(data, i * 4 + 2, right);
                }
                var mic = _mic;
                if (mic != null) mic.Mix(data);
                if (_start < 0) _start = (long)(_clock.Elapsed.TotalSeconds * 10000000.0);
                long time = _start + _frames * 10000000L / Rate;
                _frames += frames;
                _heard(data, time, frames * 10000000L / Rate);
            }
            catch (Exception) { }                            // never throw back into FMOD
            return FMOD.RESULT.OK;
        }

        private static void Put(byte[] data, int at, float value)
        {
            int v = (int)(Mathf.Clamp(value, -1f, 1f) * 32767f);
            data[at] = (byte)v;
            data[at + 1] = (byte)(v >> 8);
        }

        public void Dispose()
        {
            Listen(false);
            if (!_dsp.hasHandle()) return;
            _master.removeDSP(_dsp);
            _dsp.release();
            _dsp.clearHandle();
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
            Check(MFCreateAttributes(out var options, 2));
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
            Check(MFCreateMediaType(out var type));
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
            Check(MFCreateMediaType(out var type));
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
            Check(MFCreateMemoryBuffer((uint)data.Length, out var buffer));
            IntPtr sample = IntPtr.Zero;
            try
            {
                Check(Of<LockFn>(buffer, 3)(buffer, out var at, IntPtr.Zero, IntPtr.Zero));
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
