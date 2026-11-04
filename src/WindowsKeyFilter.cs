using System.Collections.Generic;

namespace LawmurfTweaks
{
    // Pair a blocked press with its release even if focus/boost state changes.
    public sealed class WindowsKeyFilter
    {
        private readonly HashSet<int> suppressed = new HashSet<int>();
        public bool ShouldBlock(int key, int message, bool blockNow)
        {
            if (key != 0x5B && key != 0x5C) return false;
            if (message == 0x100 || message == 0x104)
            {
                if (blockNow || suppressed.Contains(key)) { suppressed.Add(key); return true; }
                return false;
            }
            if (message == 0x101 || message == 0x105) return suppressed.Remove(key);
            return false;
        }
    }
}
