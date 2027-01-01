using System;
using System.Diagnostics;
using UnityEngine;

namespace SpectatePlus
{
    // Sits beside the game's ears and hears the finished mix on its way to yours.
    internal class Ears : MonoBehaviour
    {
        public Action<float[], int> Heard;

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var heard = Heard;
            if (heard != null) heard(data, channels);
        }
    }

    // The game's sound as 16-bit stereo, with your microphone mixed in when wanted.
    internal class Sound : IDisposable
    {
        public readonly int Rate;
        private readonly int _skip = 1;
        private readonly Action<byte[], long, long> _heard;
        private readonly Stopwatch _clock;
        private readonly object _gate = new object();
        private Ears _ears;
        private float _looked = -10f;
        private long _start = -1, _frames;
        private volatile Mic _mic;
        private bool _micFailed;

        public Sound(Stopwatch clock, Action<byte[], long, long> heard)
        {
            _clock = clock;
            _heard = heard;
            Rate = AudioSettings.outputSampleRate;
            if (Rate > 48000) { _skip = 2; Rate /= 2; }
            if (Rate != 48000 && Rate != 44100) throw new InvalidOperationException("sound is at " + AudioSettings.outputSampleRate + " Hz");
        }

        public void Listen(bool mic)
        {
            // a new level brings new ears
            if (_ears == null && Time.unscaledTime - _looked > 0.5f)
            {
                _looked = Time.unscaledTime;
                foreach (AudioListener listener in UnityEngine.Object.FindObjectsOfType<AudioListener>())
                {
                    if (!listener.enabled) continue;
                    _ears = listener.gameObject.AddComponent<Ears>();
                    _ears.Heard = Read;
                    break;
                }
            }

            if (!mic)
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

        // on Unity's sound thread
        private void Read(float[] samples, int channels)
        {
            lock (_gate)
            {
                int frames = samples.Length / channels / _skip;
                var data = new byte[frames * 4];
                for (int i = 0; i < frames; i++)
                {
                    int at = i * _skip * channels;
                    float left = samples[at], right = channels > 1 ? samples[at + 1] : left;
                    if (channels > 2) { float centre = samples[at + 2] * 0.707f; left += centre; right += centre; }
                    Put(data, i * 4, left);
                    Put(data, i * 4 + 2, right);
                }
                var mic = _mic;
                if (mic != null) mic.Mix(data);
                long now = (long)(_clock.Elapsed.TotalSeconds * 10000000.0);
                if (_start < 0) _start = now;
                long time = _start + _frames * 10000000L / Rate;
                // loading a level goes quiet for a while: catch up, so sound stays with the picture
                if (now - time > 2500000L) { _start += now - time; time = now; }
                _frames += frames;
                _heard(data, time, frames * 10000000L / Rate);
            }
        }

        private static void Put(byte[] data, int at, float value)
        {
            int v = (int)(Mathf.Clamp(value, -1f, 1f) * 32767f);
            data[at] = (byte)v;
            data[at + 1] = (byte)(v >> 8);
        }

        public void Dispose()
        {
            var mic = _mic;
            _mic = null;
            if (mic != null) mic.Dispose();
            if (_ears == null) return;
            _ears.Heard = null;
            UnityEngine.Object.Destroy(_ears);
            _ears = null;
        }
    }
}
