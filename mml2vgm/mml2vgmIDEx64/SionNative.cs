// SiON MML support: native engine binding.
//
// The synthesizer is libSiON-rs (a pure-Rust port of libSiON-cpp / SiON).
// It ships as libsion.dll next to the executable: 32-bit for mml2vgmIDE,
// 64-bit for mml2vgmIDEx64. Rebuild from the libSiON-rs repository with
//   cargo build --release --no-default-features --lib --target <triple>
// and copy target/<triple>/release/libsion.dll over this project's copy.
//
// SiON keeps its parser arena and reference tables in thread-local storage,
// so every call for one engine must happen on the same thread. SionEngine
// therefore owns a dedicated worker thread and marshals all native calls to
// it; the audio callback only waits for the requested block.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace mml2vgmIDEx64
{
    /// <summary>One live SiON track; mirrors the native `SionTrackInfo`.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SionTrackInfo
    {
        public int trackId;
        /// <summary>Sequencer-assigned track/channel index.</summary>
        public int trackNumber;
        public int channelNumber;
        public int moduleType;
        public int programNumber;
        public int note;
        public int velocity;
        public int expression;
        /// <summary>UTF-16 offset into the original MML (macro output maps to the invocation).</summary>
        public int srcPos;
        public int isFinished;
        /// <summary>`v` value (0..32).</summary>
        public int volume;
        /// <summary>`@v` master volume (0..128).</summary>
        public int masterVolume;
        /// <summary>`k` detune (-8192..8191, 64 = semitone).</summary>
        public int detune;
        /// <summary>`kt` key transpose in semitones.</summary>
        public int noteShift;
        /// <summary>`q` quantize (0..8).</summary>
        public int quantize;
        /// <summary>`p` pan (-64..64; 0 = center).</summary>
        public int pan;
        /// <summary>Last `l` value (1..1920).</summary>
        public int length;
        /// <summary>Remaining key-on ticks.</summary>
        public int keyOnCounter;
        /// <summary>Monotonic key-on counter (for meter triggers).</summary>
        public int keyOnSequence;
        /// <summary>UTF-16 offset inside the macro definition, or -1.</summary>
        public int srcPos2;
        /// <summary>1 when pan came from `@p` (fine), 0 when from `p`.</summary>
        public int panIsFine;
        /// <summary>Monotonic count of sequenced notes (includes slurs).</summary>
        public int noteOnSequence;
        /// <summary>1 while the channel's current note is keyed on.</summary>
        public int isNoteOn;
        /// <summary>Total compiled length of the track's sequence, in ticks.</summary>
        public int tickCount;
        /// <summary>Instrument family: 0=#@, 1=OPM, 2=OPN, 3=OPL, 4=OPX, 5=MA, 6=AL.</summary>
        public int voiceKind;
    }

    internal static class SionNative
    {
        private const string LibName = "libsion";

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_initialize();

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr sion_engine_create(int blockSize, int channels, int sampleRate);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_destroy(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_compile(IntPtr handle, byte[] mml, UIntPtr len);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_play(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_replay(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_stop(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_pause(IntPtr handle, int paused);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_render(IntPtr handle, float[] buffer, int frames);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_update(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_is_playing(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_is_finished(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern double sion_engine_position(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_repeat_count(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern UInt64 sion_engine_frames_rendered(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_has_error(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_set_volume(IntPtr handle, double volume);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_set_auto_stop(IntPtr handle, int enabled);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_clear_messages();

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_message_count();

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_message(int index, byte[] buffer, int capacity);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_message_src_pos(int index);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_version(byte[] buffer, int capacity);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_track_count(IntPtr handle);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_track_info(IntPtr handle, int index, out SionTrackInfo info);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_set_track_mute(IntPtr handle, int trackId, int mute);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_track_length_text(IntPtr handle, int trackId, StringBuilder buffer, int bufferLength);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sion_engine_set_sound_reference(
            IntPtr handle, byte[] id, UIntPtr idLength,
            float[] samples, int frames, int channels);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void sion_engine_clear_sound_references(IntPtr handle);
    }

    /// <summary>
    /// A SiON synthesizer instance (2048 frames, stereo, 44100 Hz).
    /// All native calls are serialised onto one worker thread — see the file
    /// header for why.
    /// </summary>
    public sealed class SionEngine : IDisposable
    {
        public const int BlockSize = 2048;
        public const int SampleRate = 44100;
        public const int Channels = 2;

        private static readonly object availableLock = new object();
        private static bool? available;

        private readonly object callLock = new object();
        private readonly object jobLock = new object();
        private readonly AutoResetEvent workSignal = new AutoResetEvent(false);
        private readonly AutoResetEvent doneSignal = new AutoResetEvent(false);
        private readonly Thread worker;
        private Action job;
        private Exception jobException;
        private bool shuttingDown;
        private bool disposed;
        private IntPtr handle = IntPtr.Zero;
        private float[] renderBuffer;
        private long renderFrameCount;

        /// <summary>True when libsion.dll exists and matches the process bitness.</summary>
        public static bool IsAvailable
        {
            get
            {
                lock (availableLock)
                {
                    if (available.HasValue) return available.Value;
                    try
                    {
                        byte[] buf = new byte[64];
                        SionNative.sion_engine_version(buf, buf.Length);
                        available = true;
                    }
                    catch (Exception)
                    {
                        available = false;
                    }
                    return available.Value;
                }
            }
        }

        public SionEngine()
        {
            if (!IsAvailable)
            {
                throw new InvalidOperationException(
                    "libsion.dll が見つからないか、実行ファイルのビット数と一致しません。");
            }

            worker = new Thread(WorkerProc);
            worker.IsBackground = true;
            worker.Name = "SiON engine";
            worker.Start();

            Run(delegate
            {
                handle = SionNative.sion_engine_create(BlockSize, Channels, SampleRate);
            });

            if (handle == IntPtr.Zero)
            {
                ShutdownWorker();
                throw new InvalidOperationException("SiON エンジンの初期化に失敗しました。");
            }
        }

        public static string Version
        {
            get
            {
                byte[] buf = new byte[128];
                int len = SionNative.sion_engine_version(buf, buf.Length);
                if (len <= 0) return "";
                return Encoding.UTF8.GetString(buf, 0, len);
            }
        }

        /// <summary>Compiles MML. Returns false when the source produced errors.</summary>
        public bool Compile(string mml)
        {
            if (mml == null) mml = "";
            byte[] bytes = Encoding.UTF8.GetBytes(mml);
            int ok = 0;
            Run(delegate
            {
                ok = SionNative.sion_engine_compile(handle, bytes, new UIntPtr((uint)bytes.Length));
            });
            return ok != 0;
        }

        public bool Play()
        {
            int ok = 0;
            Run(delegate { ok = SionNative.sion_engine_play(handle); });
            return ok != 0;
        }

        public bool CompileAndPlay(string mml)
        {
            if (!Compile(mml)) return false;
            return Play();
        }

        public void Stop()
        {
            Run(delegate { SionNative.sion_engine_stop(handle); });
        }

        public void Pause(bool paused)
        {
            Run(delegate { SionNative.sion_engine_pause(handle, paused ? 1 : 0); });
        }

        public void SetVolume(double volume)
        {
            Run(delegate { SionNative.sion_engine_set_volume(handle, volume); });
        }

        public void SetAutoStop(bool enabled)
        {
            Run(delegate { SionNative.sion_engine_set_auto_stop(handle, enabled ? 1 : 0); });
        }

        /// <summary>Current note length as MML fractions (e.g. "4.", "8").</summary>
        public string GetTrackLengthText(int trackId)
        {
            StringBuilder sb = new StringBuilder(64);
            Run(delegate { SionNative.sion_engine_track_length_text(handle, trackId, sb, sb.Capacity); });
            return sb.ToString();
        }

        public bool SetTrackMute(int trackId, bool mute)
        {
            if (handle == IntPtr.Zero) return false;
            int ok = 0;
            Run(delegate { ok = SionNative.sion_engine_set_track_mute(handle, trackId, mute ? 1 : 0); });
            return ok != 0;
        }

        public bool IsPlaying
        {
            get
            {
                int value = 0;
                Run(delegate { value = SionNative.sion_engine_is_playing(handle); });
                return value != 0;
            }
        }

        public bool IsFinished
        {
            get
            {
                int value = 1;
                Run(delegate { value = SionNative.sion_engine_is_finished(handle); });
                return value != 0;
            }
        }

        /// <summary>Completed passes of a `$` sequence on the longest-looped track.</summary>
        public int RepeatCount
        {
            get
            {
                int value = 0;
                Run(delegate { value = SionNative.sion_engine_repeat_count(handle); });
                return value;
            }
        }

        public double PositionBeats
        {
            get
            {
                double value = 0;
                Run(delegate { value = SionNative.sion_engine_position(handle); });
                return value;
            }
        }

        public long FramesRendered
        {
            get
            {
                UInt64 value = 0;
                Run(delegate { value = SionNative.sion_engine_frames_rendered(handle); });
                return (long)value;
            }
        }

        /// <summary>Messages (ERROR:/WARNING: lines) from the last compile.</summary>
        public string[] GetMessages()
        {
            string[] result = null;
            Run(delegate { result = ReadMessages(); });
            return result ?? new string[0];
        }

        /// <summary>UTF-16 source offsets parallel to <see cref="GetMessages"/> (-1 = unknown).</summary>
        public int[] GetMessagePositions()
        {
            int[] result = null;
            Run(delegate { result = ReadMessagePositions(); });
            return result ?? new int[0];
        }

        /// <summary>Live tracks (SiON channels) with their current module/note.</summary>
        public SionTrackInfo[] GetTracks()
        {
            SionTrackInfo[] result = null;
            Run(delegate
            {
                int count = SionNative.sion_engine_track_count(handle);
                if (count <= 0)
                {
                    result = new SionTrackInfo[0];
                    return;
                }
                SionTrackInfo[] list = new SionTrackInfo[count];
                int used = 0;
                for (int i = 0; i < count; i++)
                {
                    SionTrackInfo info;
                    if (SionNative.sion_engine_track_info(handle, i, out info) == 0) continue;
                    list[used++] = info;
                }
                if (used != count) Array.Resize(ref list, used);
                result = list;
            });
            return result ?? new SionTrackInfo[0];
        }

        /// <summary>
        /// Registers a decoded sample under its MML wave ID. Must be called
        /// before <see cref="Compile"/>: `#SAMPLER`/`#PCMWAVE` resolve IDs at
        /// compile time. Samples are interleaved stereo float at 44100 Hz.
        /// </summary>
        public bool SetSoundReference(string id, float[] samples, int frames)
        {
            if (string.IsNullOrEmpty(id) || samples == null || frames <= 0) return false;
            byte[] bytes = Encoding.UTF8.GetBytes(id);
            int ok = 0;
            Run(delegate
            {
                ok = SionNative.sion_engine_set_sound_reference(
                    handle, bytes, new UIntPtr((uint)bytes.Length), samples, frames, 2);
            });
            return ok != 0;
        }

        public void ClearSoundReferences()
        {
            Run(delegate { SionNative.sion_engine_clear_sound_references(handle); });
        }

        private static int[] ReadMessagePositions()
        {
            int count = SionNative.sion_engine_message_count();
            if (count <= 0) return new int[0];
            int[] list = new int[count];
            for (int i = 0; i < count; i++)
                list[i] = SionNative.sion_engine_message_src_pos(i);
            return list;
        }

        private static string[] ReadMessages()
        {
            int count = SionNative.sion_engine_message_count();
            if (count <= 0) return new string[0];

            string[] list = new string[count];
            byte[] buf = new byte[512];
            for (int i = 0; i < count; i++)
            {
                int len = SionNative.sion_engine_message(i, buf, buf.Length);
                if (len < 0) continue;
                if (len >= buf.Length)
                {
                    buf = new byte[len + 1];
                    len = SionNative.sion_engine_message(i, buf, buf.Length);
                    if (len < 0) continue;
                }
                list[i] = Encoding.UTF8.GetString(buf, 0, len);
            }
            return list;
        }

        /// <summary>
        /// Renders one block and, on the same worker round-trip, polls the
        /// playback state. Engine output is float; conversion clamps.
        /// </summary>
        public void Render(
            short[] buffer,
            int offset,
            int sampleCount,
            out bool playing,
            out int repeatCount)
        {
            playing = false;
            repeatCount = 0;
            if (buffer == null || sampleCount <= 0) return;
            int frames = sampleCount / 2;
            if (frames <= 0) return;

            float[] work = renderBuffer;
            if (work == null || work.Length < frames * 2)
            {
                work = new float[frames * 2];
                renderBuffer = work;
            }
            float[] target = work;

            bool isPlaying = false;
            int repeats = 0;
            // Silence when the engine was disposed between the sionMode check
            // and this call (the worker lambda then does not run).
            Array.Clear(target, 0, frames * 2);
            try
            {
                Run(delegate
                {
                    SionNative.sion_engine_render(handle, target, frames);
                    isPlaying = SionNative.sion_engine_is_playing(handle) != 0;
                    repeats = SionNative.sion_engine_repeat_count(handle);
                });
                playing = isPlaying;
                repeatCount = repeats;
                renderFrameCount += frames;
                for (int i = 0; i < frames * 2; i++)
                {
                    float v = target[i];
                    // Truncate like libSiON's own WAV writer (Rust `as i16`).
                    if (v > 1f) v = 1f;
                    else if (v < -1f) v = -1f;
                    int s = (int)(v * 32767.0f);
                    if (s > 32767) s = 32767;
                    else if (s < -32768) s = -32768;
                    buffer[offset + i] = (short)s;
                }
            }
            catch (Exception)
            {
                for (int i = 0; i < sampleCount; i++) buffer[offset + i] = 0;
            }
        }

        public void Render(short[] buffer, int offset, int sampleCount)
        {
            bool playing;
            int repeatCount;
            Render(buffer, offset, sampleCount, out playing, out repeatCount);
        }

        /// <summary>
        /// Renders interleaved stereo floats for offline export and polls the
        /// playback state in the same round-trip.
        /// </summary>
        public float[] RenderFloatBlock(
            int frames,
            out bool playing,
            out int repeatCount)
        {
            playing = false;
            repeatCount = 0;
            if (frames <= 0) return new float[0];

            float[] work = renderBuffer;
            if (work == null || work.Length < frames * 2)
            {
                work = new float[frames * 2];
                renderBuffer = work;
            }
            float[] target = work;
            bool isPlaying = false;
            int repeats = 0;
            Array.Clear(target, 0, frames * 2);
            Run(delegate
            {
                SionNative.sion_engine_render(handle, target, frames);
                isPlaying = SionNative.sion_engine_is_playing(handle) != 0;
                repeats = SionNative.sion_engine_repeat_count(handle);
            });
            playing = isPlaying;
            repeatCount = repeats;
            renderFrameCount += frames;
            return work;
        }

        /// <summary>True once the sequence ended and playback auto-stopped.</summary>
        public bool CheckFinished()
        {
            bool playing = false;
            Run(delegate { playing = SionNative.sion_engine_is_playing(handle) != 0; });
            return !playing;
        }

        /// <summary>Renders one block of interleaved stereo floats (frames * 2).</summary>
        public float[] RenderFloats(int frames)
        {
            if (frames <= 0) return new float[0];
            float[] work = renderBuffer;
            if (work == null || work.Length < frames * 2)
            {
                work = new float[frames * 2];
                renderBuffer = work;
            }
            float[] target = work;
            Run(delegate { SionNative.sion_engine_render(handle, target, frames); });
            renderFrameCount += frames;
            return work;
        }

        private void Run(Action action)
        {
            lock (callLock)
            {
                if (disposed) return;
                jobException = null;
                lock (jobLock) job = action;
                workSignal.Set();
                doneSignal.WaitOne();
                if (jobException != null)
                {
                    Exception ex = jobException;
                    jobException = null;
                    throw new InvalidOperationException("SiON engine call failed.", ex);
                }
            }
        }

        private void WorkerProc()
        {
            while (true)
            {
                workSignal.WaitOne();
                Action current;
                lock (jobLock)
                {
                    current = job;
                    job = null;
                    if (current == null && shuttingDown) break;
                }

                try
                {
                    if (current != null) current();
                }
                catch (Exception ex)
                {
                    jobException = ex;
                }
                doneSignal.Set();
            }

            if (handle != IntPtr.Zero)
            {
                try { SionNative.sion_engine_destroy(handle); }
                catch (Exception) { }
                handle = IntPtr.Zero;
            }
        }

        private void ShutdownWorker()
        {
            lock (jobLock)
            {
                shuttingDown = true;
                job = null;
            }
            workSignal.Set();
        }

        public void Dispose()
        {
            lock (callLock)
            {
                if (disposed) return;
                disposed = true;
                ShutdownWorker();
            }
            if (Thread.CurrentThread != worker)
            {
                try { worker.Join(3000); }
                catch (Exception) { }
            }
        }
    }

    /// <summary>Small helpers for SiON MML text.</summary>
    public static class SionMml
    {
        private static readonly Regex titleRegex = new Regex(
            @"#TITLE\s*\{([^}]*)\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string GetTitle(string mml)
        {
            if (string.IsNullOrEmpty(mml)) return "";
            Match m = titleRegex.Match(mml);
            if (!m.Success) return "";
            return m.Groups[1].Value.Trim();
        }

        /// <summary>
        /// Reads MML source: UTF-8 when the bytes are valid UTF-8, otherwise
        /// Shift_JIS (the encoding of the old SiON MML editor songs).
        /// </summary>
        public static string ReadText(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                return strict.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                try { return Encoding.GetEncoding(932).GetString(bytes); }
                catch (Exception) { return Encoding.UTF8.GetString(bytes); }
            }
        }

        public static void WriteText(string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
