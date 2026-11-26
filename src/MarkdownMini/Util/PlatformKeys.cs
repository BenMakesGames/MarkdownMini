using System.Runtime.InteropServices;
using Avalonia.Input;

namespace MarkdownMini.Util;

public static class PlatformKeys
{
    public static readonly bool IsMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    /// <summary>Ctrl on Windows/Linux, Cmd on macOS.</summary>
    public static readonly KeyModifiers Command = IsMac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Modifier for word-wise caret movement: Ctrl on Windows/Linux, Option on macOS.</summary>
    public static readonly KeyModifiers Word = IsMac ? KeyModifiers.Alt : KeyModifiers.Control;

    public static string CommandLabel => IsMac ? "Cmd" : "Ctrl";

    public static KeyGesture Gesture(Key key, KeyModifiers extra = KeyModifiers.None) => new(key, Command | extra);
}
