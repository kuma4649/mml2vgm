using System;
using System.Collections.Generic;
using System.IO;

namespace mml2vgmIDEx64
{
    /// <summary>
    /// Caches the immediate children of a directory. The cache is refreshed
    /// when the directory timestamp changes, so repeatedly opening files or
    /// switching tabs in the same folder does not re-enumerate the tree.
    /// </summary>
    internal static class FolderTreeCache
    {
        private sealed class Entry
        {
            public DateTime StampUtc;
            public string[] Directories;
            public string[] Files;
        }

        private static readonly Dictionary<string, Entry> cache =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object lockObj = new object();

        public static void GetEntries(string path, out string[] directories, out string[] files)
        {
            if (string.IsNullOrEmpty(path))
            {
                directories = new string[0];
                files = new string[0];
                return;
            }

            path = Normalize(path);
            DateTime stamp;
            try { stamp = Directory.GetLastWriteTimeUtc(path); }
            catch { stamp = DateTime.MinValue; }

            lock (lockObj)
            {
                Entry entry;
                if (cache.TryGetValue(path, out entry) && entry.StampUtc == stamp)
                {
                    directories = entry.Directories;
                    files = entry.Files;
                    return;
                }

                directories = Directory.GetDirectories(path);
                files = Directory.GetFiles(path);
                cache[path] = new Entry
                {
                    StampUtc = stamp,
                    Directories = directories,
                    Files = files
                };
            }
        }

        public static void InvalidateAll()
        {
            lock (lockObj) cache.Clear();
        }

        private static string Normalize(string path)
        {
            path = Path.GetFullPath(path);
            if (path.Length > 3)
                path = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return path;
        }
    }
}
