using System;

namespace ShelterVR.G1B
{
    internal static class WindowSizing
    {
        // Leave room for window borders and the title bar. Preserve the desktop aspect when shrinking.
        internal static void Fit(int availableWidth, int availableHeight, out int width, out int height)
        {
            int roomWidth = Math.Max(1, availableWidth);
            int roomHeight = Math.Max(1, availableHeight);
            width = Math.Min(1920, roomWidth);
            height = Math.Max(1, width * 1080 / 1920);
            if (height > roomHeight)
            {
                height = roomHeight;
                width = Math.Max(1, height * 1920 / 1080);
            }
        }

        internal static int ContainedOrigin(int origin, int extent, int minimum, int maximum)
        {
            return Math.Max(minimum, Math.Min(origin, maximum - extent));
        }
    }
}
