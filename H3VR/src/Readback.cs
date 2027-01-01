using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SpectatePlus
{
    // Gets finished frames off the graphics card without making the game wait for them. This Unity has
    // nothing for that, so Direct3D is asked itself: copy now, and collect it once it is done.
    // The game's Direct3D may only be used from its drawing thread, so all of it happens there, when Unity
    // calls back in between its own drawing.
    internal class Readback : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Desc { public uint Width, Height, Mips, Slices, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QueryFn(IntPtr self, ref Guid id, out IntPtr thing);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetFn(IntPtr self, out IntPtr thing);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void DescFn(IntPtr self, out Desc desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateFn(IntPtr self, ref Desc desc, IntPtr data, out IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void CopyFn(IntPtr self, IntPtr to, IntPtr from);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int MapFn(IntPtr self, IntPtr resource, uint sub, uint type, uint flags, out Mapped mapped);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void UnmapFn(IntPtr self, IntPtr resource, uint sub);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void Event(int id);

        private const int StillDrawing = unchecked((int)0x887A000A);

        // kept for good, as Unity may still hold the address after a recording has ended
        private static readonly Event Callback = OnRenderThread;
        private static readonly IntPtr Address = Marshal.GetFunctionPointerForDelegate(Callback);
        private static readonly Dictionary<int, Readback> All = new Dictionary<int, Readback>();
        private static int _count;

        private readonly int _id;
        private readonly IntPtr _native;
        private IntPtr _texture, _device, _context;
        private readonly IntPtr[] _staging = new IntPtr[4];
        private readonly double[] _times = new double[4];
        private int _put, _take, _waiting;
        private CopyFn _copy;
        private MapFn _map;
        private UnmapFn _unmap;
        private bool _ready, _swap;

        // what the drawing thread is asked to do next
        private volatile bool _closing;
        private Video _video;
        private double _time;
        private bool _grab;
        public volatile string Error;

        public Readback(IntPtr native)
        {
            if (native == IntPtr.Zero) throw new InvalidOperationException("no texture to record from");
            _native = native;
            _id = ++_count;
            lock (All) All[_id] = this;
        }

        // collect what has arrived, and copy the newly drawn frame if there is one
        public void Tick(Video video, bool drawn, double time)
        {
            lock (this)
            {
                _video = video;
                if (drawn) { _grab = true; _time = time; }
            }
            GL.IssuePluginEvent(Address, _id);
        }

        public void Dispose()
        {
            _closing = true;
            GL.IssuePluginEvent(Address, _id);
        }

        private static void OnRenderThread(int id)
        {
            Readback readback;
            lock (All) if (!All.TryGetValue(id, out readback)) return;
            try
            {
                if (readback._closing) { readback.Free(); lock (All) All.Remove(id); }
                else if (readback.Error == null) readback.Work();
            }
            catch (Exception e) { readback.Error = e.Message; }       // never throw back into Unity
        }

        private void Open()
        {
            Guid textureId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            if (Of<QueryFn>(_native, 0)(_native, ref textureId, out _texture) < 0)
            {
                // Unity handed over a view of the texture instead
                IntPtr resource;
                Of<GetFn>(_native, 7)(_native, out resource);
                int found = Of<QueryFn>(resource, 0)(resource, ref textureId, out _texture);
                Release(resource);
                if (found < 0) throw new InvalidOperationException("the game is not drawing with Direct3D 11");
            }
            Of<GetFn>(_texture, 3)(_texture, out _device);
            Of<GetFn>(_device, 40)(_device, out _context);

            Desc desc;
            Of<DescFn>(_texture, 10)(_texture, out desc);
            if (desc.Samples != 1) throw new InvalidOperationException("unexpected smoothed texture");
            _swap = desc.Format < 87;                       // the RGBA formats; 87 and up are BGRA
            desc.Mips = 1; desc.Slices = 1; desc.Usage = 3; desc.Bind = 0; desc.Cpu = 0x20000; desc.Misc = 0;
            var create = Of<CreateFn>(_device, 5);
            for (int i = 0; i < _staging.Length; i++)
                if (create(_device, ref desc, IntPtr.Zero, out _staging[i]) < 0)
                    throw new InvalidOperationException("no memory on the graphics card for recording");

            _copy = Of<CopyFn>(_context, 47);
            _map = Of<MapFn>(_context, 14);
            _unmap = Of<UnmapFn>(_context, 15);
            _ready = true;
        }

        private void Work()
        {
            if (!_ready) Open();
            Video video;
            bool grab;
            double time;
            lock (this)
            {
                video = _video;
                grab = _grab;
                time = _time;
                _grab = false;
            }

            while (_waiting > 0)
            {
                Mapped mapped;
                int result = _map(_context, _staging[_take], 0, 1, 0x100000, out mapped);       // don't wait
                if (result == StillDrawing) break;
                if (result >= 0)
                {
                    video.Picture(mapped.Data, (int)mapped.RowPitch, _swap, _times[_take]);
                    _unmap(_context, _staging[_take], 0);
                }
                _take = (_take + 1) % _staging.Length;
                _waiting--;
            }

            if (!grab || _waiting == _staging.Length) return;
            _copy(_context, _staging[_put], _texture);
            _times[_put] = time;
            _put = (_put + 1) % _staging.Length;
            _waiting++;
        }

        private void Free()
        {
            for (int i = 0; i < _staging.Length; i++) { Release(_staging[i]); _staging[i] = IntPtr.Zero; }
            Release(_context);
            Release(_device);
            Release(_texture);
            _context = _device = _texture = IntPtr.Zero;
        }

        private static T Of<T>(IntPtr self, int slot) where T : class
        {
            IntPtr table = Marshal.ReadIntPtr(self);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(T));
        }

        private static void Release(IntPtr thing)
        {
            if (thing != IntPtr.Zero) Of<ReleaseFn>(thing, 2)(thing);
        }
    }
}
