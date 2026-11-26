using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace MarkdownMini.Util;

/// <summary>
/// Per-user (HKCU, no admin) Explorer integration for .md files: the file association and the "New" menu entry.
/// State is always read back from the registry, never cached, so the Settings toggles show the truth.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsShellIntegration
{
    public const string ProgId = "MarkdownMini.md";
    private const string Ext = ".md";
    private const string BackupValue = "MarkdownMini_backup";
    private const string TypeName = "Markdown Document";

    private readonly string _userClasses;   // HKCU\Software\Classes (or a test key)
    private readonly string _machineClasses; // HKLM\Software\Classes, read-only fallback
    private readonly string _fileExts;      // HKCU\...\Explorer\FileExts (holds the UserChoice)
    private readonly RegistryKey _userRoot;
    private readonly RegistryKey _machineRoot;
    private readonly string _exePath;

    public static WindowsShellIntegration Default { get; } = new(
        Registry.CurrentUser, @"Software\Classes",
        Registry.LocalMachine, @"Software\Classes",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts",
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MarkdownMini.exe"));

    public WindowsShellIntegration(RegistryKey userRoot, string userClasses, RegistryKey machineRoot, string machineClasses, string fileExts, string exePath)
    {
        _userRoot = userRoot;
        _userClasses = userClasses;
        _machineRoot = machineRoot;
        _machineClasses = machineClasses;
        _fileExts = fileExts;
        _exePath = exePath;
    }

    public string ExePath => _exePath;
    private string OpenCommand => $"\"{_exePath}\" \"%1\"";

    // ---- Association --------------------------------------------------------------------------

    /// <summary>True when double-clicking a .md file opens it with this exe.</summary>
    public bool IsAssociated => ReadString(_userRoot, $@"{_userClasses}\{ProgId}\shell\open\command") == OpenCommand
                                && EffectiveProgId() == ProgId;

    /// <summary>True when the user picked another app in Windows' "Open with" (which apps can't override).</summary>
    public bool UserChoiceBlocksAssociation => UserChoiceProgId() is { } choice && choice != ProgId;

    public void SetAssociated(bool on)
    {
        if (on)
        {
            RegisterProgId();
            using var ext = _userRoot.CreateSubKey($@"{_userClasses}\{Ext}");
            if (ext.GetValue(null) is string previous && previous != ProgId)
                ext.SetValue(BackupValue, previous);
            ext.SetValue(null, ProgId);
            using var openWith = ext.CreateSubKey("OpenWithProgids");
            openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        else
        {
            using (var ext = _userRoot.OpenSubKey($@"{_userClasses}\{Ext}", writable: true))
            {
                if (ext is not null)
                {
                    if (ext.GetValue(null) as string == ProgId)
                    {
                        if (ext.GetValue(BackupValue) is string backup && backup.Length > 0) ext.SetValue(null, backup);
                        else ext.DeleteValue("", throwOnMissingValue: false);
                    }
                    ext.DeleteValue(BackupValue, throwOnMissingValue: false);
                    using var openWith = ext.OpenSubKey("OpenWithProgids", writable: true);
                    openWith?.DeleteValue(ProgId, throwOnMissingValue: false);
                }
            }
            // A UserChoice pointing at our removed ProgId would leave .md files with no working handler.
            if (UserChoiceProgId() == ProgId)
                TryDeleteTree(_userRoot, $@"{_fileExts}\{Ext}\UserChoice");
            TryDeleteTree(_userRoot, $@"{_userClasses}\{ProgId}");
        }
        NotifyShell();
    }

    // ---- Explorer "New" menu -----------------------------------------------------------------

    /// <summary>True when Explorer's right-click New menu has a Markdown entry.</summary>
    public bool IsNewMenuEnabled
    {
        get
        {
            using var key = _userRoot.OpenSubKey($@"{_userClasses}\{Ext}\ShellNew");
            // Explorer names the entry after the .md file type, so it only shows if that type exists.
            return key?.GetValue("NullFile") is not null && EffectiveClassExists();
        }
    }

    public void SetNewMenu(bool on)
    {
        if (on)
        {
            using (var shellNew = _userRoot.CreateSubKey($@"{_userClasses}\{Ext}\ShellNew"))
                shellNew.SetValue("NullFile", "");
            if (!EffectiveClassExists())
            {
                // No app has given .md a file type, so Explorer would have nothing to name the entry: supply ours.
                RegisterProgId();
                using var ext = _userRoot.CreateSubKey($@"{_userClasses}\{Ext}");
                ext.SetValue(null, ProgId);
            }
        }
        else
        {
            TryDeleteTree(_userRoot, $@"{_userClasses}\{Ext}\ShellNew");
        }
        // Explorer caches the New menu's contents; drop the cache so the change shows up immediately.
        TryDeleteTree(_userRoot, $@"{Path.GetDirectoryName(_fileExts)}\Discardable\PostSetup\ShellNew");
        NotifyShell();
    }

    // ---- Windows' own chooser ----------------------------------------------------------------

    /// <summary>
    /// Shows Windows' "How do you want to open .md files?" chooser. Windows protects the user's choice so apps can't
    /// change it themselves; this is the sanctioned way to switch it. Blocks until the user closes the chooser.
    /// </summary>
    public static void ShowOpenWithChooser(IntPtr ownerHwnd)
    {
        var dir = Path.Combine(Path.GetTempPath(), "MarkdownMini");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "Markdown.md");
        if (!File.Exists(file)) File.WriteAllText(file, "");
        var info = new OpenAsInfo { File = file, Class = null, Flags = OaifAllowRegistration | OaifRegisterExt | OaifForceRegistration };
        SHOpenWithDialog(ownerHwnd, ref info);
    }

    // ---- Helpers ------------------------------------------------------------------------------

    private void RegisterProgId()
    {
        using var prog = _userRoot.CreateSubKey($@"{_userClasses}\{ProgId}");
        prog.SetValue(null, TypeName);
        using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{_exePath}\",0");
        using var command = prog.CreateSubKey(@"shell\open\command");
        command.SetValue(null, OpenCommand);
    }

    /// <summary>
    /// The user's protected choice, if it still names a registered type. Explorer ignores a choice whose app was
    /// uninstalled (e.g. "Typora.md" left behind) and falls back to the class default, so we must too.
    /// </summary>
    private string? UserChoiceProgId() =>
        NonEmpty(ReadString(_userRoot, $@"{_fileExts}\{Ext}\UserChoice", "ProgId")) is { } choice && ClassExists(choice) ? choice : null;

    /// <summary>The ProgId Explorer will use for .md: the user's protected choice, else the class default (HKCU over HKLM).</summary>
    private string? EffectiveProgId() => UserChoiceProgId() ?? ClassDefault();

    private string? ClassDefault() => NonEmpty(ReadString(_userRoot, $@"{_userClasses}\{Ext}"))
                                     ?? NonEmpty(ReadString(_machineRoot, $@"{_machineClasses}\{Ext}"));

    private bool EffectiveClassExists() => ClassDefault() is { } progId && ClassExists(progId);

    private bool ClassExists(string progId)
    {
        using var user = _userRoot.OpenSubKey($@"{_userClasses}\{progId}");
        if (user is not null) return true;
        using var machine = _machineRoot.OpenSubKey($@"{_machineClasses}\{progId}");
        return machine is not null;
    }

    private static string? NonEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static string? ReadString(RegistryKey root, string path, string? name = null)
    {
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }

    private static void TryDeleteTree(RegistryKey root, string path)
    {
        try { root.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException) { }
    }

    private static void NotifyShell() => SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);

    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0;
    private const int OaifAllowRegistration = 0x1, OaifRegisterExt = 0x2, OaifForceRegistration = 0x8;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenAsInfo
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string File;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Class;
        public int Flags;
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHOpenWithDialog(IntPtr hwndParent, ref OpenAsInfo info);
}
