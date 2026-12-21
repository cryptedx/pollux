<#
.SYNOPSIS
  In the desktop session (via session.ps1): real mouse and keyboard input with SendInput, as from a person.
.DESCRIPTION
  -X/-Y (and -ToX/-ToY) are pixels of a full-desktop `vm.sh shot` PNG: physical pixels from the top left of the
  virtual screen. The pointer moves with absolute input events, not SetCursorPos, so WinUI sees pointer moves and
  starts drag gestures. Input goes to whatever window is under the pointer or in front; the log names it.
  -Spec (keys) is base64 of UTF-8, NUL-separated key specs, so text with spaces or quotes survives session.ps1's
  command line. A spec is a key with optional modifiers (win+alt+s, ctrl+shift+p, enter, print, f5), text:<string>
  (typed as is) or sleep:<ms>. All specs are checked before the first key is sent.
#>
param(
    [Parameter(Mandatory)] [string]$Log,
    [Parameter(Mandatory)] [string]$Rc,
    [Parameter(Mandatory)] [ValidateSet('click', 'drag', 'wheel', 'keys')] [string]$Do,
    [int]$X,
    [int]$Y,
    [int]$ToX,
    [int]$ToY,
    [int]$Notches,
    [string]$Hold,
    [string]$Spec,
    [string]$Mid,
    [switch]$Right,
    [switch]$Double,
    [switch]$Slow
)

$code = 1
function Say([string]$Message) { Add-Content -Path $Log -Value $Message }
try {
    $ErrorActionPreference = 'Stop'
    Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
public static class PolluxVmInput {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport("user32.dll")] static extern short VkKeyScanW(char ch);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }

    const uint MOVE = 0x1, LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10, WHEEL = 0x800, VIRTUALDESK = 0x4000, ABSOLUTE = 0x8000;
    const uint EXTENDEDKEY = 0x1, KEYUP = 0x2, UNICODE = 0x4;
    static int vx, vy, vw, vh;

    public static void Init() {
        // Per-monitor aware, like shot.ps1: metrics and cursor positions in physical pixels.
        SetProcessDpiAwarenessContext((IntPtr)(-4));
        vx = GetSystemMetrics(76); vy = GetSystemMetrics(77); vw = GetSystemMetrics(78); vh = GetSystemMetrics(79);
    }

    static void Send(INPUT input) {
        if (SendInput(1, new[] { input }, Marshal.SizeOf(typeof(INPUT))) != 1)
            throw new InvalidOperationException("SendInput was blocked (error " + Marshal.GetLastWin32Error() + "): is the desktop locked or a UAC prompt open?");
    }

    static void Mouse(uint flags, int dx, int dy, uint data) {
        var input = new INPUT { type = 0 };
        input.u.mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = flags, mouseData = data };
        Send(input);
    }

    // Normalized 0..65535 across the virtual screen, aimed at the pixel's center.
    static int Norm(int pixel, int size) { return (int)(((long)pixel * 65536 + 32768) / size); }

    public static void MoveTo(int x, int y) {
        if (x < 0 || y < 0 || x >= vw || y >= vh) throw new ArgumentException("(" + x + "," + y + ") is outside the desktop (" + vw + " x " + vh + ")");
        Mouse(MOVE | ABSOLUTE | VIRTUALDESK, Norm(x, vw), Norm(y, vh), 0);
        POINT p;
        // Rounding can leave the pointer a pixel off; the final position must be exact.
        if (GetCursorPos(out p) && (p.X != vx + x || p.Y != vy + y)) SetCursorPos(vx + x, vy + y);
    }

    static void Glide(int x1, int y1, int x2, int y2, int steps) {
        for (var i = 1; i <= steps; i++) { MoveTo(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps); Thread.Sleep(30); }
    }

    public static void Click(int x, int y, bool right, bool twice) {
        MoveTo(x, y); Thread.Sleep(80);
        for (var i = 0; i < (twice ? 2 : 1); i++) {
            Mouse(right ? RIGHTDOWN : LEFTDOWN, 0, 0, 0); Thread.Sleep(60);
            Mouse(right ? RIGHTUP : LEFTUP, 0, 0, 0); Thread.Sleep(twice && i == 0 ? 80 : 150);
        }
    }

    /// <param name="slow">Waits after the gesture starts and hovers at the target, for drags whose source prepares the
    /// data asynchronously (an OLE drag out) and drop targets that need hover moves.</param>
    /// <param name="mid">Keys pressed once the gesture has started and released before the button (Space in the Snap
    /// overlay moves the selection while held).</param>
    public static void Drag(int x1, int y1, int x2, int y2, bool slow, ushort[] mid) {
        MoveTo(x1, y1); Thread.Sleep(150);
        Mouse(LEFTDOWN, 0, 0, 0); Thread.Sleep(200);
        // A few small moves toward the target first: they start the drag gesture.
        int sx = Math.Sign(x2 - x1) * Math.Min(12, Math.Abs(x2 - x1)), sy = Math.Sign(y2 - y1) * Math.Min(12, Math.Abs(y2 - y1));
        Glide(x1, y1, x1 + sx, y1 + sy, 4); Thread.Sleep(slow ? 1500 : 300);
        foreach (var k in mid) Key(k, false);
        try {
            Glide(x1 + sx, y1 + sy, x2, y2, slow ? 60 : 25); Thread.Sleep(500);
            if (slow) {
                // Hover: drop targets update their state on moves, not on a pointer that stands still.
                for (var i = 0; i < 6; i++) { MoveTo(x2 + (i % 2 == 0 ? 3 : 0), y2); Thread.Sleep(150); }
                MoveTo(x2, y2); Thread.Sleep(500);
            }
        } finally {
            for (var i = mid.Length - 1; i >= 0; i--) Key(mid[i], true);
        }
        Mouse(LEFTUP, 0, 0, 0); Thread.Sleep(slow ? 1000 : 300);
    }

    public static void Wheel(int x, int y, int notches) {
        MoveTo(x, y); Thread.Sleep(80);
        for (var i = 0; i < Math.Abs(notches); i++) { Mouse(WHEEL, 0, 0, unchecked((uint)(notches > 0 ? 120 : -120))); Thread.Sleep(60); }
    }

    static bool Extended(ushort vk) {
        switch (vk) {
            case 0x21: case 0x22: case 0x23: case 0x24: case 0x25: case 0x26: case 0x27: case 0x28:
            case 0x2C: case 0x2D: case 0x2E: case 0x5B: case 0x5C: case 0x5D: case 0x6F: case 0x90: return true;
            default: return false;
        }
    }

    public static void Key(ushort vk, bool up) {
        var input = new INPUT { type = 1 };
        input.u.ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKeyW(vk, 0), dwFlags = (up ? KEYUP : 0) | (Extended(vk) ? EXTENDEDKEY : 0) };
        Send(input);
    }

    public static void Text(string text) {
        foreach (var c in text) {
            foreach (var up in new[] { false, true }) {
                var input = new INPUT { type = 1 };
                input.u.ki = new KEYBDINPUT { wScan = c, dwFlags = UNICODE | (up ? KEYUP : 0) };
                Send(input);
            }
            Thread.Sleep(10);
        }
    }

    // The virtual key that types this character on the current keyboard layout, or -1.
    public static int KeyFor(char c) { var r = VkKeyScanW(c); return r == -1 ? -1 : r & 0xFF; }

    static string Describe(IntPtr hwnd) {
        if (hwnd == IntPtr.Zero) return "no window";
        var title = new StringBuilder(256); GetWindowTextW(hwnd, title, 256);
        uint pid; GetWindowThreadProcessId(hwnd, out pid);
        string name; try { name = Process.GetProcessById((int)pid).ProcessName; } catch { name = "pid " + pid; }
        return name + " '" + title + "'";
    }

    public static string Foreground() { return Describe(GetForegroundWindow()); }

    public static string WindowAt(int x, int y) { var p = new POINT { X = vx + x, Y = vy + y }; return Describe(GetAncestor(WindowFromPoint(p), 2)); }
}
'@
    [PolluxVmInput]::Init()

    $modifiers = @{ ctrl = 0x11; shift = 0x10; alt = 0x12; win = 0x5B }
    $named = @{
        enter = 0x0D; esc = 0x1B; escape = 0x1B; tab = 0x09; space = 0x20; backspace = 0x08; delete = 0x2E; insert = 0x2D
        home = 0x24; end = 0x23; pageup = 0x21; pagedown = 0x22; left = 0x25; up = 0x26; right = 0x27; down = 0x28
        print = 0x2C; apps = 0x5D; pause = 0x13; capslock = 0x14; plus = 0xBB; minus = 0xBD; comma = 0xBC; period = 0xBE
    } + $modifiers
    function KeyCode([string]$Name, [string]$In) {
        if ($named.ContainsKey($Name)) { return $named[$Name] }
        if ($Name -match '^f([1-9]|1[0-9]|2[0-4])$') { return 0x6F + [int]$Matches[1] }
        if ($Name -match '^[a-z0-9]$') { return [int][char]$Name.ToUpperInvariant() }
        if ($Name.Length -eq 1 -and [PolluxVmInput]::KeyFor($Name[0]) -ge 0) { return [PolluxVmInput]::KeyFor($Name[0]) }
        throw "unknown key '$Name' in '$In'"
    }
    function Modifiers([string]$Combo, [string]$In) {
        @($Combo.ToLowerInvariant().Split('+') | Where-Object { $_ } | ForEach-Object {
                if (-not $modifiers.ContainsKey($_)) { throw "unknown modifier '$_' in '$In' (ctrl, shift, alt, win)" }
                $modifiers[$_]
            })
    }
    # Presses the keys, runs the block, releases them in reverse order (also when the block fails).
    function Press([object[]]$Keys, [scriptblock]$Between) {
        $Keys = @($Keys | Where-Object { $_ })
        foreach ($k in $Keys) { [PolluxVmInput]::Key($k, $false) }
        try { & $Between } finally { for ($i = $Keys.Count - 1; $i -ge 0; $i--) { [PolluxVmInput]::Key($Keys[$i], $true) } }
    }

    $held = Modifiers $Hold $Hold
    switch ($Do) {
        'click' {
            $what = if ($Right) { 'Right-clicked' } elseif ($Double) { 'Double-clicked' } else { 'Clicked' }
            $target = [PolluxVmInput]::WindowAt($X, $Y)
            Press $held { [PolluxVmInput]::Click($X, $Y, $Right.IsPresent, $Double.IsPresent) }
            Say "$what ($X,$Y) on $target"
        }
        'drag' {
            $target = [PolluxVmInput]::WindowAt($X, $Y)
            $midKeys = [uint16[]]@(if ($Mid) { foreach ($k in $Mid.ToLowerInvariant().Split('+')) { KeyCode $k $Mid } })
            Press $held { [PolluxVmInput]::Drag($X, $Y, $ToX, $ToY, $Slow.IsPresent, $midKeys) }
            Say "Dragged ($X,$Y) to ($ToX,$ToY) on $target$(if ($Mid) { " with $Mid held mid-drag" })$(if ($Slow) { ' (slow)' })"
        }
        'wheel' {
            $target = [PolluxVmInput]::WindowAt($X, $Y)
            Press $held { [PolluxVmInput]::Wheel($X, $Y, $Notches) }
            Say "Turned the wheel $Notches notch(es) at ($X,$Y) on $target"
        }
        'keys' {
            if (-not $Spec) { throw 'no keys given' }
            $specs = @([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Spec)).Split([char]0) | Where-Object { $_ })
            # Parse everything first: a typo must not leave half a sequence sent.
            $steps = @(foreach ($s in $specs) {
                    if ($s.StartsWith('text:')) { @{ Text = $s.Substring(5) } }
                    elseif ($s -match '^sleep:(\d+)$') { @{ Sleep = [int]$Matches[1] } }
                    else {
                        $at = $s.LastIndexOf('+')
                        $mods = if ($at -gt 0) { Modifiers ($s.Substring(0, $at)) $s } else { @() }
                        @{ Combo = @($mods) + (KeyCode ($s.Substring($at + 1).ToLowerInvariant()) $s) }
                    }
                })
            $before = [PolluxVmInput]::Foreground()
            foreach ($step in $steps) {
                if ($step.ContainsKey('Text')) { [PolluxVmInput]::Text($step.Text) }
                elseif ($step.ContainsKey('Sleep')) { Start-Sleep -Milliseconds $step.Sleep }
                else { Press $step.Combo { Start-Sleep -Milliseconds 30 }; Start-Sleep -Milliseconds 120 }
            }
            Start-Sleep -Milliseconds 300
            Say "Sent $($specs -join ' ') to $before; now in front: $([PolluxVmInput]::Foreground())"
        }
    }
    $code = 0
} catch {
    Say "ERROR: $($_.Exception.Message)"
} finally {
    Set-Content $Rc $code
}
