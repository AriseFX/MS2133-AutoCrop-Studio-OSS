using System;
using System.IO;

namespace MS2133Studio
{
    internal static class BundledFirmware
    {
        internal const string Label = "内置固件  ·  AutoCap  1A07170E";
        internal const string Sha256 = "1f83e8b5f3b40530c3bd27a9f88f01e8340d6e0bd65140c0a641c041052895b4";

        // Each generation starts with a fresh copy, independent of the working directory.
        internal static byte[] Load()
        {
            using (var stream = typeof(BundledFirmware).Assembly.GetManifestResourceStream("MS2133.AutoCap.bin"))
            {
                if (stream == null || stream.Length != Ms2133FirmwareEngine.ContainerSize)
                    throw new InvalidDataException("内置固件缺失或长度异常，请重新下载程序。");
                using (var reader = new BinaryReader(stream))
                {
                    var bytes = reader.ReadBytes(Ms2133FirmwareEngine.ContainerSize);
                    if (!string.Equals(Ms2133HidBackend.ComputeSha256Hex(bytes), Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("内置固件校验失败，请重新下载程序。");
                    return bytes;
                }
            }
        }
    }
}
