using System;
using System.Linq;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public static class PerformanceScope
    {
        // Filter requests at the application boundary. Recovery deliberately
        // does not use this filter: older changes still need their originals.
        public static Preferences ForSession(Preferences source)
        {
            if (source == null) throw new ArgumentNullException("source");
            var json = new JavaScriptSerializer();
            var result = json.Deserialize<Preferences>(json.Serialize(source));
            result.Normalize();
            result.ClearClipboard = false;
            result.SuspendExplorer = false;
            result.GameDesktop = false;
            result.Services.RemoveAll(name => !TweakCatalog.Options.Any(t => t.ServiceName != null && String.Equals(t.ServiceName, name, StringComparison.OrdinalIgnoreCase)));
            result.WindowsSettings.RemoveAll(id => WindowsSettingsCatalog.FindActive(id) == null);
            result.GamingPowerTweaks.RemoveAll(id => !GamingPowerCatalog.Options.Any(t => t.Id == id));
            return result;
        }
    }
}
