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

  /// <summary>For coroutines (the native screenshot).</summary>
  internal static Driver? Instance;

  void Awake() => Instance = this;

  /// <summary>The game quits normally: the session's steps end with "exit clean" (crash notes, Session).</summary>
  void OnApplicationQuit() => Session.End();

  static readonly ConcurrentQueue<Action> MainQueue = new();
  /// <summary>Game objects may only be touched on Unity's main thread.</summary>
  internal static void RunOnMain(Action a) => MainQueue.Enqueue(a);

  static readonly List<(float At, Action Work)> Later = new();
  /// <summary>Main thread, after a pause (unscaled seconds).</summary>
  internal static void RunLater(float seconds, Action a) => RunOnMain(() => Later.Add((Time.unscaledTime + seconds, a)));

  float _nextScan;
  float _nextBlindScan;
  /// <summary>Dev (bridge "oldscans on"): the screen scans run on every screen, as before 0.9.1, to compare.</summary>
  internal static bool OldScans;
  bool _painterOpen;

  /// <summary>The Army Painter is open (for code outside the driver).</summary>
  internal static bool PainterOpen => Instance != null && Instance._painterOpen;

  static int _loadFrame = -1;
  static bool _loads;

  /// <summary>A battle is loading. Reading a mesh back from the graphics card then can wait forever (Dec 29: a skirmish with
  /// see-through parts hung in GraphicsBuffer.GetData), so battle meshes are only changed once it runs.</summary>
  internal static bool BattleLoads
  {
    get
    {
      if (_loadFrame != Time.frameCount)
      {
        _loadFrame = Time.frameCount;
        _loads = SchemeExtras.BattleHook.Manager?.IsLoading == true;
      }
      return _loads;
    }
  }

  string _lastCode = "";
  bool _hotkeyHeld;
  bool _saveHeld;
  bool _selectAllHeld, _selectModelHeld;
  bool _editHeld, _copyHeld, _pasteHeld, _dirtUpHeld, _dirtDownHeld;

  static void SayIf(string? text)
  {
    if (!string.IsNullOrEmpty(text))
    {
      StudioPanel.Say(text);
    }
  }
  bool _rightHeld;
  bool _mouseHeld;
  bool _nativeHeld;
  float _nextWaitingTry;
  bool _wasRun;
  bool _studioOpen;
  bool _freeKeyHeld;
  bool _hideKeyHeld;
  bool _uiKeyHeld;
  float _nextOwnTry;
  string _lastError = "";

  void Update()
  {
    // The performance report: the frame that just ended, then the mod's work in this one (Perf).
    Perf.Frame();
    var perf = Perf.Begin();
    try
    {
      Tick();
      // Beam Colours built in (does nothing when the standalone runs them or they're off).
      DoW4.BeamColours.Engine.Tick();
      // The shared Mods in multiplayer menu (drawn by one of the mods that carry it).
      DoW4.Shared.MultiplayerMenu.Tick();
    }
    finally
    {
      Perf.End(Perf.FrameWork, perf);
    }
  }

  void Timed(int id, Action a)
  {
    var t = Perf.Begin(id);
    Guard(a);
    Perf.End(id, t);
  }

  void Tick()
  {
    BattleWatch.Beat();
    if (Plugin.Cfg.Bare.Value)
    {
      // [Dev] Bare: the bridge and the report's screen names only.
      FrameProbe.Tick();
      Guard(DevBridge.Tick);
      if (Time.unscaledTime >= _nextScan)
      {
        _nextScan = Time.unscaledTime + 0.5f;
        Perf.SetScreen(SchemeExtras.BattleHook.Manager?.UiStateMachine?.CurrentStateId ?? "");
        Session.Tick();
      }
      return;
    }
    FrameProbe.Tick();
    Timed(Perf.DevBridgeTick, DevBridge.Tick);
    Timed(Perf.RimLightTick, RimLight.Tick);
    Timed(Perf.BattleAnimeTick, BattleAnime.Tick);
    Timed(Perf.StudioAnimeBattle, Studio.Anime.BattleFrame);
    Timed(Perf.RollCageTick, RollCage.Tick);
    Timed(Perf.SeeThroughTick, SeeThrough.Tick);
    var queued = Perf.Begin();
    while (MainQueue.TryDequeue(out var work))
    {
      Guard(work);
    }
    for (var i = Later.Count - 1; i >= 0; i--)
    {
      if (Time.unscaledTime >= Later[i].At)
      {
        var due = Later[i].Work;
        Later.RemoveAt(i);
        Guard(due);
      }
    }
    Perf.End(Perf.Queued, queued);
    // Building colour groups: one recoloured texture copy per frame (Painter and battles).
    Guard(BuildingGroups.Pump);
    // A screenshot run answers the game's pop-ups itself (it would otherwise keep redeeming behind one).
    // A screenshot run starting: the schemes the player has now are never cleaned up.
    var run = BrowserPanel.RunActive;
    if (run && (!_wasRun || SharingHooks.OwnSchemesMissing && Time.unscaledTime >= _nextOwnTry))
    {
      _nextOwnTry = Time.unscaledTime + 1f;
      Guard(SharingHooks.RememberOwnSchemes);
    }
    _wasRun = run;
    if (run)
    {
      Guard(() =>
      {
        if (PopUps.Open)
        {
          PopUps.Answer();
        }
        else if (SharingHooks.Waiting is { } code && !PopUps.Busy && Time.unscaledTime >= _nextWaitingTry)
        {
          // A short pause after the Painter settles before the next redeem.
          _nextWaitingTry = Time.unscaledTime + 1f;
          SharingHooks.Waiting = null;
          SharingHooks.ApplyCode(code);
        }
      });
    }
    if (Time.unscaledTime >= _nextScan)
    {
      _nextScan = Time.unscaledTime + 0.5f;
      using var check = Perf.Measure(Perf.ScreenCheck);
      // The Painter is open while its Basic / Advanced tab bar is on screen.
      var open = false;
      // Each of these looks through the whole scene (~25 ms a look): run twice a second everywhere, they made a hitch
      // on the half second in battles (~175 ms) and menus (~80 ms) (Bloomer, Dec 13). Now each runs only on the
      // game screen it is for; before the main menu (no screen name yet) all run.
      var ui = SchemeExtras.BattleHook.Manager?.UiStateMachine?.CurrentStateId ?? "";
      var any = ui == "" || OldScans;
      Perf.SetScreen(ui);
      Timed(Perf.CheckSession, () =>
      {
        Session.Tick();
        Studio.EditWatch.Tick(ui);
      });
      // No screen name yet (the game starting, a minute or more): the scans find nothing there, so every 5 s instead of
      // twice a second (Dan [RC]'s report, Dec 14: 52 ms twice a second while his game started).
      var blind = ui == "" && !OldScans;
      if (!blind || Time.unscaledTime >= _nextBlindScan)
      {
        if (blind)
        {
          _nextBlindScan = Time.unscaledTime + 5f;
        }
        if (any || ui.Contains("Painter"))
        {
          Timed(Perf.PainterTabScan, () => open = PainterTab.Ensure());
        }
        else
        {
          PainterTab.Hide();
        }
        if (any || ui.Contains("Campaign"))
        {
          Timed(Perf.CampaignScan, () => CampaignSwitch.Tick(ui));
        }
        else
        {
          CampaignSwitch.Hide();
        }
      }
      else
      {
        open = _painterOpen;
      }
      Guard(() => DecalNotice.Tick(ui));
      _painterOpen = open;
      if (!open)
      {
        // The Painter closed: the Studio puts the camera, lights and UI back.
        if (_studioOpen)
        {
          _studioOpen = false;
          Guard(Studio.PainterClosed);
          Guard(Studio.Blur.Show);
          Guard(StudioPanel.Hide);
#if DESK
          Guard(DeskPanel.Hide);
#endif
          Guard(BuildingSection.Hide);
          Guard(ModUi.HideButton);
          Guard(RemForgePanel.Home);
        }
        if (BrowserPanel.Visible)
        {
          BrowserPanel.Hide();
        }
        if (NativePanel.Visible)
        {
          NativePanel.Hide();
        }
        _lastCode = "";
        return;
      }
      Timed(Perf.CheckNewCode, WatchNewCode);
      Guard(Studio.KeepSharp);
      // Building colours: the rows for the army on show and the Painter's building painted (with or without the Studio
      // panel; its Building colours section and the Styles tab's sections read the rows).
      Guard(BuildingColours.PainterTick);
      Timed(Perf.CheckPalette, PaletteSection.Tick);
      Timed(Perf.CheckColorLibrary, ColorLibrary.Tick);
      Timed(Perf.CheckStudio, StudioPanel.Tick);
#if DESK
      Guard(DeskPanel.Tick);
#endif
      Guard(ModUi.Tick);
      Timed(Perf.CheckSchemeTiles, SchemeCopy.TilesTick);
      Timed(Perf.CheckPatternTiles, PatternTiles.Tick);
      _studioOpen = true;
      Timed(Perf.CheckNativePanel, NativePanel.Tick);
      if (BrowserPanel.Visible)
      {
        BrowserPanel.Reposition();
      }
    }
    if (!_painterOpen)
    {
      return;
    }
    using var painter = Perf.Measure(Perf.PainterOpen);
    Guard(PaletteSection.EveryFrame);
    Guard(NativePanel.EveryFrame);
    if (NativePanel.Visible)
    {
      // Clicking Basic or Advanced switches the Painter back: the panel makes way.
      var press = Native.KeyHeld(0x01);
      if (press && !_nativeHeld && Native.GameFocused())
      {
        Guard(() =>
        {
          if (PainterTab.HitsGameTab(Native.CursorInGame()))
          {
            NativePanel.Hide();
          }
        });
      }
      _nativeHeld = press;
    }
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
      if (BrowserPanel.Visible)
      {
        BrowserPanel.Hide();
      }
      else
      {
        Plugin.Cfg.TogglePanel();
      }
    }
    _hotkeyHeld = held;
    if (_painterOpen)
    {
      Guard(() => Studio.History.Tick(Typing()));
    }
    // My Palette: Ctrl+Shift+S saves the selected style; the mouse drags styles in and out and renames them.
    if (Native.GameFocused())
    {
      // The Studio's keys: free camera, a picture without the UI.
      var free = Native.KeyHeld(Plugin.Cfg.FreeCamVk.Value);
      if (free && !_freeKeyHeld)
      {
        Guard(Studio.FreeCam.Toggle);
      }
      _freeKeyHeld = free;
      var hide = Native.KeyHeld(Plugin.Cfg.HideUiVk.Value);
      if (hide && !_hideKeyHeld)
      {
        Guard(Studio.Photo.Save);
      }
      _hideKeyHeld = hide;
      var uiOff = Native.KeyHeld(Plugin.Cfg.UiOffVk.Value);
      if (uiOff && !_uiKeyHeld)
      {
        Guard(Studio.HideUi.Toggle);
      }
      _uiKeyHeld = uiOff;
      // Arrange mode: the mouse moves and turns parade copies.
      if (Studio.Parade.Arranging)
      {
        var press = Native.KeyHeld(0x01);
        var ctrl = Native.KeyHeld(0x11);
        Guard(() => Studio.Parade.Pointer(press, ctrl, Native.CursorInGame()));
      }
      var save = Native.KeyHeld(0x11) && Native.KeyHeld(0x10) && Native.KeyHeld(0x53);
      if (save && !_saveHeld)
      {
        Guard(() => Palette.SaveSelected(null));
      }
      _saveHeld = save;
      // Placing a decal: the next click on the model (DecalPlace), the right button cancels.
      if (_painterOpen)
      {
        var leftDown = Native.KeyHeld(0x01);
        var rightDown = Native.KeyHeld(0x02);
        var (tapLeft, tapRight) = Presses.Now(leftDown, rightDown);
        Guard(() => Studio.DecalPlace.Pointer(tapLeft, tapRight, tapLeft && Presses.DevAt is { } dev ? dev : Native.CursorInGame()));
        Presses.DevAt = tapLeft ? null : Presses.DevAt;
        Guard(() => Studio.Parts.Pointer(leftDown, rightDown, Native.CursorInGame()));
      }
      // Shift+A: every part of the unit (not while the free camera uses A, nor while a text field takes the key).
      var all = _painterOpen && Native.KeyHeld(0x10) && Native.KeyHeld(0x41) && !Native.KeyHeld(0x11) && !Studio.FreeCam.On && !Typing();
      if (all && !_selectAllHeld)
      {
        Guard(() => StudioPanel.Say(Studio.Parts.SelectAll()));
      }
      _selectAllHeld = all;
      // Ctrl+A: the parts of the model on show.
      var model = _painterOpen && Native.KeyHeld(0x11) && Native.KeyHeld(0x41) && !Native.KeyHeld(0x10) && !Studio.FreeCam.On && !Typing();
      if (model && !_selectModelHeld)
      {
        Guard(() => StudioPanel.Say(Studio.Parts.SelectAll(true)));
      }
      _selectModelHeld = model;
      // Style tools on the model (Studio.StyleTools): the label at the cursor; F edits the style under it, Ctrl+C copies
      // it, Ctrl+V paints the part under the cursor with it (Ctrl+Shift+V: that part's style takes its values);
      // PageUp / PageDown step the dirt of all styles. Off while the free camera or a text field has the keys.
      var cursor = Native.CursorInGame();
      if (_painterOpen)
      {
        Guard(() => Studio.StyleTools.Tick(cursor));
        Guard(() => Studio.SchemeAdjust.Tick(Native.KeyHeld(0x01)));
      }
      var keysFree = _painterOpen && Studio.StyleTools.On && !Studio.FreeCam.On && !Typing() && !StudioPanel.Over(cursor);
      var ctrlKey = Native.KeyHeld(0x11);
      var alt = Native.KeyHeld(0x12);
      var shiftKey = Native.KeyHeld(0x10);
      if (_painterOpen)
      {
        // Ctrl + right-drag tilts the model (Studio.Tilt).
        Guard(() => Studio.Tilt.Tick(cursor, ctrlKey && !Typing(), Native.KeyHeld(0x02), StudioPanel.Over(cursor)));
      }
      var edit = keysFree && !ctrlKey && !alt && !shiftKey && Native.KeyHeld(Plugin.Cfg.EditStyleVk.Value);
      if (edit && !_editHeld)
      {
        Guard(() => SayIf(Studio.StyleTools.Edit()));
      }
      _editHeld = edit;
      var copy = keysFree && Plugin.Cfg.StyleCopyKeys.Value && ctrlKey && !alt && Native.KeyHeld(0x43);
      if (copy && !_copyHeld)
      {
        Guard(() => SayIf(Studio.StyleTools.Copy()));
      }
      _copyHeld = copy;
      var paste = keysFree && Plugin.Cfg.StyleCopyKeys.Value && ctrlKey && !alt && Native.KeyHeld(0x56);
      if (paste && !_pasteHeld)
      {
        Guard(() => SayIf(Studio.StyleTools.Paste(shiftKey)));
      }
      _pasteHeld = paste;
      var dirtUp = keysFree && !ctrlKey && !alt && Native.KeyHeld(Plugin.Cfg.DirtUpVk.Value);
      if (dirtUp && !_dirtUpHeld)
      {
        Guard(() => Studio.SchemeAdjust.Step(Studio.SchemeAdjust.Kind.Dirt, 1));
      }
      _dirtUpHeld = dirtUp;
      var dirtDown = keysFree && !ctrlKey && !alt && Native.KeyHeld(Plugin.Cfg.DirtDownVk.Value);
      if (dirtDown && !_dirtDownHeld)
      {
        Guard(() => Studio.SchemeAdjust.Step(Studio.SchemeAdjust.Kind.Dirt, -1));
      }
      _dirtDownHeld = dirtDown;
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

  /// <summary>After the game's update: the Studio's free camera has the last word on the camera.</summary>
  void LateUpdate()
  {
    if (_painterOpen)
    {
      using var late = Perf.Measure(Perf.LateWork);
      Guard(Studio.FollowStage);
      Guard(WideScreen.Tick);
      Guard(Studio.Pose.Tick);
      Guard(Studio.TPose.Hold);
      Guard(Units.HoldCentre);
      Guard(Studio.PieceLayers.Hold);
      Guard(MaskClean.Hold);
      if (Plugin.Cfg.FeatureRiders.Value)
      {
        Guard(Studio.Riders.Hold);
      }
      Guard(Studio.Weapons.Hold);
      if (Plugin.Cfg.FeatureDropPodDoors.Value)
      {
        Guard(Studio.Pod.Hold);
      }
      Guard(Studio.Tilt.HoldLift);
      Guard(Studio.Tilt.HoldLiftCamera);
      Guard(RemForgePanel.Tick);
      Guard(Studio.TitanSize.Prepare);
      Guard(Studio.TitanSize.Hold);
      Guard(Studio.UnitData.Tick);
      Guard(StudioPanel.FitScroll);
      Guard(StudioPanel.Mark);
      Guard(Studio.Parade.Tick);
      Guard(Studio.FreeCam.LateUpdate);
      Guard(ModUi.Hold);
      var cursorNow = Native.CursorInGame();
      Guard(() => ModUi.Place(cursorNow));
      if (Studio.HideUi.On)
      {
        Guard(Studio.HideUi.Hold);
      }
    }
  }

  /// <summary>A text field has the keyboard (a scheme name, a search box).</summary>
  static bool Typing()
  {
    var go = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
    var input = go == null ? null : go.GetComponent<TMPro.TMP_InputField>();
    return input != null && input.isFocused;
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
    // A code made just now: the scheme's decal changes go with it to the site.
    if (code.Length >= 4 && SharingHooks.GenerateClicked)
    {
      Guard(() =>
      {
        var scheme = vm._getScheme?.Invoke() ?? SharingHooks.Painter?.SelectedPreset?.SchemeData;
        if (scheme != null)
        {
          Studio.DecalShare.Created(code, scheme.Identifier);
        }
      });
    }
    if (code.Length >= 4 && SharingHooks.GenerateClicked && Plugin.Cfg.OpenUploadOnNewCode.Value)
    {
      SharingHooks.GenerateClicked = false;
      Plugin.Logger.LogInfo($"New scheme code {code}: opening Upload");
      if (Plugin.Cfg.NativePanel.Value)
      {
        NativePanel.ShowShare();
      }
      else
      {
        var tags = NativePanel.ModTags(SharingHooks.Shown().Item2);
        BrowserPanel.Show(Plugin.Cfg.ShareUrl(code) + (tags != "" ? "&mods=" + Uri.EscapeDataString(tags) : ""));
      }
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
