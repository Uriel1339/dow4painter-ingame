using System.Collections;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP.Utils;
using Microsoft.Web.WebView2.Core;

namespace DoW4Painter.InGame;

/// <summary>
/// The browser panel: a WebView2 (the Edge engine built into Windows) in a window owned by the game window, placed
/// over the Painter's left side. WebView2 needs a single-threaded apartment with a message loop, so it lives on its
/// own thread; Unity's thread talks to it through <see cref="Post"/>, and it hands game work back through
/// <see cref="Driver.RunOnMain"/>. Logins and cookies persist in BepInEx/config/DoW4Painter/WebView2.
///
/// Messages from the page (window.chrome.webview.postMessage):
///   {type:"apply", code} puts the code into the game's Redeem box and closes the panel;
///   {type:"close"} closes the panel; {type:"show"} opens it again where it was;
///   {type:"overlay", url} opens a dow4painter.com page in the Steam overlay (Steam login) and hides the panel meanwhile;
///   {type:"screenshot"} answers with {type:"shot", data:"data:image/png;base64,…", name, army, paints:[{hex, metal}]}:
///   the game view next to the panel, and the name, army and main colours of the scheme the Painter shows.
/// The panel stays on the site: Steam's login pages go through the overlay, which is already signed in, and other
/// sites open in the normal browser.
/// </summary>
internal static class BrowserPanel
{
  static Thread? _thread;
  static IntPtr _hwnd;
  static CoreWebView2Controller? _controller;
  static UiContext? _ctx;
  static string? _pendingUrl;
  static Rectangle _rect;
  static volatile bool _visible;

  internal static bool Visible => _visible;
  internal static bool HasFocus => _hwnd != IntPtr.Zero && Native.GameOrPanelInFront(_hwnd) && !Native.GameFocused();

  internal static void Toggle(string url)
  {
    if (_visible)
    {
      Hide();
    }
    else
    {
      Show(url);
    }
  }

  /// <summary>Opens the panel at <paramref name="url"/> (null: where it was). Unity thread.</summary>
  internal static void Show(string? url)
  {
    EnsureThread();
    _rect = Native.PanelRect();
    if (_rect.IsEmpty)
    {
      return;
    }
    _visible = true;
    _hiddenForOtherApp = false;
    // Keep the game drawing while the panel has the focus.
    UnityEngine.Application.runInBackground = true;
    var rect = _rect;
    Post(() =>
    {
      Native.Place(_hwnd, rect, true);
      if (_controller == null)
      {
        _pendingUrl = url;
        return;
      }
      Fit();
      _controller.IsVisible = true;
      if (url != null)
      {
        _controller.CoreWebView2.Navigate(url);
      }
      _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    });
  }

  /// <summary>Unity thread.</summary>
  internal static void Hide()
  {
    if (!_visible)
    {
      return;
    }
    _visible = false;
    Post(() =>
    {
      if (_controller != null)
      {
        _controller.IsVisible = false;
      }
      Native.HideWindow(_hwnd);
    });
    Native.FocusGame();
  }

  /// <summary>Follows the game window if it moved or changed size. Unity thread.</summary>
  internal static void Reposition()
  {
    var r = Native.PanelRect();
    if (r.IsEmpty || r == _rect)
    {
      return;
    }
    _rect = r;
    Post(() =>
    {
      Native.Place(_hwnd, r, false);
      Fit();
    });
  }

  static bool _hiddenForOtherApp;

  /// <summary>
  /// The panel is always on top, so it steps aside while another program is in front and comes back with the game.
  /// Unity thread, every frame while the panel is open.
  /// </summary>
  internal static void FollowForeground()
  {
    var inFront = Native.GameOrPanelInFront(_hwnd);
    if (inFront == !_hiddenForOtherApp)
    {
      return;
    }
    _hiddenForOtherApp = !inFront;
    Post(() =>
    {
      if (_hiddenForOtherApp)
      {
        Native.HideWindow(_hwnd);
      }
      else if (_visible)
      {
        Native.ShowWindowQuietly(_hwnd);
      }
    });
  }

  static void Post(Action a) => _ctx?.Post(_ => a(), null);

  /// <summary>Dev bridge: runs a script in the page and waits up to five seconds for its JSON result ("" on none).</summary>
  internal static string Script(string js)
  {
    var done = new TaskCompletionSource<string>();
    Post(async () =>
    {
      try
      {
        done.TrySetResult(_controller == null ? "no browser" : await _controller.CoreWebView2.ExecuteScriptAsync(js));
      }
      catch (Exception e)
      {
        done.TrySetResult("error: " + e.Message);
      }
    });
    return done.Task.Wait(5000) ? done.Task.Result : "";
  }

  /// <summary>Sends a message to the page (any thread); dropped when the panel hasn't started.</summary>
  internal static void Send(object message)
  {
    var json = JsonSerializer.Serialize(message);
    Post(() => _controller?.CoreWebView2.PostWebMessageAsJson(json));
  }

  static void EnsureThread()
  {
    if (_thread != null)
    {
      return;
    }
    _ctx = new UiContext();
    _thread = new Thread(ThreadMain) { IsBackground = true, Name = "DoW4Painter browser" };
    _thread.SetApartmentState(ApartmentState.STA);
    _thread.Start();
  }

  static void ThreadMain()
  {
    try
    {
      SynchronizationContext.SetSynchronizationContext(_ctx);
      // The WebView2 managed API calls the native loader by name; load it from the plugin folder first.
      NativeLibrary.Load(Path.Combine(Plugin.Folder, "WebView2Loader.dll"));
      _hwnd = Native.CreatePanelWindow(WndProc);
      _ctx!.Attach(_hwnd);
      _ = InitAsync();
      Native.MessageLoop();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogError("Browser thread failed: " + e);
    }
  }

  static async Task InitAsync()
  {
    try
    {
      var data = Path.Combine(Paths.ConfigPath, "DoW4Painter", "WebView2");
      Directory.CreateDirectory(data);
      var env = await CoreWebView2Environment.CreateAsync(null, data);
      _controller = await env.CreateCoreWebView2ControllerAsync(_hwnd);
      var wv = _controller.CoreWebView2;
      wv.Settings.UserAgent += " DoW4PainterInGame/" + Plugin.Version;
      wv.Settings.IsStatusBarEnabled = false;
      wv.Settings.AreDefaultContextMenusEnabled = true;
      wv.WebMessageReceived += OnMessage;
      // Links that would open a new window (Discord, Reddit…) go to the normal browser instead.
      wv.NewWindowRequested += (_, e) =>
      {
        e.Handled = true;
        Native.OpenInBrowser(e.Uri);
      };
      // The panel only shows the site. No Steam password typed into it: Steam's login goes through the overlay
      // instead. Any other site opens in the normal browser.
      var site = new Uri(Plugin.Cfg.Site.Value).Host;
      wv.NavigationStarting += (_, e) =>
      {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http") || u.Host == site || u.Host.EndsWith("." + site))
        {
          return;
        }
        e.Cancel = true;
        if (u.Host.EndsWith("steamcommunity.com") || u.Host.EndsWith("steampowered.com"))
        {
          wv.Navigate(Plugin.Cfg.SteamLoginUrl);
        }
        else
        {
          Native.OpenInBrowser(e.Uri);
        }
      };
      Fit();
      _controller.IsVisible = _visible;
      wv.Navigate(_pendingUrl ?? Plugin.Cfg.HomeUrl);
      Plugin.Logger.LogInfo("Browser panel ready (WebView2 " + env.BrowserVersionString + ")");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogError("WebView2 couldn't start: " + e);
    }
  }

  static void Fit()
  {
    if (_controller == null)
    {
      return;
    }
    var size = Native.ClientSize(_hwnd);
    _controller.Bounds = new Rectangle(0, 0, size.Width, size.Height);
  }

  static long _runUntil;
  /// <summary>A screenshot run (/screenshot-run/) is sending codes: the game's pop-ups get answered for it.</summary>
  internal static bool RunActive => DateTime.UtcNow.Ticks < Interlocked.Read(ref _runUntil);

  static void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
  {
    try
    {
      using var doc = JsonDocument.Parse(e.WebMessageAsJson);
      var root = doc.RootElement;
      var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
      if ((type == "apply" || type == "screenshot") && (e.Source ?? "").Contains("/screenshot-run/"))
      {
        Interlocked.Exchange(ref _runUntil, DateTime.UtcNow.AddMinutes(2).Ticks);
      }
      if (type == "apply" && root.TryGetProperty("code", out var c) && c.GetString() is { Length: >= 4 and <= 64 } code)
      {
        Driver.RunOnMain(() =>
        {
          SharingHooks.ApplyCode(code);
          Hide();
        });
      }
      else if (type != null && type.StartsWith("palette"))
      {
        var id = root.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
        var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        var by = root.TryGetProperty("by", out var b) && b.TryGetInt32(out var v) ? v : 0;
        Driver.RunOnMain(() =>
        {
          switch (type)
          {
            case "palette-list": Palette.SendList(); break;
            case "palette-save": Palette.SaveSelected(name); break;
            case "palette-add": Palette.Add(id); break;
            case "palette-rename": Palette.Rename(id, name); break;
            case "palette-delete": Palette.Delete(id); break;
            case "palette-move": Palette.Move(id, by); break;
          }
        });
      }
      else if (type == "panel-side")
      {
        Driver.RunOnMain(() =>
        {
          Plugin.Cfg.PanelSide.Value = Plugin.Cfg.OnRight ? "Left" : "Right";
          Reposition();
        });
      }
      else if (type == "close")
      {
        Driver.RunOnMain(Hide);
      }
      else if (type == "show")
      {
        Driver.RunOnMain(() => Show(null));
      }
      else if (type == "overlay" && root.TryGetProperty("url", out var o) && o.GetString() is { } url && url.StartsWith(Plugin.Cfg.Base + "/"))
      {
        Driver.RunOnMain(() =>
        {
          if (SteamOverlay.Open(url))
          {
            // The overlay draws inside the game window, under the panel.
            Hide();
          }
          else
          {
            Post(() => _controller?.CoreWebView2.PostWebMessageAsJson("{\"type\":\"overlay-off\"}"));
          }
        });
      }
      else if (type == "tidy")
      {
        // The run page between batches: clean up and free memory.
        Driver.RunOnMain(() =>
        {
          SharingHooks.CleanUpRun();
          Memory.Tidy("between batches");
        });
      }
      else if (type == "screenshot")
      {
        // The scheme's name, army and colours are read on the game's thread, the picture here; a pop-up in the way
        // is answered first (screenshot run) and the picture waits for the Painter to settle. With a layout, the
        // picture is of the layout filled with the scheme (group shot).
        var layout = root.TryGetProperty("layout", out var l) ? l.GetString() ?? "" : "";
        Driver.RunOnMain(() => Shot(0, layout));
      }
    }
    catch (Exception ex)
    {
      Plugin.Logger.LogWarning("Bad message from the page: " + ex.Message);
    }
  }

  /// <summary>Takes the screenshot once the Painter shows the model: a pop-up is answered first (screenshot run) and a
  /// model still loading behind the black screen is waited for (up to 15 seconds). Unity thread.</summary>
  static void Shot(int tries, string layout = "")
  {
    if ((PopUps.Open || PopUps.Busy || SharingHooks.Waiting != null) && tries < 30)
    {
      if (PopUps.Open && RunActive)
      {
        PopUps.Answer();
      }
      Driver.RunLater(0.5f, () => Shot(tries + 1, layout));
      return;
    }
    if (layout != "" && Studio.Diorama.Find(layout) is { } f && !Studio.Parade.Busy)
    {
      Driver.Instance?.StartCoroutine(GroupShot(f));
      return;
    }
    // The model pictured by the Painter's camera without any UI (Andreas, Dec 11: run pictures carried the Studio panel
    // and the Painter's bars); the copy of the screen area only when that fails.
    Send(RunPicture());
  }

  /// <summary>The model picture for the run and the upload page: no UI, the run's framing; null when it fails (the
  /// screen copy is used then). Unity thread.</summary>
  internal static byte[]? RunPicture()
  {
    try
    {
      return Studio.Photo.Png() is { } full ? Crop(full) : null;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Screenshot without UI: " + e.Message);
      return null;
    }
  }

  /// <summary>A full-view picture cut to the area the screen copy takes (Native.ShotRect: right of the panel, the
  /// ShotTop/ShotBottom/ShotRight fractions), so pictures keep their framing. Unity thread.</summary>
  static byte[] Crop(byte[] png)
  {
    var src = new UnityEngine.Texture2D(2, 2);
    try
    {
      if (!UnityEngine.ImageConversion.LoadImage(src, png))
      {
        return png;
      }
      var c = Plugin.Cfg;
      int w = src.width, h = src.height;
      var x0 = (int)(w * (c.PanelLeft.Value + c.PanelWidth.Value + 0.01f));
      var x1 = (int)(w * c.ShotRight.Value);
      var y0 = (int)(h * c.ShotTop.Value);
      var y1 = (int)(h * c.ShotBottom.Value);
      if (x1 - x0 < 300 || y1 - y0 < 300)
      {
        return png;
      }
      // Texture rows start at the bottom.
      var pixels = src.GetPixels(x0, h - y1, x1 - x0, y1 - y0);
      var cut = new UnityEngine.Texture2D(x1 - x0, y1 - y0, UnityEngine.TextureFormat.RGB24, false);
      try
      {
        cut.SetPixels(pixels);
        cut.Apply();
        return UnityEngine.ImageConversion.EncodeToPNG(cut).ToArray();
      }
      finally
      {
        UnityEngine.Object.Destroy(cut);
      }
    }
    finally
    {
      UnityEngine.Object.Destroy(src);
    }
  }

  /// <summary>The screenshot run's group shot (staff; Andreas, Dec 9: "use the parade feature so we get more than just
  /// one unit in a shot for the website"): the layout filled with the army in the scheme on show, pictured without the
  /// UI, then cleared, and the Painter back on the unit it showed. Unity thread.</summary>
  static IEnumerator GroupShot(Studio.Diorama.File f)
  {
    var home = Studio.Parade.Archetype;
    yield return Studio.Parade.LoadRun(f, true);
    // A moment for the copies' animations and the camera to settle.
    yield return new UnityEngine.WaitForSecondsRealtime(1f);
    byte[]? png = null;
    try
    {
      png = Studio.Photo.Png();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Group shot: " + e.Message);
    }
    Studio.Parade.Clear();
    Studio.Parade.ShowModel(true);
    Studio.FreeCam.Off();
    yield return Studio.Parade.Back(home);
    Send(png);
  }

  /// <summary>The picture (taken here when <paramref name="png"/> is null) with the scheme's name, army and colours.</summary>
  static void Send(byte[]? png)
  {
    var (name, army, paints) = SharingHooks.Shown();
    Post(() =>
    {
      SendShot(name, army, paints, png);
      // The picture is taken: the run's earlier schemes can go from the Army Painter list.
      if (RunActive && Plugin.Cfg.RunCleanup.Value)
      {
        Driver.RunOnMain(SharingHooks.CleanUpRun);
      }
    });
  }

  static void SendShot(string name, string army, SharingHooks.Paint[] paints, byte[]? group = null)
  {
    var r = Native.ShotRect();
    if (r.IsEmpty && group == null)
    {
      return;
    }
    // On the right, the panel covers the model: it steps aside for the capture.
    var aside = Plugin.Cfg.OnRight;
    if (aside)
    {
      Native.HideWindow(_hwnd);
      Thread.Sleep(250);
    }
    byte[] png;
    try
    {
      png = group ?? GameShot.Capture(r);
    }
    finally
    {
      if (aside)
      {
        Native.ShowWindowQuietly(_hwnd);
      }
    }
    // The game's memory goes along, so the run page can pause before the game runs out (Memory.High).
    var json = JsonSerializer.Serialize(new { type = "shot", data = "data:image/png;base64," + Convert.ToBase64String(png), name, army,
      paints = paints.Select(p => new { hex = p.Hex, metal = Math.Round(p.Metal, 2) }), mem = Memory.UsedMb(), memLoad = Memory.SystemLoad(), memHigh = Memory.High });
    _controller?.CoreWebView2.PostWebMessageAsJson(json);
    Plugin.Logger.LogInfo($"Screenshot {r.Width}x{r.Height} of \"{name}\" ({army}) sent to the page ({png.Length / 1024} KB)");
  }

  static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
  {
    switch (msg)
    {
      case Native.WM_APP_RUN:
        _ctx?.Drain();
        return IntPtr.Zero;
      case Native.WM_SIZE:
        Fit();
        break;
      case Native.WM_CLOSE:
        // Alt+F4 on the panel only closes the panel.
        Driver.RunOnMain(Hide);
        return IntPtr.Zero;
    }
    return Native.DefWindowProc(hwnd, msg, wParam, lParam);
  }

  /// <summary>Runs posted work (including await continuations) on the browser thread, woken by a window message.</summary>
  sealed class UiContext : SynchronizationContext
  {
    readonly ConcurrentQueue<(SendOrPostCallback, object?)> _queue = new();
    IntPtr _hwnd;

    internal void Attach(IntPtr hwnd)
    {
      _hwnd = hwnd;
      Native.PostMessage(_hwnd, Native.WM_APP_RUN, IntPtr.Zero, IntPtr.Zero);
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
      _queue.Enqueue((d, state));
      if (_hwnd != IntPtr.Zero)
      {
        Native.PostMessage(_hwnd, Native.WM_APP_RUN, IntPtr.Zero, IntPtr.Zero);
      }
    }

    public override void Send(SendOrPostCallback d, object? state) => Post(d, state);

    internal void Drain()
    {
      while (_queue.TryDequeue(out var work))
      {
        try
        {
          work.Item1(work.Item2);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogError(e);
        }
      }
    }
  }
}
