using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Viewer.App;

namespace Viewer.Smoke;

internal static partial class Program
{
    // Run explicitly on an interactive Windows account without a MoaView registration.
    // No file is invoked, no user choice is made, and the default test suite never runs this.
    private static int VerifyShellRegistration(string exe)
    {
        var user = Registry.CurrentUser;
        var service = new FileAssociations(user, exe, FileAssociations.NotifyWindows);
        string[] types = [".jpg", ".mp4"];
        string[] tracked = [FileAssociations.Applications, FileAssociations.Capabilities, @"Software\MoaView",
            .. types.SelectMany(t => new[] { @"Software\Classes\" + t, @"Software\Classes\" + t + @"\OpenWithProgids",
                @"Software\Classes\" + FileAssociations.ProgId(t) })];
        bool keyExists(string path) { using var key = user.OpenSubKey(path); return key != null; }
        string? choice(string type)
        {
            using var key = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + type + @"\UserChoice");
            return key?.GetValue("ProgId") as string;
        }
        bool[] baseline = tracked.Select(keyExists).ToArray();
        string?[] choices = types.Select(choice).ToArray();
        string?[] current = types.Select(WindowsDefault).ToArray();
        bool clean = false;
        try
        {
            Check(File.Exists(service.Executable) && service.Read().Executable == null &&
                !keyExists(FileAssociations.Applications) && !keyExists(FileAssociations.Capabilities) &&
                types.All(t => !OfferedByShell(t)) && current.All(c => !string.IsNullOrEmpty(c)),
                "Shell preflight: no prior MoaView, existing JPG and MP4 defaults");
            service.Apply(types);
            clean = true;
            foreach (string type in types)
            {
                Check(SpinWait.SpinUntil(() => OfferedByShell(type), 4500), "Windows Open With enumerates MoaView for " + type);
                Console.WriteLine("Recommended " + type + " = " + OfferedByShell(type, 1));
            }
            Check(types.Select(choice).SequenceEqual(choices) && types.Select(WindowsDefault).SequenceEqual(current),
                "Both chosen and effective defaults unchanged while registered");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (clean)
            {
                service.Apply([]);
                Check(tracked.Select(keyExists).SequenceEqual(baseline) && service.Read().Executable == null,
                    "Temporary user registration removed and original key presence restored");
                Check(types.Select(choice).SequenceEqual(choices) && types.Select(WindowsDefault).SequenceEqual(current),
                    "Windows defaults unchanged after cleanup");
                foreach (string type in types)
                    Check(SpinWait.SpinUntil(() => !OfferedByShell(type), 5000), "Temporary Open With entry removed for " + type);
            }
        }
        return 0;
    }

    private static string? WindowsDefault(string extension)
    {
        uint length = 2048;
        var value = new StringBuilder((int)length);
        // ASSOCSTR_PROGID queries the effective user default, including packaged apps.
        return AssocQueryString(0, 20, extension, null, value, ref length) == 0 ? value.ToString() : null;
    }

    private static bool OfferedByShell(string extension, uint filter = 0)
    {
        Marshal.ThrowExceptionForHR(SHAssocEnumHandlers(extension, filter, out var items));
        try
        {
            while (items.Next(1, out var entry, out uint fetched) == 0 && fetched == 1)
            {
                try
                {
                    if (entry.GetName(out var name) == 0 && name != null && name.Contains("MoaView", StringComparison.OrdinalIgnoreCase))
                        return true;
                    if (entry.GetUIName(out var caption) == 0 && string.Equals(caption, "MoaView", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                finally { Marshal.FinalReleaseComObject(entry); }
            }
            return false;
        }
        finally { Marshal.FinalReleaseComObject(items); }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint str, string assoc, string? extra, StringBuilder buffer, ref uint length);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHAssocEnumHandlers(string extension, uint flags, out IEnumAssocHandlers handlers);

    [ComImport, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumAssocHandlers
    {
        [PreserveSig] int Next(uint count, out IAssocHandler handler, out uint fetched);
    }

    [ComImport, Guid("F04061AC-1659-4a3f-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAssocHandler
    {
        [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
}
