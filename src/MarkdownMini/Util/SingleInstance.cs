using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace MarkdownMini.Util;

/// <summary>
/// Keeps one MarkdownMini process per user session. The first process (the primary) holds a named mutex and listens
/// on a named pipe; later launches send their files to it and exit.
/// </summary>
/// <remarks>
/// A message is the files' full paths, NUL-separated (none means "just bring the window forward"), and the primary
/// answers with one byte: 1 if it opened them, 0 if it can't (it's shutting down). Opening is idempotent (an open
/// file's tab is just focused), so a client that gets no answer can safely try again.
/// </remarks>
internal sealed class SingleInstance
{
    public enum Role
    {
        /// <summary>This process holds the lock: run the app and <see cref="Listen"/>.</summary>
        Primary,
        /// <summary>The running primary took the files: exit.</summary>
        HandedOff,
        /// <summary>A primary exists but can't be reached (e.g. it runs elevated): run the app on its own.</summary>
        Standalone,
    }

    private const int MaxMessageBytes = 1 << 20;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    private readonly string _pipeName;
    private readonly Mutex _mutex;

    public SingleInstance(string name)
    {
        _pipeName = name;
        _mutex = new Mutex(false, $@"Local\{name}");
    }

    /// <summary>Per user, and on Windows per logon session (pipe names there are machine-wide).</summary>
    public static string DefaultName
    {
        get
        {
            var user = new string(Environment.UserName.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());
            return OperatingSystem.IsWindows() ? $"MarkdownMini-{user}-{Process.GetCurrentProcess().SessionId}" : $"MarkdownMini-{user}";
        }
    }

    /// <summary>
    /// Takes the lock or hands <paramref name="paths"/> (full paths) to the process that has it. Retries for a while,
    /// because the primary may still be starting up, or exiting (its mutex then comes free).
    /// </summary>
    public Role Claim(IReadOnlyList<string> paths, TimeSpan patience)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            if (TryAcquire()) return Role.Primary;
            switch (TrySend(paths))
            {
                case SendResult.Delivered: return Role.HandedOff;
                case SendResult.Denied: return Role.Standalone;
            }
            Thread.Sleep(100);
        } while (clock.Elapsed < patience);
        return Role.Standalone;
    }

    private bool TryAcquire()
    {
        try
        {
            return _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true; // the previous primary died without releasing it; it's ours now
        }
    }

    private enum SendResult { Delivered, NotReady, Denied }

    private SendResult TrySend(IReadOnlyList<string> paths)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            client.Connect(ConnectTimeout);
            // Windows only lets the foreground process (us, just launched) raise another process's window.
            if (OperatingSystem.IsWindows()) AllowServerToTakeForeground(client);

            var body = Encoding.UTF8.GetBytes(string.Join('\0', paths));
            using var cts = new CancellationTokenSource(AnswerTimeout);
            client.WriteAsync(BitConverter.GetBytes(body.Length), cts.Token).AsTask().GetAwaiter().GetResult();
            client.WriteAsync(body, cts.Token).AsTask().GetAwaiter().GetResult();
            var answer = new byte[1];
            client.ReadExactlyAsync(answer, cts.Token).AsTask().GetAwaiter().GetResult();
            return answer[0] == 1 ? SendResult.Delivered : SendResult.NotReady;
        }
        catch (UnauthorizedAccessException)
        {
            return SendResult.Denied;
        }
        catch (Exception e) when (e is TimeoutException or IOException or OperationCanceledException)
        {
            return SendResult.NotReady;
        }
    }

    /// <summary>
    /// Starts answering other launches on a background thread. <paramref name="open"/> is called on that thread with
    /// each message's paths and returns whether they were taken.
    /// </summary>
    public void Listen(Func<string[], bool> open) =>
        new Thread(() => ListenLoop(open)) { IsBackground = true, Name = "MarkdownMini instance listener" }.Start();

    private void ListenLoop(Func<string[], bool> open)
    {
        while (true)
        {
            try
            {
                using var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                server.WaitForConnection();
                Serve(server, open);
            }
            catch (UnauthorizedAccessException)
            {
                return; // someone else owns the pipe name; launches will fall back to running standalone
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException)
            {
                // A client that went away or sent garbage; wait for the next one.
            }
        }
    }

    private static void Serve(NamedPipeServerStream server, Func<string[], bool> open)
    {
        using var cts = new CancellationTokenSource(ReadTimeout);
        var header = new byte[4];
        server.ReadExactlyAsync(header, cts.Token).AsTask().GetAwaiter().GetResult();
        var length = BitConverter.ToInt32(header);
        if (length is < 0 or > MaxMessageBytes) throw new InvalidDataException();
        var body = new byte[length];
        server.ReadExactlyAsync(body, cts.Token).AsTask().GetAwaiter().GetResult();
        var text = Encoding.UTF8.GetString(body);
        var paths = text.Length == 0 ? [] : text.Split('\0');
        server.Write([open(paths) ? (byte)1 : (byte)0]);
        server.Flush();
    }

    // ---- Windows foreground handling -----------------------------------------------------------

    [SupportedOSPlatform("windows")]
    private static void AllowServerToTakeForeground(NamedPipeClientStream client)
    {
        if (GetNamedPipeServerProcessId(client.SafePipeHandle.DangerousGetHandle(), out var pid))
            AllowSetForegroundWindow(pid);
    }

    /// <summary>Brings a window to the front; works when the launching process allowed it (see above).</summary>
    [SupportedOSPlatform("windows")]
    public static void SetForeground(IntPtr hwnd) => SetForegroundWindow(hwnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint serverProcessId);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
