using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;

namespace SpectatePlus
{
    // Screenshots and videos of the spectator picture, saved to h3vr-media on the desktop. Videos are
    // H.264/AAC .mp4 written by Windows itself, with the game's sound.
    internal class Recorder : MonoBehaviour
    {
        public static Recorder Main;

        private const int Fps = 60;

        private Video _video;
        private RenderTexture _frame;
        private Readback _readback;
        private Stopwatch _clock;
        private Tap _tap;
        private double _next, _drawnAt;
        private bool _wanted, _drawn, _shoot, _startFailed;
        private float _shotAt = -10f, _failedAt = -10f;

        public bool Recording { get { return _video != null && !_video.Failed; } }
        public bool Failed { get { return _startFailed && Time.unscaledTime - _failedAt < 3f || _video != null && _video.Failed; } }
        public double Seconds { get { return _clock != null ? _clock.Elapsed.TotalSeconds : 0.0; } }
        public bool ShotTaken { get { return Time.unscaledTime - _shotAt < 1.2f; } }

        private void Awake() { Main = this; }
        private void OnApplicationQuit() { Stop(); }
        private void OnDestroy() { Stop(); }

        // the camera whose picture is recorded; a new level brings a new one
        public void Watch(Camera camera)
        {
            _tap = camera.gameObject.AddComponent<Tap>();
            _tap.enabled = false;
        }

        private static string NewFile(string extension)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "h3vr-media");
            Directory.CreateDirectory(folder);
            string name = "h3vr " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"), file = Path.Combine(folder, name + extension);
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, name + " " + i + extension);
            return file;
        }

        public void Screenshot()
        {
            if (_tap != null) _shoot = true;
        }

        public void Toggle()
        {
            if (_video != null) { Stop(); return; }
            if (_tap == null) return;
            _startFailed = false;
            try
            {
                // the window's shape, no bigger than 1080p, and even both ways as H.264 needs
                float k = Mathf.Min(1f, Mathf.Min(1920f / Screen.width, 1080f / Screen.height));
                int w = (int)(Screen.width * k) & ~1, h = (int)(Screen.height * k) & ~1;
                _frame = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                _frame.Create();
                _readback = new Readback(_frame.GetNativeTexturePtr());
                _clock = Stopwatch.StartNew();
                _next = 0.0;
                _wanted = _drawn = false;
                _video = new Video(NewFile(".mp4"), w, h, Fps, _clock);
                Plugin.Log.LogInfo("Recording at " + w + "x" + h);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not start recording: " + e.Message);
                Stop();
                _startFailed = true;
                _failedAt = Time.unscaledTime;
            }
        }

        public void Stop()
        {
            if (_video != null) _video.Close();
            _video = null;
            _clock = null;
            if (_readback != null) _readback.Dispose();
            _readback = null;
            if (_frame != null) { _frame.Release(); Destroy(_frame); _frame = null; }
        }

        private void LateUpdate()
        {
            var video = _video;
            bool recording = video != null && !video.Failed;
            if (_tap != null) _tap.enabled = recording || _shoot;
            if (!recording) return;
            try
            {
                video.Listen(Plugin.RecordMic.Value);
                if (_readback.Error != null) throw new InvalidOperationException(_readback.Error);
                _readback.Tick(video, _drawn, _drawnAt);
                _drawn = false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Recording stopped: " + e.Message);
                Stop();
                _startFailed = true;
                _failedAt = Time.unscaledTime;
                return;
            }
            double now = _clock.Elapsed.TotalSeconds;
            if (now < _next) return;
            _next = Math.Max(_next + 1.0 / Fps, now);
            _wanted = true;
        }

        // called by the camera once its picture is finished
        private void Drawn(RenderTexture picture)
        {
            if (_wanted && _frame != null)
            {
                _wanted = false;
                Graphics.Blit(picture, _frame);
                _drawnAt = _clock.Elapsed.TotalSeconds;
                _drawn = true;
            }
            if (_shoot) { _shoot = false; Save(picture); }
        }

        // one picture, so a moment's wait for the graphics card does not matter
        private void Save(RenderTexture picture)
        {
            var before = RenderTexture.active;
            RenderTexture copy = null;
            Texture2D image = null;
            try
            {
                copy = RenderTexture.GetTemporary(picture.width, picture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(picture, copy);
                RenderTexture.active = copy;
                image = new Texture2D(picture.width, picture.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0f, 0f, picture.width, picture.height), 0, 0, false);
                byte[] png = image.EncodeToPNG();
                string file = NewFile(".png");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { File.WriteAllBytes(file, png); Plugin.Log.LogInfo("Saved " + file); }
                    catch (Exception e) { Plugin.Log.LogWarning("Screenshot not saved: " + e.Message); }
                });
                _shotAt = Time.unscaledTime;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Screenshot not saved: " + e.Message); }
            finally
            {
                RenderTexture.active = before;
                if (copy != null) RenderTexture.ReleaseTemporary(copy);
                if (image != null) Destroy(image);
            }
        }

        private class Tap : MonoBehaviour
        {
            private void OnRenderImage(RenderTexture src, RenderTexture dest)
            {
                if (Main != null) Main.Drawn(src);
                Graphics.Blit(src, dest);
            }
        }
    }
}
