// SiON MML sample support: `#SAMPLER` / `#PCMWAVE` reference samples by a
// wave ID (SiON's host API normally registers those IDs). mml2vgm loads
// them from disk instead, resolving each ID relative to the MML file (and
// common sample folders), decoding with NAudio, and registering the PCM
// with the engine before compilation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace mml2vgmIDEx64
{
    public static class SionSamples
    {
        private const int SampleRate = 44100;
        private const int MaxSeconds = 120;

        private static readonly Regex SampleCommand = new Regex(
            @"#(?:SAMPLER|PCMWAVE)\s*\d+\s*\{\s*""?([^"",}\s]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly string[] SubFolders =
            { "", "samples", "sample", "wave", "waves", "pcm" };

        private static readonly string[] Extensions =
            { "", ".wav", ".mp3", ".aiff", ".aif" };

        private class CachedSample
        {
            public DateTime Stamp;
            public long Length;
            public float[] Data;
            public int Frames;
        }

        private static readonly object cacheLock = new object();
        private static readonly Dictionary<string, CachedSample> cache =
            new Dictionary<string, CachedSample>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Loads every sample referenced by the MML and registers it with the
        /// engine. Missing/undecodable files are reported through <paramref name="log"/>
        /// and otherwise ignored (SiON leaves those channels silent).
        /// </summary>
        public static void Register(SionEngine engine, string mml, string workPath, Action<string> log)
        {
            if (engine == null || string.IsNullOrEmpty(mml)) return;

            List<string> ids = new List<string>();
            foreach (Match match in SampleCommand.Matches(mml))
            {
                string id = match.Groups[1].Value.Trim();
                if (id.Length == 0) continue;
                if (ids.Exists(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase))) continue;
                ids.Add(id);
            }

            foreach (string id in ids)
            {
                string path = Resolve(id, workPath);
                if (path == null)
                {
                    Report(log, "[SiON] sample '" + id + "' が見つかりません。");
                    continue;
                }

                try
                {
                    float[] data;
                    int frames;
                    if (!TryLoad(path, out data, out frames))
                    {
                        Report(log, "[SiON] sample '" + id + "' をデコードできません: " + Path.GetFileName(path));
                        continue;
                    }

                    if (!engine.SetSoundReference(id, data, frames))
                    {
                        Report(log, "[SiON] sample '" + id + "' をエンジンに登録できません。");
                        continue;
                    }

                    Report(log, string.Format(
                        "[SiON] sample '{0}' <- {1} ({2:0.00}s)",
                        id, Path.GetFileName(path), frames / (double)SampleRate));
                }
                catch (Exception ex)
                {
                    Report(log, "[SiON] sample '" + id + "' 読み込み失敗: " + ex.Message);
                }
            }
        }

        private static void Report(Action<string> log, string message)
        {
            if (log == null) return;
            try { log(message); } catch (Exception) { }
        }

        private static string Resolve(string id, string workPath)
        {
            id = id.Trim().Trim('"', '\'');
            if (id.Length == 0) return null;

            if (Path.IsPathRooted(id))
            {
                if (File.Exists(id)) return id;
                foreach (string ext in Extensions)
                {
                    if (ext.Length == 0) continue;
                    if (File.Exists(id + ext)) return id + ext;
                }
                return null;
            }

            List<string> roots = new List<string>();
            if (!string.IsNullOrEmpty(workPath)) roots.Add(workPath);
            try { roots.Add(Application.StartupPath); } catch (Exception) { }
            try { roots.Add(Path.Combine(Application.StartupPath, "samples")); } catch (Exception) { }

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                foreach (string sub in SubFolders)
                {
                    string dir = sub.Length == 0 ? root : Path.Combine(root, sub);
                    if (!Directory.Exists(dir)) continue;

                    foreach (string ext in Extensions)
                    {
                        string candidate = Path.Combine(dir, id + ext);
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }

            return null;
        }

        private static bool TryLoad(string path, out float[] data, out int frames)
        {
            data = null;
            frames = 0;

            FileInfo info = new FileInfo(path);
            lock (cacheLock)
            {
                CachedSample cached;
                if (cache.TryGetValue(path, out cached)
                    && cached.Stamp == info.LastWriteTimeUtc
                    && cached.Length == info.Length)
                {
                    data = cached.Data;
                    frames = cached.Frames;
                    return frames > 0;
                }
            }

            using (AudioFileReader reader = new AudioFileReader(path))
            {
                ISampleProvider provider = reader;
                if (provider.WaveFormat.SampleRate != SampleRate)
                {
                    provider = new WdlResamplingSampleProvider(provider, SampleRate);
                }

                int channels = provider.WaveFormat.Channels;
                if (channels < 1) return false;

                int maxFrames = SampleRate * MaxSeconds;
                List<float> stereo = new List<float>();
                float[] buffer = new float[4096 * channels];

                int read;
                while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
                {
                    int availableFrames = read / channels;
                    for (int f = 0; f < availableFrames; f++)
                    {
                        int index = f * channels;
                        float left = buffer[index];
                        float right = channels > 1 ? buffer[index + 1] : left;
                        stereo.Add(left);
                        stereo.Add(right);
                        if (stereo.Count / 2 >= maxFrames) break;
                    }
                    if (stereo.Count / 2 >= maxFrames) break;
                }

                frames = stereo.Count / 2;
                if (frames <= 0) return false;
                data = stereo.ToArray();
            }

            lock (cacheLock)
            {
                cache[path] = new CachedSample
                {
                    Stamp = info.LastWriteTimeUtc,
                    Length = info.Length,
                    Data = data,
                    Frames = frames
                };
            }

            return frames > 0;
        }
    }
}
