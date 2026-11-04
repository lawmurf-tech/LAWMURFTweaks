using System;

namespace LawmurfTweaks
{
    public static class InputTweakRules
    {
        // Keep enabled accessibility features and all timing/feedback preferences intact.
        public static uint[] AccessibilityShortcutValues(uint[] state)
        {
            if (state == null) throw new ArgumentNullException("state");
            if ((state.Length != 2 && state.Length != 6) || state[0] != state.Length * 4)
                throw new ArgumentException("Invalid accessibility state.", "state");
            if ((state[1] & 1u) != 0 || (state[1] & 12u) == 0) return null;
            var applied = (uint[])state.Clone();
            applied[1] &= ~12u;
            return applied;
        }

        // SPI_GETMOUSE returns two thresholds and an acceleration mode, not pointer speed.
        public static int[] MouseAccelerationValues(int[] state)
        {
            if (state == null) throw new ArgumentNullException("state");
            if (state.Length != 3) throw new ArgumentException("Invalid mouse state.", "state");
            if (state[2] == 0) return null;
            var applied = (int[])state.Clone();
            applied[2] = 0;
            return applied;
        }
    }
}
