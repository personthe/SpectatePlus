using System;
using System.Runtime.InteropServices;

namespace SpectatePlus
{
    // Gets finished frames off the graphics card without making the game wait for them. This Unity has
    // nothing for that, so Direct3D is asked itself: copy now, and collect it once it is done.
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
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ProtectFn(IntPtr self, int on);

        private const int StillDrawing = unchecked((int)0x887A000A);

        private IntPtr _texture, _device, _context, _threads;
        private readonly IntPtr[] _staging = new IntPtr[4];
        private readonly double[] _times = new double[4];
        private int _put, _take, _waiting, _wasProtected;
        private readonly CopyFn _copy;
        private readonly MapFn _map;
        private readonly UnmapFn _unmap;

        public readonly bool Swap;          // red and blue are the other way round from what Windows wants

        public Readback(IntPtr native)
        {
            if (native == IntPtr.Zero) throw new InvalidOperationException("no texture to record from");
            Guid textureId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            if (Of<QueryFn>(native, 0)(native, ref textureId, out _texture) < 0)
            {
                // Unity handed over a view of the texture instead
                IntPtr resource;
                Of<GetFn>(native, 7)(native, out resource);
                int found = Of<QueryFn>(resource, 0)(resource, ref textureId, out _texture);
                Release(resource);
                if (found < 0) throw new InvalidOperationException("the game is not drawing with Direct3D 11");
            }
            Of<GetFn>(_texture, 3)(_texture, out _device);
            Of<GetFn>(_device, 40)(_device, out _context);

            // the game draws on another thread, so Direct3D has to take turns while we record
            Guid threadsId = new Guid("9b7e4e00-342c-4106-a19f-4f2704f689f0");
            if (Of<QueryFn>(_context, 0)(_context, ref threadsId, out _threads) < 0)
                throw new InvalidOperationException("this graphics driver cannot be shared safely");
            _wasProtected = Of<ProtectFn>(_threads, 5)(_threads, 1);

            Desc desc;
            Of<DescFn>(_texture, 10)(_texture, out desc);
            if (desc.Samples != 1) throw new InvalidOperationException("unexpected smoothed texture");
            Swap = desc.Format < 87;                        // the RGBA formats; 87 and up are BGRA
            desc.Mips = 1; desc.Slices = 1; desc.Usage = 3; desc.Bind = 0; desc.Cpu = 0x20000; desc.Misc = 0;
            var create = Of<CreateFn>(_device, 5);
            for (int i = 0; i < _staging.Length; i++)
                if (create(_device, ref desc, IntPtr.Zero, out _staging[i]) < 0)
                    throw new InvalidOperationException("no memory on the graphics card for recording");

            _copy = Of<CopyFn>(_context, 47);
            _map = Of<MapFn>(_context, 14);
            _unmap = Of<UnmapFn>(_context, 15);
        }

        public void Copy(double time)
        {
            if (_waiting == _staging.Length) return;
            _copy(_context, _staging[_put], _texture);
            _times[_put] = time;
            _put = (_put + 1) % _staging.Length;
            _waiting++;
        }

        public void Collect(Video video)
        {
            while (_waiting > 0)
            {
                Mapped mapped;
                int result = _map(_context, _staging[_take], 0, 1, 0x100000, out mapped);       // don't wait
                if (result == StillDrawing) return;
                if (result >= 0)
                {
                    video.Picture(mapped.Data, (int)mapped.RowPitch, Swap, _times[_take]);
                    _unmap(_context, _staging[_take], 0);
                }
                _take = (_take + 1) % _staging.Length;
                _waiting--;
            }
        }

        public void Dispose()
        {
            if (_threads != IntPtr.Zero) Of<ProtectFn>(_threads, 5)(_threads, _wasProtected);
            for (int i = 0; i < _staging.Length; i++) { Release(_staging[i]); _staging[i] = IntPtr.Zero; }
            Release(_threads);
            Release(_context);
            Release(_device);
            Release(_texture);
            _threads = _context = _device = _texture = IntPtr.Zero;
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
