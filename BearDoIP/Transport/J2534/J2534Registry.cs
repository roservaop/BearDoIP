using Microsoft.Win32;

namespace BearDoIP.Transport.J2534;

/// <summary>Finds installed J2534 Pass-Thru drivers (KTS 560, SDConnect, …) in the registry.</summary>
public static class J2534Registry
{
    public readonly record struct Device(string Name, string DllPath);

    public static List<Device> List()
    {
        var list = new List<Device>();
        // J2534-1 v04.04 publishes drivers under PassThruSupport.04.04
        foreach (var root in new[]
                 {
                     @"SOFTWARE\PassThruSupport.04.04",
                     @"SOFTWARE\WOW6432Node\PassThruSupport.04.04",
                 })
        {
            using var key = Registry.LocalMachine.OpenSubKey(root);
            if (key == null) continue;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var dk = key.OpenSubKey(sub);
                if (dk == null) continue;
                var name = dk.GetValue("Name") as string ?? sub;
                var dll = dk.GetValue("FunctionLibrary") as string;
                if (!string.IsNullOrWhiteSpace(dll))
                    list.Add(new Device(name, dll!));
            }
        }
        // A 32-bit process sees the WOW6432Node view under both paths → remove duplicates.
        return list.GroupBy(d => (d.Name.ToUpperInvariant(), d.DllPath.ToUpperInvariant()))
                   .Select(g => g.First()).ToList();
    }
}
