using System.IO;

namespace GameFuse
{
    /// <summary>One game file that GameFuseFiles.Download gave back: in memory, and also on the device
    /// when it was asked to keep a copy there.</summary>
    public class GameFuseFile
    {
        private byte[] bytes;

        internal GameFuseFile(string path, byte[] bytes, string localPath, bool fromDevice)
        {
            Path = path;
            this.bytes = bytes;
            LocalPath = localPath;
            FromDevice = fromDevice;
        }

        /// <summary>The name the file was asked for, such as "maps/forest.png".</summary>
        public string Path { get; }

        /// <summary>Where the copy on the device is. Null when the file was not saved on the device
        /// (saveToDevice was false, or the device could not store it).</summary>
        public string LocalPath { get; }

        /// <summary>True when the copy already on the device was used, because it is still the newest
        /// or because GameFuse could not be reached.</summary>
        public bool FromDevice { get; }

        /// <summary>The file's content. When the copy on the device was used, it is read from there the
        /// first time this is asked for; a big file you only open from LocalPath never fills memory.</summary>
        public byte[] Bytes
        {
            get
            {
                if (bytes == null && LocalPath != null) bytes = File.ReadAllBytes(LocalPath);
                return bytes;
            }
        }
    }
}
