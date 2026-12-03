using System.Collections.Concurrent;
using MarkdownMini.Util;

namespace MarkdownMini.Tests;

/// <summary>
/// The launch handoff, within one test process: the mutex is owned per thread, so each "primary" runs on a thread of
/// its own, kept alive for as long as it should hold the lock.
/// </summary>
public class SingleInstanceTests
{
    private static string UniqueName() => "mdmini-test-" + Guid.NewGuid().ToString("N");

    /// <summary>Claims <paramref name="name"/> on a new thread that listens with <paramref name="open"/> until <paramref name="release"/> is set.</summary>
    private static SingleInstance.Role StartPrimary(string name, Func<string[], bool> open, ManualResetEventSlim release)
    {
        var role = SingleInstance.Role.Standalone;
        using var claimed = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var instance = new SingleInstance(name);
            role = instance.Claim([], TimeSpan.FromSeconds(5));
            if (role == SingleInstance.Role.Primary) instance.Listen(open);
            claimed.Set();
            release.Wait();
        }) { IsBackground = true };
        thread.Start();
        claimed.Wait();
        return role;
    }

    [Fact]
    public void LaterLaunchHandsItsFilesToThePrimary()
    {
        var name = UniqueName();
        var received = new ConcurrentQueue<string[]>();
        using var release = new ManualResetEventSlim();
        Assert.Equal(SingleInstance.Role.Primary, StartPrimary(name, p => { received.Enqueue(p); return true; }, release));

        var role = new SingleInstance(name).Claim(["/docs/a.md", "/docs/b c.md"], TimeSpan.FromSeconds(5));
        Assert.Equal(SingleInstance.Role.HandedOff, role);
        Assert.Equal(["/docs/a.md", "/docs/b c.md"], Assert.Single(received));

        // A launch with no files is still handed off (the primary just comes to the front).
        Assert.Equal(SingleInstance.Role.HandedOff, new SingleInstance(name).Claim([], TimeSpan.FromSeconds(5)));
        Assert.Equal(2, received.Count);
        Assert.Empty(received.Last());
        release.Set();
    }

    [Fact]
    public void LaunchTakesOverFromAPrimaryThatIsExiting()
    {
        var name = UniqueName();
        using var release = new ManualResetEventSlim();
        // Declining means "shutting down"; the primary's thread then ends without releasing the mutex, like a process exiting.
        Assert.Equal(SingleInstance.Role.Primary, StartPrimary(name, _ => { release.Set(); return false; }, release));

        var role = new SingleInstance(name).Claim(["/docs/a.md"], TimeSpan.FromSeconds(5));
        Assert.Equal(SingleInstance.Role.Primary, role);
    }

    [Fact]
    public void FirstLaunchIsPrimary()
    {
        using var release = new ManualResetEventSlim();
        Assert.Equal(SingleInstance.Role.Primary, StartPrimary(UniqueName(), _ => true, release));
        release.Set();
    }
}
