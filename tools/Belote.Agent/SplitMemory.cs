using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Belote.Agent;

/// <summary>
/// Remembers the width of the panes of the agent's split Chrome (<c>split.txt</c> in the agent's folder: the left pane's share)
/// and gives it to a split the agent opens anew, which Chrome always makes half and half. Saved after a change in
/// <see cref="SplitWindow"/> and when the person moves the border in Chrome with the mouse: every 2 s the two pages' windows are
/// measured with plain Windows calls (UI Automation all the time would make Chrome slower).
/// </summary>
public static class SplitMemory
{
    private static string Path => System.IO.Path.Combine(AgentConfig.Folder, "split.txt");
    private static readonly SplitControl Control = new();
    private static volatile bool _restoring;
    private static int _pid;

    private sealed record Panes(IntPtr Left, IntPtr Right, int Width, double Share);

    private static Panes? _last;
    /// <summary>the border was moved, saved when it stands still at the next look</summary>
    private static bool _moved;

    public static double? Saved
    {
        get
        {
            try
            {
                return File.Exists(Path) && double.TryParse(File.ReadAllText(Path), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x is > 0.02 and < 0.98 ? x : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public static void Save(double left)
    {
        try { File.WriteAllText(Path, left.ToString("0.####", CultureInfo.InvariantCulture)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("split: not saved: " + e.Message); }
    }

    /// <summary>The split that has just been opened gets the saved width (nothing saved: it stays as Chrome made it).</summary>
    public static async Task RestoreAsync()
    {
        if (Saved is not { } left) return;
        _restoring = true;
        try
        {
            // the new tab takes the focus into the address bar a moment after it opens
            await Task.Delay(700);
            for (var i = 0; i < 15; i++)
            {
                var r = await Control.MoveToAsync(left);
                if (r.State == SplitControl.State.Ok)
                {
                    Log.Write($"split: width restored, left {r.Left:P0} (saved {left:P0})");
                    return;
                }
                await Task.Delay(300);
            }
            Log.Write("split: width not restored, no split view found");
        }
        catch (Exception e)
        {
            Log.Write("split: width not restored: " + e.Message);
        }
        finally
        {
            _restoring = false;
        }
    }

    /// <summary>
    /// Called every 2 s while the agent's Chrome runs. Only a border moved within the same split counts: the same two pages, the same
    /// width together. Another tab, another split (half and half at first), a resized window: nothing is saved.
    /// </summary>
    public static async Task WatchAsync()
    {
        if (_pid == 0 || !Alive(_pid)) _pid = await ChromeLauncher.PidAsync();
        var now = _pid == 0 || _restoring ? null : Measure(_pid);
        var same = now is not null && _last is { } l && l.Left == now.Left && l.Right == now.Right && l.Width == now.Width;
        if (!same) _moved = false;
        else if (Math.Abs(now!.Share - _last!.Share) > 0.004) _moved = true;
        else if (_moved)
        {
            _moved = false;
            Save(now.Share);
            Log.Write($"split: width saved, left {now.Share:P0}");
        }
        _last = now;
    }

    private static bool Alive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
    }

    /// <summary>The two pages side by side in the uppermost split window of this Chrome, or null.</summary>
    private static Panes? Measure(int pid)
    {
        Panes? found = null;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p != pid || !IsWindowVisible(h) || IsIconic(h) || Class(h) != "Chrome_WidgetWin_1") return true;
            var pages = new List<(IntPtr H, RECT R)>();
            EnumChildWindows(h, (c, _) =>
            {
                if (IsWindowVisible(c) && Class(c) == "Chrome_RenderWidgetHostHWND" && GetWindowRect(c, out var r) && r.Right > r.Left) pages.Add((c, r));
                return true;
            }, IntPtr.Zero);
            if (pages.Count != 2) return true;
            pages.Sort((a, b) => a.R.Left.CompareTo(b.R.Left));
            var (left, right) = (pages[0], pages[1]);
            if (left.R.Right > right.R.Left || left.R.Top != right.R.Top) return true;
            double width = right.R.Right - left.R.Left;
            found = new(left.H, right.H, (int)width, ((left.R.Right + right.R.Left) / 2.0 - left.R.Left) / width);
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private static string Class(IntPtr h)
    {
        var s = new StringBuilder(64);
        return GetClassName(h, s, s.Capacity) > 0 ? s.ToString() : "";
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
}
