using System.Diagnostics;

namespace MarkdownMini.Util;

/// <summary>Shows a file in the platform's file manager, selected where the platform allows it.</summary>
public static class FileReveal
{
    /// <summary>The menu label for <see cref="Reveal"/> on this platform.</summary>
    public static string Label =>
        OperatingSystem.IsWindows() ? "Open in Explorer"
        : OperatingSystem.IsMacOS() ? "Reveal in Finder"
        : "Open Containing Folder";

    public static void Reveal(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                // explorer parses its own command line; this is the form it accepts for paths with spaces.
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
            else if (OperatingSystem.IsMacOS())
                Start("open", "-R", path).Dispose();
            else
                _ = Task.Run(() => RevealOnLinux(path));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No file manager to hand it to; nothing useful to report.
        }
    }

    /// <summary>
    /// Asks the desktop's file manager to select the file (the freedesktop <c>FileManager1</c> D-Bus interface, which
    /// Nautilus, Dolphin, Nemo, Thunar and others implement); failing that, opens the folder.
    /// </summary>
    private static void RevealOnLinux(string path)
    {
        try
        {
            using var dbus = Start("dbus-send", "--session", "--print-reply", "--dest=org.freedesktop.FileManager1",
                "--type=method_call", "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems",
                $"array:string:{new Uri(path).AbsoluteUri}", "string:");
            if (dbus.WaitForExit(5000) && dbus.ExitCode == 0) return;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
        try
        {
            Start("xdg-open", Path.GetDirectoryName(path)!).Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    private static Process Start(string file, params string[] arguments)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info)!;
    }
}
