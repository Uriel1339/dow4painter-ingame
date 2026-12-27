using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DoW4Painter.InGame;

/// <summary>Win32 calls: the game window, the hotkey, and the panel window the browser lives in.</summary>
internal static class Native
{
  internal const uint WM_APP_RUN = 0x8000 + 1;
  internal const uint WM_SIZE = 0x0005;
  internal const uint WM_CLOSE = 0x0010;
  const int SW_HIDE = 0;
  const int SW_SHOW = 5;
  const uint SWP_NOACTIVATE = 0x0010;
  const uint WS_POPUP = 0x80000000;
  const uint WS_CLIPCHILDREN = 0x02000000;
  const uint WS_EX_TOOLWINDOW = 0x00000080;
  const uint WS_EX_TOPMOST = 0x00000008;
  const int SW_SHOWNA = 8;
  static readonly IntPtr HWND_TOPMOST = new(-1);
  const uint GA_ROOTOWNER = 3;

  internal delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
  delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct WNDCLASSEX
  {
    public uint cbSize, style;
    public IntPtr lpfnWndProc;
    public int cbClsExtra, cbWndExtra;
    public IntPtr hInstance, hIcon, hCursor, hbrBackground;
    public string? lpszMenuName, lpszClassName;
    public IntPtr hIconSm;
  }

  [StructLayout(LayoutKind.Sequential)]
  struct MSG
  {
    public IntPtr hwnd;
    public uint message;
    public IntPtr wParam, lParam;
    public uint time;
    public int x, y;
  }

  [StructLayout(LayoutKind.Sequential)]
  struct RECT { public int Left, Top, Right, Bottom; }

  [StructLayout(LayoutKind.Sequential)]
  struct POINT { public int X, Y; }

  [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
  [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
  [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  static extern IntPtr CreateWindowEx(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
  [DllImport("user32.dll")] internal static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
  [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
  [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
  [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);

  static IntPtr _game;
  static WndProc? _proc; // kept alive: Windows calls it for the panel's whole life

  /// <summary>The game's main window (Unity's window class, owned by this process).</summary>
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

  /// <summary>The game or the panel (or one of the panel's popups, like a dropdown) is in front.</summary>
  internal static bool GameOrPanelInFront(IntPtr panel)
  {
    var fg = GetForegroundWindow();
    return fg != IntPtr.Zero && !IsIconic(GameWindow()) && (fg == GameWindow() || fg == panel || GetAncestor(fg, GA_ROOTOWNER) == panel);
  }

  internal static bool KeyHeld(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

  [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
  [DllImport("user32.dll")] static extern bool EmptyClipboard();
  [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr mem);
  [DllImport("user32.dll")] static extern bool CloseClipboard();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
  [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
  [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr mem);
  [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr mem);
  [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr mem);

  /// <summary>A picture on the Windows clipboard: as a bitmap (CF_DIB, every app pastes it) and as PNG (apps that read
  /// it keep the full quality). The game's window owns the clipboard (a null owner makes Windows refuse the data).</summary>
  internal static bool CopyImage(byte[] dib, byte[]? png)
  {
    if (!OpenClipboard(GameWindow()))
    {
      return false;
    }
    try
    {
      EmptyClipboard();
      var ok = PutClipboard(8, dib);
      if (png != null)
      {
        PutClipboard(RegisterClipboardFormat("PNG"), png);
      }
      return ok;
    }
    finally
    {
      CloseClipboard();
    }
  }

  [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);

  /// <summary>Text on the Windows clipboard (CF_UNICODETEXT).</summary>
  internal static bool CopyText(string text)
  {
    if (!OpenClipboard(GameWindow()))
    {
      return false;
    }
    try
    {
      EmptyClipboard();
      return PutClipboard(13, Encoding.Unicode.GetBytes(text + "\0"));
    }
    finally
    {
      CloseClipboard();
    }
  }

  /// <summary>The Windows clipboard's text, or "" when it has none.</summary>
  internal static string PasteText()
  {
    if (!OpenClipboard(GameWindow()))
    {
      return "";
    }
    try
    {
      var mem = GetClipboardData(13);
      if (mem == IntPtr.Zero)
      {
        return "";
      }
      var p = GlobalLock(mem);
      try
      {
        return p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p) ?? "";
      }
      finally
      {
        GlobalUnlock(mem);
      }
    }
    finally
    {
      CloseClipboard();
    }
  }

  static bool PutClipboard(uint format, byte[] data)
  {
    var mem = GlobalAlloc(0x0002, (UIntPtr)data.Length);
    if (mem == IntPtr.Zero)
    {
      return false;
    }
    var p = GlobalLock(mem);
    Marshal.Copy(data, 0, p, data.Length);
    GlobalUnlock(mem);
    if (SetClipboardData(format, mem) == IntPtr.Zero)
    {
      GlobalFree(mem);
      return false;
    }
    return true;
  }

  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref POINT p);

  /// <summary>Mouse position in Unity screen coordinates (origin bottom-left of the game window).</summary>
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

  internal static void FocusGame()
  {
    var g = GameWindow();
    if (g != IntPtr.Zero)
    {
      SetForegroundWindow(g);
    }
  }

  /// <summary>Panel rectangle in screen pixels, from the game window's client area and the configured fractions.</summary>
  internal static Rectangle PanelRect()
  {
    var g = GameWindow();
    if (g == IntPtr.Zero || !GetClientRect(g, out var r))
    {
      return Rectangle.Empty;
    }
    var origin = new POINT();
    ClientToScreen(g, ref origin);
    int w = r.Right - r.Left, h = r.Bottom - r.Top;
    var c = Plugin.Cfg;
    var left = c.OnRight ? 1f - c.PanelLeft.Value - c.PanelWidth.Value : c.PanelLeft.Value;
    return new Rectangle(origin.X + (int)(w * left), origin.Y + (int)(h * c.PanelTop.Value), (int)(w * c.PanelWidth.Value), (int)(h * c.PanelHeight.Value));
  }

  /// <summary>
  /// Screenshot area in screen pixels: the game view between the panel's right edge and the Painter's right-hand
  /// column, below the faction bar and above the bottom bar (configurable).
  /// </summary>
  internal static Rectangle ShotRect()
  {
    var g = GameWindow();
    if (g == IntPtr.Zero || !GetClientRect(g, out var r))
    {
      return Rectangle.Empty;
    }
    var origin = new POINT();
    ClientToScreen(g, ref origin);
    int w = r.Right - r.Left, h = r.Bottom - r.Top;
    var c = Plugin.Cfg;
    var left = c.PanelLeft.Value + c.PanelWidth.Value + 0.01f;
    var x0 = origin.X + (int)(w * left);
    var x1 = origin.X + (int)(w * c.ShotRight.Value);
    var y0 = origin.Y + (int)(h * c.ShotTop.Value);
    var y1 = origin.Y + (int)(h * c.ShotBottom.Value);
    return x1 > x0 && y1 > y0 ? new Rectangle(x0, y0, x1 - x0, y1 - y0) : Rectangle.Empty;
  }

  /// <summary>
  /// A borderless, always-on-top window without a taskbar entry, created on the browser thread (the thread that pumps
  /// its messages). It is deliberately not owned by the game window: a window owned across threads shares the game's
  /// input state, and the game then stopped taking clicks while the panel was open. The Driver hides it whenever
  /// neither the game nor the panel is in front.
  /// </summary>
  internal static IntPtr CreatePanelWindow(WndProc proc)
  {
    _proc = proc;
    var inst = GetModuleHandle(null);
    var wc = new WNDCLASSEX
    {
      cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
      lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
      hInstance = inst,
      lpszClassName = "DoW4PainterPanel",
    };
    RegisterClassEx(ref wc);
    return CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_TOPMOST, "DoW4PainterPanel", "DoW4 Painter", WS_POPUP | WS_CLIPCHILDREN, 0, 0, 800, 600, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
  }

  internal static void Place(IntPtr hwnd, Rectangle r, bool show)
  {
    SetWindowPos(hwnd, HWND_TOPMOST, r.X, r.Y, r.Width, r.Height, show ? 0 : SWP_NOACTIVATE);
    if (show)
    {
      ShowWindow(hwnd, SW_SHOW);
    }
  }

  internal static void HideWindow(IntPtr hwnd) => ShowWindow(hwnd, SW_HIDE);

  /// <summary>Shows the window again without taking the focus from the game.</summary>
  internal static void ShowWindowQuietly(IntPtr hwnd) => ShowWindow(hwnd, SW_SHOWNA);

  internal static Size ClientSize(IntPtr hwnd) => GetClientRect(hwnd, out var r) ? new Size(r.Right - r.Left, r.Bottom - r.Top) : Size.Empty;

  /// <summary>Pumps the browser thread's messages until the process ends.</summary>
  internal static void MessageLoop()
  {
    while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
    {
      TranslateMessage(ref msg);
      DispatchMessage(ref msg);
    }
  }

  internal static void OpenInBrowser(string url)
  {
    try
    {
      Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Couldn't open " + url + ": " + e.Message);
    }
  }
}
