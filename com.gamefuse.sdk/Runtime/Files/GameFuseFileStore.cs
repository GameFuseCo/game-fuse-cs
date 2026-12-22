using System;
using System.IO;

namespace GameFuse
{
    /// <summary>The copies of one game's files kept on the device. Files are in
    /// {root}/{game id}/{path}; the version (etag) of each and files still being written are in
    /// {root}/{game id}.info/, so the first folder holds only whole files.</summary>
    internal class GameFuseFileStore
    {
        private readonly string filesFolder;
        private readonly string infoFolder;

        public GameFuseFileStore(string root, string gameId)
        {
            if (string.IsNullOrEmpty(root)) return;
            filesFolder = Path.GetFullPath(Path.Combine(root, gameId));
            infoFolder = filesFolder + ".info";
        }

        /// <summary>False when there is no folder to store in.</summary>
        public bool Usable { get { return filesFolder != null; } }

        /// <summary>Where the copy of this file is (or would be) on the device.</summary>
        public string LocalPath(string path)
        {
            return Inside(filesFolder, path, "");
        }

        public bool Has(string path)
        {
            return Usable && File.Exists(LocalPath(path));
        }

        /// <summary>The version of the stored copy, or null when none is known.</summary>
        public string ETag(string path)
        {
            try
            {
                if (!Has(path)) return null;
                var file = Inside(infoFolder, path, ".etag");
                if (!File.Exists(file)) return null;
                var etag = File.ReadAllText(file).Trim();
                return etag.Length == 0 ? null : etag;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>Stores the file: written whole to a temporary file first, then moved into place,
        /// so a crash never leaves half a file under the real name.</summary>
        public string Save(string path, byte[] bytes, string etag)
        {
            var target = LocalPath(path);
            var etagFile = Inside(infoFolder, path, ".etag");
            var temp = Inside(infoFolder, path, ".part-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            Directory.CreateDirectory(Path.GetDirectoryName(temp));
            try
            {
                File.WriteAllBytes(temp, bytes);
                // The old version goes first: a file with no version is only downloaded again,
                // while a new version next to an old file would keep the old file forever.
                if (File.Exists(etagFile)) File.Delete(etagFile);
                if (File.Exists(target)) File.Delete(target);
                File.Move(temp, target);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
            if (!string.IsNullOrEmpty(etag))
            {
                try { File.WriteAllText(etagFile, etag); } catch { }
            }
            return target;
        }

        /// <summary>Removes the copy of one file. True when there was one.</summary>
        public bool Delete(string path)
        {
            if (!Usable) return false;
            var target = LocalPath(path);
            var etagFile = Inside(infoFolder, path, ".etag");
            if (File.Exists(etagFile)) File.Delete(etagFile);
            if (!File.Exists(target)) return false;
            File.Delete(target);
            return true;
        }

        /// <summary>Removes every copy of this game's files.</summary>
        public void Clear()
        {
            if (!Usable) return;
            if (Directory.Exists(infoFolder)) Directory.Delete(infoFolder, true);
            if (Directory.Exists(filesFolder)) Directory.Delete(filesFolder, true);
        }

        // The path was checked by GameFuseFileDownloader.CheckPath already; this is a second lock on
        // the same door, and it also catches names that only escape on one system (like "C:x" on Windows).
        private static string Inside(string folder, string path, string suffix)
        {
            if (folder == null) throw new InvalidOperationException("There is no folder on this device to keep game files in.");
            var full = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar) + suffix));
            if (!full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new ArgumentException("The game file name '" + path + "' cannot be stored on this device.", "path");
            return full;
        }
    }
}
