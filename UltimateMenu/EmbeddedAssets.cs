// Reads packaged resources from the plugin assembly.

using System.IO;
using System.IO.Compression;

namespace UltimateMenu
{
    internal static class EmbeddedAssets
    {
        // Opens an embedded compressed resource for the caller to read.
        internal static Stream? OpenPacked(string name)
        {
            var stream = typeof(EmbeddedAssets).Assembly.GetManifestResourceStream(name + ".gz");
            return stream == null ? null : new GZipStream(stream, CompressionMode.Decompress);
        }
    }
}
