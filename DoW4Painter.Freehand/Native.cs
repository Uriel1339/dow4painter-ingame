using System.Runtime.InteropServices;
using System.Text;

namespace DoW4Painter.Freehand;

/// <summary>Win32: keys, the mouse and the game window (the game's own input layers stay untouched).</summary>
internal static class Native
{
  [StructLayout(LayoutKind.Sequential)]
  struct RECT { public int Left, Top, Right, Bottom; }

  [StructLayout(LayoutKind.Sequential)]
  struct POINT { public int X, Y; }

  delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

  [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref POINT p);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

  [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
  [DllImport("user32.dll")] static extern bool EmptyClipboard();
  [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr mem);
  [DllImport("user32.dll")] static extern bool CloseClipboard();
  [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
  [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr mem);
  [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr mem);

  /// <summary>Text onto the Windows clipboard (the game's IMGUI clipboard is stripped).</summary>
  internal static bool SetClipboard(string text)
  {
    if (!OpenClipboard(IntPtr.Zero))
    {
      return false;
    }
    try
    {
      EmptyClipboard();
      var bytes = (text.Length + 1) * 2;
      var mem = GlobalAlloc(0x0002, (UIntPtr)bytes);
      var p = GlobalLock(mem);
      Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
      Marshal.WriteInt16(p, text.Length * 2, 0);
      GlobalUnlock(mem);
      // CF_UNICODETEXT; the clipboard owns the memory now.
      return SetClipboardData(13, mem) != IntPtr.Zero;
    }
    finally
    {
      CloseClipboard();
    }
  }

  static IntPtr _game;

  internal static IntPtr GameWindow()
  {
    if (_game != IntPtr.Zero)
    {
      return _game;
    }
    var pid = (uint)Environment.ProcessId;
    EnumWindows((h, _) =>
    {
      GetWindowThreadProcessId(h, out var p);
      var cls = new StringBuilder(64);
      GetClassName(h, cls, cls.Capacity);
      if (p == pid && IsWindowVisible(h) && cls.ToString() == "UnityWndClass")
      {
        _game = h;
        return false;
      }
      return true;
    }, IntPtr.Zero);
    return _game;
  }

  internal static bool GameFocused() => GetForegroundWindow() == GameWindow();

  internal static bool KeyHeld(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

  /// <summary>The cursor in Unity screen pixels (origin bottom left).</summary>
  internal static UnityEngine.Vector2 CursorInGame()
  {
    var g = GameWindow();
    GetCursorPos(out var p);
    ScreenToClient(g, ref p);
    GetClientRect(g, out var r);
    // The game can draw at another size than its window (a lower resolution in full screen): its own coordinates count.
    float w = r.Right - r.Left, h = r.Bottom - r.Top;
    var kx = w > 0 ? UnityEngine.Screen.width / w : 1f;
    var ky = h > 0 ? UnityEngine.Screen.height / h : 1f;
    return new UnityEngine.Vector2(p.X * kx, (h - p.Y) * ky);
  }
}
