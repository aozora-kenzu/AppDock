using AppDock.Core.Models;

namespace AppDock.Core.Services;

// Menjaga mutual exclusivity antara ForceSmoothAnimations & ReducedMotion serta menentukan status efektif animasi UI
public static class AnimationPolicyHelper
{
    public static void Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ReducedMotion && settings.ForceSmoothAnimations)
        {
            settings.ForceSmoothAnimations = false;
        }
    }

    public static (bool ForceSmoothAnimations, bool ReducedMotion) ApplyForceSmoothToggle(bool forceSmooth, bool currentReducedMotion)
    {
        return forceSmooth ? (true, false) : (false, currentReducedMotion);
    }

    public static (bool ForceSmoothAnimations, bool ReducedMotion) ApplyReducedMotionToggle(bool reducedMotion, bool currentForceSmooth)
    {
        return reducedMotion ? (false, true) : (currentForceSmooth, false);
    }

    public static bool ShouldEnableAnimations(bool forceSmoothAnimations, bool reducedMotion, bool osAnimationsEnabled)
    {
        if (reducedMotion)
        {
            return false;
        }

        if (forceSmoothAnimations)
        {
            return true;
        }

        return osAnimationsEnabled;
    }
}
