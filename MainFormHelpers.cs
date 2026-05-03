using System.Drawing;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Xml.Linq;

namespace ps3_Phyre_texture;

internal static partial class MainFormHelpers
{
    private static IEnumerable<string> EnumerateTextureFiles(string folder, SearchOption searchOption)
    {
        foreach (var path in Directory.EnumerateFiles(folder, "*", searchOption))
        {
            if (path.EndsWith(".dds.phyre", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png.phyre", StringComparison.OrdinalIgnoreCase))
                yield return path;
        }
    }
}