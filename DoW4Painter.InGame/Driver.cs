using System.Collections.Concurrent;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Per-frame work on Unity's main thread: runs work handed over from the browser thread, keeps the tab in place,
/// watches for a newly created scheme code, and closes the panel when the Painter's sharing module closes.
/// </summary>
internal class Driver : MonoBehaviour
{
  public Driver(IntPtr ptr) : base(ptr) { }

  static readonly ConcurrentQueue<Action> MainQueue = new();
  /// <summary>Game objects may only be touched on Unity's main thread.</summary>
  internal static void RunOnMain(Action a) => MainQueue.Enqueue(a);

  float _nextScan;
  bool _painterOpen;
  string _lastCode = "";
  bool _hotkeyHeld;
  bool _saveHeld;
  bool _rightHeld;
  bool _mouseHeld;
  string _lastError = "";

  void Update()
  {
    while (MainQueue.TryDequeue(out var work))
    {
      Guard(work);
    }
    if (Time.unscaledTime >= _nextScan)
    {
      _nextScan = Time.unscaledTime + 0.5f;
      // The Painter is open while its Basic / Advanced tab bar is on screen.
      var open = false;
      Guard(() => open = PainterTab.Ensure());
      _painterOpen = open;
      if (!open)
      {
        if (BrowserPanel.Visible)
        {
          BrowserPanel.Hide();
        }
        _lastCode = "";
        return;
      }
      Guard(WatchNewCode);
      Guard(PaletteSection.Tick);
      if (BrowserPanel.Visible)
      {
        BrowserPanel.Reposition();
      }
    }
    if (!_painterOpen)
    {
      return;
    }
    Guard(PaletteSection.EveryFrame);
    if (BrowserPanel.Visible)
    {
      BrowserPanel.FollowForeground();
      // Clicking Basic or Advanced switches the Painter back: the panel makes way.
      var down = Native.KeyHeld(0x01);
      if (down && !_mouseHeld && Native.GameFocused())
      {
        Guard(() =>
        {
          if (PainterTab.HitsGameTab(Native.CursorInGame()))
          {
            BrowserPanel.Hide();
          }
        });
      }
      _mouseHeld = down;
    }
    // F9 works from the game and from the panel.
    var held = Native.KeyHeld(Plugin.Cfg.HotkeyVk.Value) && (Native.GameFocused() || BrowserPanel.HasFocus);
    if (held && !_hotkeyHeld)
    {
      BrowserPanel.Toggle(Plugin.Cfg.HomeUrl);
    }
    _hotkeyHeld = held;
    // My Palette: Ctrl+Shift+S saves the selected style; the mouse drags styles in and out and renames them.
    if (Native.GameFocused())
    {
      var save = Native.KeyHeld(0x11) && Native.KeyHeld(0x10) && Native.KeyHeld(0x53);
      if (save && !_saveHeld)
      {
        Guard(() => Palette.SaveSelected(null));
      }
      _saveHeld = save;
      var left = Native.KeyHeld(0x01);
      Guard(() => PaletteSection.Pointer(left, Native.CursorInGame()));
      var right = Native.KeyHeld(0x02);
      if (right && !_rightHeld)
      {
        Guard(() => PaletteSection.RightClick(Native.CursorInGame()));
      }
      _rightHeld = right;
    }
  }

  /// <summary>After Create Scheme Code: open Upload with the new code filled in.</summary>
  void WatchNewCode()
  {
    var vm = SharingHooks.Live;
    if (vm == null)
    {
      return;
    }
    var code = (vm.GeneratedCode ?? "").Trim();
    if (code == _lastCode)
    {
      return;
    }
    _lastCode = code;
    if (code.Length >= 4 && SharingHooks.GenerateClicked && Plugin.Cfg.OpenUploadOnNewCode.Value)
    {
      SharingHooks.GenerateClicked = false;
      Plugin.Logger.LogInfo($"New scheme code {code}: opening Upload");
      BrowserPanel.Show(Plugin.Cfg.ShareUrl(code));
    }
  }

  void Guard(Action a)
  {
    try
    {
      a();
    }
    catch (Exception e)
    {
      // Log each distinct failure once, not every frame.
      var msg = e.GetType().Name + ": " + e.Message;
      if (msg != _lastError)
      {
        _lastError = msg;
        Plugin.Logger.LogError(e);
      }
    }
  }
}
