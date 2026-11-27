using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;

[assembly: AssemblyTitle("LapTab Setup")]
[assembly: AssemblyProduct("LapTab")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

internal static class Installer
{
    private const string Payload = "LapTab.Portable.zip";

    [STAThread]
    private static void Main()
    {
        try
        {
            Install();
            MessageBox.Show("LapTab is installed. Open it with the new LapTab shortcut on your Desktop.",
                "LapTab Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error)
        {
            MessageBox.Show("LapTab Setup could not finish.\r\n\r\n" + error.Message, "LapTab Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void Install()
    {
        if (!Environment.Is64BitOperatingSystem) throw new PlatformNotSupportedException("LapTab requires 64-bit Windows.");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!Directory.Exists(desktop)) throw new DirectoryNotFoundException("Windows could not find your Desktop folder.");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Directory.Exists(local)) throw new DirectoryNotFoundException("Windows could not find your local app folder.");
        var programs = Directory.CreateDirectory(Path.Combine(local, "Programs", "LapTab")).FullName;
        using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(Payload))
        using (var sha = SHA256.Create())
        {
            if (payload == null) throw new InvalidDataException("The setup file is missing its LapTab package.");
            var fingerprint = BitConverter.ToString(sha.ComputeHash(payload), 0, 6).Replace("-", "").ToLowerInvariant();
            var versionFolder = Path.Combine(programs, "0.1.0-" + fingerprint);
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
            CreateShortcut(Path.Combine(desktop, "LapTab.lnk"), Path.Combine(versionFolder, "LapTab.exe"));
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

    private static void CreateShortcut(string path, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell", true);
        dynamic shell = Activator.CreateInstance(type);
        dynamic shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(path);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = Path.GetDirectoryName(target);
            shortcut.Description = "LapTab for Windows";
            shortcut.Save();
        }
        finally
        {
            if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
