namespace MS2133Studio
{
    // Non-bootable, in-memory data for offline tests and screenshots only.
    // This file is never compiled into the application.
    internal static class SampleContainer
    {
        public static byte[] Create(byte[] edid, bool patchable)
        {
            byte[] image = new byte[Ms2133FirmwareEngine.ContainerSize + 1];
            image[image.Length - 1] = 0xAB; // Tail sentinel outside the boot container
            new byte[] { 0x3c, 0xc3, 0x80, 0, 0xff, 0xff, 0xff, 0xff, 0x80, 0, 0, 2 }.CopyTo(image, 0);
            new byte[] { 8, 3, 65, 0, 66, 0, 67, 0 }.CopyTo(image, 0x60);
            edid.CopyTo(image, 0x100);
            if (patchable)
            {
                // Minimal parser signatures for the standard-mode path; no operational firmware.
                new byte[] { 9, 2, 17, 0, 5, 1, 0, 128, 64, 8, 11, 0, 2, 14, 3, 0, 2 }.CopyTo(image, 0x300);
                int bank = Ms2133FirmwareEngine.Bank2FileBase;
                new byte[] { 0x90, 0xF0, 0x4C, 0xE0, 0x44, 1, 0xF0, 0xE5, 0x30, 0xB4, 3, 10, 0x90, 0x1C, 0xBA }.CopyTo(image, bank);
                new byte[] { 0xE5, 0x30, 0xB4, 1, 8, 0xA2, 0xAF, 0xE4, 0x33, 0x90, 0, 0, 0x12, 0, 0 }.CopyTo(image, bank + 32);
                for (int i = bank + 0x7000; i < bank + 0x8000; i++) image[i] = 0xff;
            }
            Ms2133FirmwareEngine.FixChecksums(image);
            return image;
        }
    }
}
