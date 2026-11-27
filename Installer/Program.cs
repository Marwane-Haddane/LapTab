using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("LapTab Setup")]
[assembly: AssemblyProduct("LapTab")]
[assembly: AssemblyVersion(Installer.Version + ".0")]
[assembly: AssemblyFileVersion(Installer.Version + ".0")]

internal static class Installer
{
    internal const string Version = "0.1.2";
    private const string Payload = "LapTab.Portable.zip";

    [STAThread]
    private static void Main()
    {
        try
        {
            var target = Install();
            var shortcutLocation = CreateLaunchShortcut(target,
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            if (shortcutLocation != null)
            {
                MessageBox.Show("LapTab is installed. Open it from your " + shortcutLocation + ".",
                    "LapTab Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (MessageBox.Show("LapTab is installed. Windows blocked shortcut creation.\r\n\r\n"
                + target + "\r\n\r\nOpen LapTab now?", "LapTab Setup", MessageBoxButtons.YesNo,
                MessageBoxIcon.Information) == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(target) { WorkingDirectory = Path.GetDirectoryName(target) }); }
                catch (Exception error)
                {
                    MessageBox.Show("LapTab is installed. Windows could not open it.\r\n\r\n" + error.Message,
                        "LapTab Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
        catch (Exception error)
        {
            MessageBox.Show("LapTab Setup could not finish.\r\n\r\n" + error.Message, "LapTab Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string Install()
    {
        if (!Environment.Is64BitOperatingSystem) throw new PlatformNotSupportedException("LapTab requires 64-bit Windows.");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Directory.Exists(local)) throw new DirectoryNotFoundException("Windows could not find your local app folder.");
        var programs = Directory.CreateDirectory(Path.Combine(local, "Programs", "LapTab")).FullName;
        using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(Payload))
        using (var sha = SHA256.Create())
        {
            if (payload == null) throw new InvalidDataException("The setup file is missing its LapTab package.");
            var fingerprint = BitConverter.ToString(sha.ComputeHash(payload), 0, 6).Replace("-", "").ToLowerInvariant();
            var versionFolder = Path.Combine(programs, Version + "-" + fingerprint);
            if (!File.Exists(Path.Combine(versionFolder, "LapTab.exe")))
            {
                var staging = Path.Combine(programs, ".setup-" + Guid.NewGuid().ToString("N"));
                try
                {
                    payload.Position = 0;
                    Extract(payload, staging);
                    if (!File.Exists(Path.Combine(staging, "LapTab.exe")) || !File.Exists(Path.Combine(staging, "LapTab.Speech.exe")))
                        throw new InvalidDataException("The setup file is incomplete.");
                    Directory.Move(staging, versionFolder);
                }
                finally
                {
                    if (Directory.Exists(staging)) Directory.Delete(staging, true);
                }
            }
            return Path.Combine(versionFolder, "LapTab.exe");
        }
    }

    private static void Extract(Stream payload, string destination)
    {
        var root = Directory.CreateDirectory(destination).FullName + Path.DirectorySeparatorChar;
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Read, true))
        {
            foreach (var entry in archive.Entries)
            {
                var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("An unexpected path was found in the app package.");
                if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var input = entry.Open())
                using (var output = File.Open(path, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
            }
        }
    }

    private static string CreateLaunchShortcut(string target, string desktop, string programs)
    {
        if (TryCreateShortcut(desktop, target)) return "Desktop";
        return TryCreateShortcut(programs, target) ? "Start menu" : null;
    }

    private static bool TryCreateShortcut(string folder, string target)
    {
        if (!Directory.Exists(folder)) return false;
        try
        {
            CreateShortcut(Path.Combine(folder, "LapTab.lnk"), target);
            return true;
        }
        catch (COMException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void CreateShortcut(string path, string target)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target));
            link.SetDescription("LapTab for Windows");
            link.SetIconLocation(target, 0);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
        void GetIDList(out IntPtr itemIdList);
        void SetIDList(IntPtr itemIdList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out ushort hotkey);
        void SetHotkey(ushort hotkey);
        void GetShowCmd(out int showCommand);
        void SetShowCmd(int showCommand);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
