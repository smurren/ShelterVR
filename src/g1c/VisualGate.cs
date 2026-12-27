namespace ShelterVR.G1B
{
    internal static class VisualGate
    {
        internal static bool IsClear(bool managerActive, float opacity, bool fadingToColor, float delay,
            bool ignoreFrame, int tutorials, bool saveOverlay, float menuAlpha)
        {
            return Blocker(managerActive, opacity, fadingToColor, delay, ignoreFrame, tutorials,
                saveOverlay, menuAlpha) == null;
        }

        internal static string Blocker(bool managerActive, float opacity, bool fadingToColor, float delay,
            bool ignoreFrame, int tutorials, bool saveOverlay, float menuAlpha)
        {
            // Match the previous gate's requirements and identify the failing condition.
            if (!managerActive) return "waiting for stock fade manager";
            if (opacity != 0f || fadingToColor || delay != 0f || ignoreFrame) return "waiting for stock fade";
            if (saveOverlay) return "waiting for save/loading overlay";
            if (menuAlpha != 0f) return "waiting for menu fade";
            if (tutorials < 0) return "waiting for known tutorial state";
            if (tutorials > 0) return "waiting for tutorial overlay";
            return null;
        }
    }
}
