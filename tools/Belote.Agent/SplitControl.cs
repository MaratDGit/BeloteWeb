using System.Runtime.InteropServices;
using System.Text;

namespace Belote.Agent;

/// <summary>
/// The border of the split view in the agent's Chrome. Chrome (159) has no way to set the panes' width: not in the extension API
/// (<c>tabs.createSplit</c> takes only the tabs), the debugging protocol or accessibility's SetValue (E_FAIL). But the handle on
/// the border can have the keyboard focus, and the arrow keys then move it (50 px a press, it stops at the middle). So: the handle
/// is found with UI Automation, gets the focus (Chrome comes to the front for that moment) and arrow keys are posted to Chrome's
/// window one by one, each after the border has moved, until it is as near as it gets. The person's mouse is not touched.
/// Not on the UI thread: a call may wait for Chrome.
/// </summary>
public sealed class SplitControl
{
    public enum State { Ok, NoChrome, NoWindow, NoSplit }

    /// <param name="Left">the left pane's share of the width, 0..1 (only with <see cref="State.Ok"/>)</param>
    public sealed record Reading(State State, double Left = 0);

    private sealed record Found(IntPtr Window, IUIAutomationElement Handle, IUIAutomationElement Panes);

    private readonly IUIAutomation _uia = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"))!)!;

    public async Task<Reading> ReadAsync()
    {
        var (state, found) = await FindAsync();
        return found is not null && Share(found) is { } s ? new(State.Ok, s) : new(state == State.Ok ? State.NoSplit : state);
    }

    /// <summary>Moves the border until the left pane has about <paramref name="left"/> of the width; <paramref name="moved"/> hears every step.</summary>
    public Task<Reading> MoveToAsync(double left, Action<double>? moved = null) => MoveAsync(_ => left, moved, 80);

    /// <summary>One press of the arrow key: the smallest step Chrome makes.</summary>
    public Task<Reading> StepAsync(bool right) => MoveAsync(now => now + (right ? 1 : -1), null, 1);

    private async Task<Reading> MoveAsync(Func<double, double> target, Action<double>? moved, int most)
    {
        var (state, found) = await FindAsync();
        if (found is null) return new(state);
        if (Share(found) is not { } now) return new(State.NoSplit);
        var goal = target(now);
        var right = goal > now;
        // Chrome in front: what the person types into gets the focus back afterwards
        var typing = GetForegroundWindow() == found.Window ? Focused() : null;
        for (var i = 0; i < most && Math.Abs(goal - now) > 0.002; i++)
        {
            if (await PressAsync(found, right, now) is not { } next) break; // it goes no further
            var near = Math.Abs(goal - next) <= Math.Abs(goal - now);
            if (near) moved?.Invoke(next);
            else if (await PressAsync(found, !right, next) is { } back) next = back; // the step before was nearer
            now = next;
            if (!near || goal > now != right) break;
        }
        if (typing is not null && GetForegroundWindow() == found.Window)
            try { typing.SetFocus(); }
            catch (COMException) { /* it is gone */ }
        return new(State.Ok, Share(found) ?? now);
    }

    private IUIAutomationElement? Focused()
    {
        try { return _uia.GetFocusedElement(); }
        catch (COMException) { return null; }
    }

    /// <summary>One arrow key; returns the new share, or null when the border did not move.</summary>
    private static async Task<double?> PressAsync(Found f, bool right, double before)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            // the handle loses the focus when another window becomes active meanwhile: the key would then go to the page
            for (var i = 0; i < 10 && !HasFocus(f.Handle); i++)
            {
                if (i % 5 == 0) f.Handle.SetFocus();
                await Task.Delay(30);
            }
            if (!HasFocus(f.Handle)) return null;
            var (key, scan) = right ? (VK_RIGHT, 0x4DL) : (VK_LEFT, 0x4BL);
            PostMessage(f.Window, WM_KEYDOWN, key, (nint)(0x01000001L | scan << 16));
            PostMessage(f.Window, WM_KEYUP, key, (nint)(0xC1000001L | scan << 16));
            for (var i = 0; i < 15; i++)
            {
                await Task.Delay(20);
                if (Share(f) is { } now && Math.Abs(now - before) > 0.001) return now;
            }
            if (HasFocus(f.Handle)) return null;
        }
        return null;
    }

    // ---- finding it

    private async Task<(State, Found?)> FindAsync()
    {
        var pid = await ChromeLauncher.PidAsync();
        if (pid == 0) return (State.NoChrome, null);
        return await Task.Run(() =>
        {
            var windows = new List<IntPtr>();
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out var p);
                var cls = new StringBuilder(64);
                if (p == pid && IsWindowVisible(h) && !IsIconic(h) && GetClassName(h, cls, cls.Capacity) > 0 && cls.ToString() == "Chrome_WidgetWin_1") windows.Add(h);
                return true;
            }, IntPtr.Zero);
            if (windows.Count == 0) return (State.NoWindow, null);
            // the uppermost window whose tab on the screen is split (another tab's handle has no size)
            foreach (var h in windows)
                try
                {
                    var root = _uia.ElementFromHandle(h);
                    if (root?.FindFirst(Descendants, ByClass("MultiContentsResizeHandle")) is { } handle && Rect(handle) is not null
                        && root.FindFirst(Descendants, ByClass("MultiContentsView")) is { } panes)
                        return (State.Ok, new Found(h, handle, panes));
                }
                catch (COMException) { /* the window has just closed */ }
            return (State.NoSplit, (Found?)null);
        });
    }

    private IUIAutomationCondition ByClass(string name) => _uia.CreatePropertyCondition(ClassNameProperty, name);

    /// <summary>The left pane's share of both panes' width; null = no split on the screen.</summary>
    private static double? Share(Found f) =>
        Rect(f.Handle) is { } h && Rect(f.Panes) is { } p ? Math.Clamp((h.X + h.W / 2 - p.X) / p.W, 0, 1) : null;

    private static (double X, double W)? Rect(IUIAutomationElement e)
    {
        try
        {
            return e.GetCurrentPropertyValue(BoundingRectangleProperty) is double[] { Length: 4 } r && r[2] > 0 && double.IsFinite(r[2]) ? (r[0], r[2]) : null;
        }
        catch (COMException)
        {
            return null; // the split is gone
        }
    }

    private static bool HasFocus(IUIAutomationElement e)
    {
        try { return e.GetCurrentPropertyValue(HasKeyboardFocusProperty) is true; }
        catch (COMException) { return false; }
    }

    // ---- UI Automation, only what is used (the managed one belongs to WPF, which the agent does not carry)

    private const int Descendants = 4, BoundingRectangleProperty = 30001, HasKeyboardFocusProperty = 30008, ClassNameProperty = 30012;

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        // the methods must stand in the interface's order; the unused ones are only places
        void CompareElements(); void CompareRuntimeIds(); void GetRootElement();
        IUIAutomationElement? ElementFromHandle(IntPtr hwnd);
        void ElementFromPoint();
        IUIAutomationElement? GetFocusedElement();
        void GetRootElementBuildCache(); void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache(); void GetFocusedElementBuildCache(); void CreateTreeWalker(); void ControlViewWalker();
        void ContentViewWalker(); void RawViewWalker(); void RawViewCondition(); void ControlViewCondition(); void ContentViewCondition();
        void CreateCacheRequest(); void CreateTrueCondition(); void CreateFalseCondition();
        IUIAutomationCondition CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        IUIAutomationElement? FindFirst(int scope, IUIAutomationCondition condition);
        void FindAll(); void FindFirstBuildCache(); void FindAllBuildCache(); void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)] object GetCurrentPropertyValue(int propertyId);
    }

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationCondition;

    private const uint WM_KEYDOWN = 0x100, WM_KEYUP = 0x101;
    private const nint VK_LEFT = 0x25, VK_RIGHT = 0x27;
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, nint w, nint l);
}
