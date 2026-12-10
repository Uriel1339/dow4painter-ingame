using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// The Studio's buttons, floating on the right of the Painter's model view (left of the game's own right-hand column):
/// camera, pose, lighting, parade and a picture without the UI (see Studio). A "STUDIO" tab folds it away. Shown while
/// the Painter is open. Unity thread only.
/// </summary>
internal static class StudioPanel
{
  static GameObject? _root;
  static RectTransform? _panel;
  static GameObject? _body;
  // The scroll area around the sections and what it scrolls (Andreas, Dec 9: "make the diorama/camera menu scrollable
  // not just usable by collapsing all the other unused stuff").
  static RectTransform? _scrollRow, _content;
  static GameObject? _head;
  static bool _open = true;
  static TextMeshProUGUI? _freeLabel;
  static TextMeshProUGUI? _speedLabel;
  static TextMeshProUGUI? _poseLabel;
  static TextMeshProUGUI? _pauseLabel;
  static TextMeshProUGUI? _poseSpeed;
  static TextMeshProUGUI? _ridersLabel;
  static TextMeshProUGUI? _podLabel;
  static GameObject? _podRow;
  static TextMeshProUGUI? _removeLabel;
  static TextMeshProUGUI? _arrangeLabel;
  static TextMeshProUGUI? _pickedLabel;
  static TextMeshProUGUI? _modelLabel;
  static GameObject? _picked;
  static GameObject? _blocker;
  // A clear layer over the scene while the pointer is on the picked decal (drag, wheel): the Painter neither turns nor
  // selects then.
  static GameObject? _decalBlocker;
  static TextMeshProUGUI? _formationLabel;
  static TextMeshProUGUI? _uiLabel;
  static TextMeshProUGUI? _status;
  static Slider? _timeline;
  static TextMeshProUGUI? _timeLabel;
  static bool _settingTimeline;
  static TextMeshProUGUI? _sceneLabel;
  static TextMeshProUGUI? _decalLabel;
  static Slider? _patternSizeSlider;
  static TextMeshProUGUI? _patternSizeLabel;
  static TextMeshProUGUI? _decalToggleLabel;
  static TextMeshProUGUI? _decalResetLabel, _decalMoveLabel, _decalPlaceLabel, _decalSymbolLabel, _decalHint;
  static Image? _decalSymbol;
  static TextMeshProUGUI? _decalUndoLabel, _decalRingLabel, _decalTileLabel;
  static TextMeshProUGUI? _armyTypeLabel;
  static TextMeshProUGUI? _symbolGridLabel;
  static RectTransform? _symbolGrid;
  static GameObject? _decalsSection;
  // The grid's cells (symbol index, -1 the army's own) and the symbol list they were made for.
  static readonly List<(int Symbol, Image Back)> SymbolCells = new();
  static object? _gridFor;
  static RectTransform? _ring;
  static Image? _ringImage;
  static TextMeshProUGUI? _playLabel;
  static TextMeshProUGUI? _heightLabel;
  static TextMeshProUGUI? _effectGroupLabel;
  static TextMeshProUGUI? _effectLabel;
  static TextMeshProUGUI? _freezeEffectsLabel;
  static TextMeshProUGUI? _dioramaLabel;
  static GameObject? _busy;
  static readonly Dictionary<string, Image> LightButtons = new();
  static Image? _battleButton;
  static TextMeshProUGUI? _battleLabel;
  static int _battleIndex;
  static string? _battleFor;
  static bool _settingTuners;
  static readonly List<(Slider Slider, TextMeshProUGUI Value, Func<float> Position, Func<string> Text)> Tuners = new();
  static float _sayUntil;

  /// <summary>No text fields in the Studio: the free camera's keys never type anywhere.</summary>
  internal static bool Typing => false;

  internal static bool Visible => _root != null && !_root.WasCollected && _root.activeSelf;

  /// <summary>Twice a second while the Painter is open.</summary>
  internal static void Tick()
  {
    if (!Plugin.Cfg.StudioEnabled.Value)
    {
      Hide();
      return;
    }
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    // Out of the way while the Painter's scheme list or a pop-up is open.
    var cover = ListOpen() || PopUps.Open;
    _root!.SetActive(!cover);
    Place();
    // A new model: its own animations; a hidden model stays hidden when the Painter loads another one.
    Studio.Pose.Refresh();
    Studio.DecalStore.Tick();
    if (Studio.Parade.ModelHidden)
    {
      Studio.Parade.ShowModel(false);
    }
    Refresh();
  }

  internal static void Hide()
  {
    if (_root != null && !_root.WasCollected)
    {
      _root.SetActive(false);
    }
  }

  internal static void ShowDecalBlocker(bool on)
  {
    if (_decalBlocker != null && !_decalBlocker.WasCollected && _decalBlocker.activeSelf != on)
    {
      _decalBlocker.SetActive(on);
    }
  }

  /// <summary>The pointer (screen pixels from the bottom left) is on the picked decal's gold ring.</summary>
  internal static bool OverPickedDecal(Vector2 at) =>
    _ring != null && !_ring.WasCollected && _ring.gameObject.activeSelf && _mark is { } m && Vector2.Distance(at, m.At) <= Mathf.Max(m.Radius, 14f)
    && !Over(at);

  /// <summary>Arrange mode: a clear layer over the scene takes the clicks, so the Painter doesn't select or turn.</summary>
  internal static void ShowBlocker(bool on) => _blocker?.SetActive(on);

  /// <summary>The pointer (screen pixels from the bottom left) is over the Studio's panel.</summary>
  internal static bool Over(Vector2 at) => _panel != null && _root != null && _root.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_panel, at, null);

  /// <summary>A line under the buttons for a few seconds.</summary>
  internal static void Say(string text)
  {
    if (_status != null && !_status.WasCollected)
    {
      _status.text = text;
      _sayUntil = Time.unscaledTime + 4f;
    }
    Plugin.Logger.LogInfo("Studio: " + text);
  }

  static void Build()
  {
    Font ??= NativeFont();
    _root = new GameObject("DoW4Painter_Studio");
    Object.DontDestroyOnLoad(_root);
    var canvas = Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    canvas.sortingOrder = 4990;
    var scaler = Add<CanvasScaler>(_root);
    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    scaler.referenceResolution = new Vector2(1920, 1080);
    scaler.matchWidthOrHeight = 1f;
    Add<GraphicRaycaster>(_root);

    var blocker = Node("Blocker", _root.transform);
    blocker.anchorMin = Vector2.zero;
    blocker.anchorMax = Vector2.one;
    blocker.offsetMin = Vector2.zero;
    blocker.offsetMax = Vector2.zero;
    Add<Image>(blocker.gameObject).color = Clear;
    _blocker = blocker.gameObject;
    _blocker.SetActive(false);
    var decalBlocker = Node("DecalBlocker", _root.transform);
    decalBlocker.anchorMin = Vector2.zero;
    decalBlocker.anchorMax = Vector2.one;
    decalBlocker.offsetMin = Vector2.zero;
    decalBlocker.offsetMax = Vector2.zero;
    Add<Image>(decalBlocker.gameObject).color = Clear;
    _decalBlocker = decalBlocker.gameObject;
    _decalBlocker.SetActive(false);
    // The gold ring over the picked decal (Mark), under the panel.
    _ring = Node("DecalRing", _root.transform);
    _ring.anchorMin = Vector2.zero;
    _ring.anchorMax = Vector2.zero;
    _ring.pivot = new Vector2(0.5f, 0.5f);
    _ringImage = Add<Image>(_ring.gameObject);
    _ringImage.sprite = RingSprite();
    _ringImage.raycastTarget = false;
    _ring.gameObject.SetActive(false);
    _panel = Node("Panel", _root.transform);
    Add<Image>(_panel.gameObject).color = PanelColor;
    Frame(_panel.gameObject, FrameColor);
    var v = Add<VerticalLayoutGroup>(_panel.gameObject);
    v.padding = new RectOffset(10, 10, 8, 8);
    v.spacing = 6;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;
    var fit = Add<ContentSizeFitter>(_panel.gameObject);
    fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

    var head = Row(_panel, 26);
    _head = head.gameObject;
    var title = Label(head, "Studio", 18, Gold);
    title.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
    Flex(title.gameObject, true);
    Btn(head, "–", () =>
    {
      _open = !_open;
      _body?.SetActive(_open);
    }, 28, Look.Link);

    // The sections scroll inside a masked viewport, as tall as they are but no further than the screen's bottom.
    var scrollRow = Row(_panel, 100);
    scrollRow.GetComponent<HorizontalLayoutGroup>().spacing = 4;
    _scrollRow = scrollRow;
    _body = scrollRow.gameObject;
    var viewport = Node("Viewport", scrollRow);
    Flex(viewport.gameObject, true);
    Add<Image>(viewport.gameObject).color = Clear;
    Add<RectMask2D>(viewport.gameObject);
    var body = Column(viewport, "Body");
    body.anchorMin = new Vector2(0, 1);
    body.anchorMax = new Vector2(1, 1);
    body.pivot = new Vector2(0.5f, 1);
    body.anchoredPosition = Vector2.zero;
    body.sizeDelta = Vector2.zero;
    Add<ContentSizeFitter>(body.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    _content = body;
    var scroll = Add<ScrollRect>(viewport.gameObject);
    scroll.content = body;
    scroll.viewport = viewport;
    scroll.horizontal = false;
    scroll.vertical = true;
    scroll.movementType = ScrollRect.MovementType.Clamped;
    scroll.inertia = false;
    scroll.scrollSensitivity = 40;
    var track = Node("Scrollbar", scrollRow);
    Width(track.gameObject, 6);
    Add<Image>(track.gameObject).color = new Color(1, 1, 1, 0.06f);
    var slide = Node("Sliding Area", track);
    Stretch(slide, 0);
    var handle = Node("Handle", slide);
    Stretch(handle, 0);
    var handleImage = Add<Image>(handle.gameObject);
    handleImage.color = new Color(Gold.r, Gold.g, Gold.b, 0.7f);
    var bar = Add<Scrollbar>(track.gameObject);
    bar.handleRect = handle;
    bar.targetGraphic = handleImage;
    bar.direction = Scrollbar.Direction.BottomToTop;
    scroll.verticalScrollbar = bar;
    scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

    var camera = Section(body, "Camera", true);
    var cam = Row(camera, 28);
    _freeLabel = Btn(cam, "Free camera", Studio.FreeCam.Toggle, 0, Look.Normal).label;
    Btn(cam, "Battlefield", Studio.FreeCam.BattlefieldView, 0, Look.Normal);
    var speed = Row(camera, 26);
    Btn(speed, "–", () => Studio.FreeCam.Speed = Mathf.Max(0.25f, Studio.FreeCam.Speed / 1.5f), 30, Look.Normal);
    _speedLabel = Label(speed, "", 14, TextColor, TextAlignmentOptions.Center);
    Flex(_speedLabel.gameObject, true);
    Btn(speed, "+", () => Studio.FreeCam.Speed = Mathf.Min(40f, Studio.FreeCam.Speed * 1.5f), 30, Look.Normal);
    var hint = Label(camera, "WASD move · Q/E down, up · right mouse look · Shift fast · F8", 12, Muted);
    hint.enableWordWrapping = true;
    Height(hint.gameObject, 30);

    Line(body);
    var poseSection = Section(body, "Pose", true);
    var pose = Row(poseSection, 28);
    Btn(pose, "<", () => PoseBy(-1), 30, Look.Normal);
    _poseLabel = Label(pose, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_poseLabel.gameObject, true);
    Btn(pose, ">", () => PoseBy(1), 30, Look.Normal);
    var frames = Row(poseSection, 28);
    Btn(frames, "–1", () => FrameBy(-1), 40, Look.Normal);
    _pauseLabel = Btn(frames, "Pause", () => Studio.Pose.SetPaused(!Studio.Pose.Paused), 0, Look.Normal).label;
    Btn(frames, "+1", () => FrameBy(1), 40, Look.Normal);
    var speedRow = Row(poseSection, 26);
    Btn(speedRow, "–", () => Studio.Pose.ChangeSpeed(1 / 1.5f), 30, Look.Normal);
    _poseSpeed = Label(speedRow, "", 14, TextColor, TextAlignmentOptions.Center);
    Flex(_poseSpeed.gameObject, true);
    Btn(speedRow, "+", () => Studio.Pose.ChangeSpeed(1.5f), 30, Look.Normal);
    Btn(speedRow, "Default", Studio.Pose.Default, 80, Look.Normal);
    // FentaRino's requests (Dec 9): every part selected at once, and riders apart from their rides (lifted or hidden; a
    // T-pose didn't help: the models' bind poses keep riders seated and infantry crouched).
    var partsRow = Row(poseSection, 26);
    Btn(partsRow, "Select all (Shift+A)", () => Say(Studio.Parts.SelectAll()), 0, Look.Normal);
    _ridersLabel = Btn(partsRow, "Riders: seated", Studio.Riders.Cycle, 0, Look.Normal).label;
    // Drop pods: doors up or down (shown only for units with doors).
    var podRow = Row(poseSection, 26);
    _podLabel = Btn(podRow, "Doors: open", Studio.Pod.Toggle, 0, Look.Normal).label;
    _podRow = podRow.gameObject;
    // The timeline: drag to the exact moment of the clip (the model, or the picked copy).
    var timeRow = Row(poseSection, 20);
    _timeline = Slide(timeRow, f =>
    {
      if (_settingTimeline)
      {
        return;
      }
      if (Studio.Parade.HasPicked && Studio.Parade.PickedIsLive)
      {
        Studio.Parade.ScrubPicked(f);
      }
      else
      {
        Studio.Pose.Scrub(f);
      }
    });
    _timeLabel = Label(timeRow, "", 12, Muted, TextAlignmentOptions.MidlineRight);
    Width(_timeLabel.gameObject, 74);

    Line(body);
    var light = Section(body, "Light", true);
    var lights1 = Row(light, 26);
    var lights2 = Row(light, 26);
    for (var i = 0; i < Studio.Lighting.Presets.Length; i++)
    {
      var name = Studio.Lighting.Presets[i].Name;
      var (img, _) = Btn(i < 2 ? lights1 : lights2, name, () => Studio.Lighting.Apply(name), 0, Look.Normal);
      LightButtons[name] = img;
    }

    var scene = Row(light, 26);
    Btn(scene, "<", () => Studio.Scenes.Next(-1), 30, Look.Normal);
    _sceneLabel = Label(scene, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_sceneLabel.gameObject, true);
    Btn(scene, ">", () => Studio.Scenes.Next(1), 30, Look.Normal);
    // A battle's light (Cinder's Pit ships with the mod): picked with the arrows, used at once.
    var battle = Row(light, 26);
    Btn(battle, "<", () => BattleBy(-1), 30, Look.Normal);
    (_battleButton, _battleLabel) = Btn(battle, "", () => BattleBy(0), 0, Look.Normal);
    Btn(battle, ">", () => BattleBy(1), 30, Look.Normal);

    Line(body);
    var adjust = Section(body, "Adjust light", false);
    Tuner(adjust, "Brightness", f => Studio.Lighting.Brightness = (f - 0.5f) * 4f, true,
      () => Studio.Lighting.Brightness / 4f + 0.5f, () => Studio.Lighting.Brightness == 0 ? "0" : $"{Studio.Lighting.Brightness:+0.0;-0.0}");
    Tuner(adjust, "Colour", f => Studio.Lighting.Saturation = (f - 0.5f) * 100f, true,
      () => Studio.Lighting.Saturation / 100f + 0.5f, () => $"{Studio.Lighting.Saturation:+0;-0;0}");
    Tuner(adjust, "Warmth", f => Studio.Lighting.Warmth = (f - 0.5f) * 80f, true,
      () => Studio.Lighting.Warmth / 80f + 0.5f, () => $"{Studio.Lighting.Warmth:+0;-0;0}");
    // Sun strength from a quarter to four times, the middle as the light has it.
    Tuner(adjust, "Sun", f => Studio.Lighting.SunStrength = Mathf.Pow(4f, (f - 0.5f) * 2f), false,
      () => Mathf.Log(Studio.Lighting.SunStrength, 4f) / 2f + 0.5f, () => $"x{Studio.Lighting.SunStrength:0.0#}");
    Tuner(adjust, "Sun height", f => Studio.Lighting.SunHeight = 5f + f * 85f, false,
      () => (Studio.Lighting.SunAngles.Height - 5f) / 85f, () => $"{Studio.Lighting.SunAngles.Height:0}°");
    Tuner(adjust, "Sun turn", f => Studio.Lighting.SunTurn = (f - 0.5f) * 360f, false,
      () => Studio.Lighting.SunAngles.Turn / 360f + 0.5f, () => $"{Studio.Lighting.SunAngles.Turn:0}°");
    var resetRow = Row(adjust, 24);
    Btn(resetRow, "Reset", Studio.Lighting.ResetSliders, 0, Look.Normal);

    Line(body);
    var parade = Section(body, "Parade", true);
    var parade1 = Row(parade, 28);
    Btn(parade1, "Add copy", Studio.Parade.AddCopy, 0, Look.Normal);
    _removeLabel = Btn(parade1, "Undo", Studio.Parade.RemoveLast, 80, Look.Normal).label;
    Btn(parade1, "Clear", Studio.Parade.Clear, 70, Look.Normal);
    var parade2 = Row(parade, 28);
    Btn(parade2, "Every unit", () => Studio.Parade.EveryUnit(false), 0, Look.Normal);
    Btn(parade2, "Variants", () => Studio.Parade.EveryUnit(true), 0, Look.Normal);
    var parade3 = Row(parade, 26);
    _formationLabel = Btn(parade3, "", Studio.Parade.NextFormation, 0, Look.Normal).label;
    _arrangeLabel = Btn(parade3, "Arrange", () => Studio.Parade.SetArranging(!Studio.Parade.Arranging), 0, Look.Normal).label;
    // While arranging: the picked copy.
    var picked = Column(parade, "Picked");
    _picked = picked.gameObject;
    _pickedLabel = Label(picked, "", 13, Gold);
    Height(_pickedLabel.gameObject, 18);
    var pickRow = Row(picked, 26);
    Btn(pickRow, "-15°", () => Studio.Parade.Turn(-15), 52, Look.Normal);
    Btn(pickRow, "+15°", () => Studio.Parade.Turn(15), 52, Look.Normal);
    Btn(pickRow, "Replace", Studio.Parade.Replace, 0, Look.Normal);
    var pickRow2 = Row(picked, 26);
    _playLabel = Btn(pickRow2, "Freeze", Studio.Parade.TogglePlay, 0, Look.Normal).label;
    _heightLabel = Btn(pickRow2, "Height", Studio.Parade.ToggleHeight, 0, Look.Normal).label;
    Btn(pickRow2, "Ground", Studio.Parade.Ground, 64, Look.Normal);
    var arrangeHint = Label(picked, "Click a copy, drag to move, Ctrl+drag to turn. The Pose arrows and -1/+1 pose the picked copy. Replace: the model on show takes its place.", 12, Muted);
    arrangeHint.enableWordWrapping = true;
    Height(arrangeHint.gameObject, 44);
    var parade4 = Row(parade, 26);
    Btn(parade4, "Repaint", Studio.Parade.Repaint, 0, Look.Normal);
    _modelLabel = Btn(parade4, "Hide model", () => Studio.Parade.ShowModel(Studio.Parade.ModelHidden), 0, Look.Normal).label;

    Line(body);
    var effectsSection = Section(body, "Effects", false);
    var group = Row(effectsSection, 26);
    Btn(group, "<", () => Studio.Effects.NextGroup(-1), 30, Look.Normal);
    _effectGroupLabel = Label(group, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_effectGroupLabel.gameObject, true);
    Btn(group, ">", () => Studio.Effects.NextGroup(1), 30, Look.Normal);
    var effect = Row(effectsSection, 26);
    Btn(effect, "<", () => Studio.Effects.Next(-1), 30, Look.Normal);
    _effectLabel = Label(effect, "", 12, TextColor, TextAlignmentOptions.Center);
    _effectLabel.enableWordWrapping = false;
    _effectLabel.overflowMode = TextOverflowModes.Ellipsis;
    Flex(_effectLabel.gameObject, true);
    Btn(effect, ">", () => Studio.Effects.Next(1), 30, Look.Normal);
    var effects = Row(effectsSection, 26);
    Btn(effects, "Place", Studio.Effects.Place, 0, Look.Normal);
    _freezeEffectsLabel = Btn(effects, "Freeze all", Studio.Parade.FreezeEffects, 0, Look.Normal).label;
    Btn(effects, "Clear", Studio.Parade.ClearEffects, 60, Look.Normal);

    var diorama = Section(body, "Diorama", false);
    var pick = Row(diorama, 26);
    Btn(pick, "<", () => Studio.Diorama.Next(-1), 30, Look.Normal);
    _dioramaLabel = Label(pick, "", 12, TextColor, TextAlignmentOptions.Center);
    _dioramaLabel.enableWordWrapping = false;
    _dioramaLabel.overflowMode = TextOverflowModes.Ellipsis;
    Flex(_dioramaLabel.gameObject, true);
    Btn(pick, ">", () => Studio.Diorama.Next(1), 30, Look.Normal);
    var load = Row(diorama, 26);
    Btn(load, "Load", () => Studio.Diorama.Load(false), 0, Look.Normal);
    Btn(load, "Fill layout", () => Studio.Diorama.Load(true), 0, Look.Normal);
    var save = Row(diorama, 26);
    Btn(save, "Save as new", Studio.Diorama.Save, 0, Look.Normal);
    Btn(save, "Delete", Studio.Diorama.Delete, 70, Look.Normal);
    var dioramaHint = Label(diorama, "Load: the same units again. Fill layout: the army open now in the saved places.", 12, Muted);
    dioramaHint.enableWordWrapping = true;
    Height(dioramaHint.gameObject, 30);

    Line(body);
    // Any size for the mod's patterns, on the style being edited (PatternSize).
    var patternSize = Section(body, "Pattern size", false);
    var sizeRow = Row(patternSize, 20);
    _patternSizeSlider = Slide(sizeRow, f =>
    {
      if (!_settingTuners)
      {
        PatternSize.Set(f);
      }
    });
    var sizeButtons = Row(patternSize, 24);
    foreach (var (label, scale) in new[] { ("S", 4f), ("M", 2f), ("L", 1f), ("XL", 0.5f) })
    {
      Btn(sizeButtons, label, () => PatternSize.SetScale(scale), 0, Look.Normal);
    }
    _patternSizeLabel = Label(patternSize, "", 12, Muted, TextAlignmentOptions.Center);
    Height(_patternSizeLabel.gameObject, 18);

    Line(body);
    // Decals (Andreas, Dec 8-9): the unit's decals, each with its own symbol, moved in fine steps, new ones placed by a
    // click. Saved with the scheme (and by the mod, as the game rebuilds decal places when a scheme loads).
    var decals = Section(body, "Decals", false);
    var newRow = Row(decals, 30);
    _decalPlaceLabel = Btn(newRow, "+ New decal", () => Studio.DecalPlace.Arm("add"), 0, Look.Primary).label;
    // Andreas, Dec 10: "we also need a disable decal ring button ... it is unclear how to make it go away".
    _decalRingLabel = Btn(newRow, "Ring: on", () => Plugin.Cfg.DecalRing.Value = !Plugin.Cfg.DecalRing.Value, 104, Look.Normal).label;
    var decalPick = Row(decals, 26);
    Btn(decalPick, "<", () => Studio.Decals.Pick(-1), 30, Look.Normal);
    _decalLabel = Label(decalPick, "", 12, TextColor, TextAlignmentOptions.Center);
    _decalLabel.enableWordWrapping = false;
    _decalLabel.overflowMode = TextOverflowModes.Ellipsis;
    Flex(_decalLabel.gameObject, true);
    Btn(decalPick, ">", () => Studio.Decals.Pick(1), 30, Look.Normal);
    var symbolRow = Row(decals, 30);
    var thumb = Node("Symbol", symbolRow);
    Width(thumb.gameObject, 28);
    _decalSymbol = Add<Image>(thumb.gameObject);
    _decalSymbol.preserveAspect = true;
    Btn(symbolRow, "<", () => Studio.Decals.Act(i => Studio.Decals.SymbolBy(i, -1)), 30, Look.Normal);
    _decalSymbolLabel = Label(symbolRow, "", 12, TextColor, TextAlignmentOptions.Center);
    _decalSymbolLabel.enableWordWrapping = false;
    _decalSymbolLabel.overflowMode = TextOverflowModes.Ellipsis;
    Flex(_decalSymbolLabel.gameObject, true);
    Btn(symbolRow, ">", () => Studio.Decals.Act(i => Studio.Decals.SymbolBy(i, 1)), 30, Look.Normal);
    // Every symbol as a picture to click (Andreas, Dec 10: "an image selection like the 'all army decals' one").
    var gridHead = Row(decals, 22);
    _symbolGridLabel = Btn(gridHead, "Show all symbols", () => _symbolGrid?.gameObject.SetActive(!_symbolGrid.gameObject.activeSelf), 0, Look.Link).label;
    _symbolGrid = Node("Symbols", decals);
    var grid = Add<GridLayoutGroup>(_symbolGrid.gameObject);
    grid.cellSize = new Vector2(38, 38);
    grid.spacing = new Vector2(4, 4);
    grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
    grid.constraintCount = 6;
    _symbolGrid.gameObject.SetActive(false);
    _decalsSection = decals.gameObject;
    // Another army's decal type on every unit (Black Templars' cross on all knees: one type, one symbol, one colour).
    var armyRow = Row(decals, 26);
    Btn(armyRow, "<", () => Studio.Decals.ArmyPickBy(-1), 30, Look.Normal);
    _armyTypeLabel = Label(armyRow, "", 12, TextColor, TextAlignmentOptions.Center);
    _armyTypeLabel.enableWordWrapping = false;
    _armyTypeLabel.overflowMode = TextOverflowModes.Ellipsis;
    Flex(_armyTypeLabel.gameObject, true);
    Btn(armyRow, ">", () => Studio.Decals.ArmyPickBy(1), 30, Look.Normal);
    var armyAdd = Row(decals, 24);
    Btn(armyAdd, "Add this army decal type to all units", () => Say(Studio.Decals.AddArmyType()), 0, Look.Link);
    var decalMove = Row(decals, 26);
    Btn(decalMove, "Left", () => Studio.Decals.Nudge(Vector2.left), 0, Look.Normal);
    Btn(decalMove, "Up", () => Studio.Decals.Nudge(Vector2.up), 0, Look.Normal);
    Btn(decalMove, "Down", () => Studio.Decals.Nudge(Vector2.down), 0, Look.Normal);
    Btn(decalMove, "Right", () => Studio.Decals.Nudge(Vector2.right), 0, Look.Normal);
    var decalSize = Row(decals, 26);
    Btn(decalSize, "Smaller", () => Studio.Decals.Act(i => Studio.Decals.Resize(i, 1 / Studio.Decals.SizeStep)), 0, Look.Normal);
    Btn(decalSize, "Bigger", () => Studio.Decals.Act(i => Studio.Decals.Resize(i, Studio.Decals.SizeStep)), 0, Look.Normal);
    Btn(decalSize, "-5°", () => Studio.Decals.Act(i => Studio.Decals.Turn(i, -Studio.Decals.TurnStep)), 40, Look.Normal);
    Btn(decalSize, "+5°", () => Studio.Decals.Act(i => Studio.Decals.Turn(i, Studio.Decals.TurnStep)), 40, Look.Normal);
    var decalShow = Row(decals, 26);
    Btn(decalShow, "In", () => Studio.Decals.Sink(1), 0, Look.Normal);
    Btn(decalShow, "Out", () => Studio.Decals.Sink(-1), 0, Look.Normal);
    _decalToggleLabel = Btn(decalShow, "Hide", () => Studio.Decals.Act(Studio.Decals.Toggle), 0, Look.Normal).label;
    // Tiling: the symbol repeated across and down the decal (fill a pauldron with small icons).
    var decalTile = Row(decals, 26);
    Btn(decalTile, "-", () => Studio.Decals.TileBy(-1, 0), 26, Look.Normal);
    Btn(decalTile, "+", () => Studio.Decals.TileBy(1, 0), 26, Look.Normal);
    _decalTileLabel = Label(decalTile, "", 12, TextColor, TextAlignmentOptions.Center);
    _decalTileLabel.enableWordWrapping = false;
    _decalTileLabel.overflowMode = TextOverflowModes.Ellipsis;
    Flex(_decalTileLabel.gameObject, true);
    Btn(decalTile, "-", () => Studio.Decals.TileBy(0, -1), 26, Look.Normal);
    Btn(decalTile, "+", () => Studio.Decals.TileBy(0, 1), 26, Look.Normal);
    var decalWhere = Row(decals, 26);
    _decalResetLabel = Btn(decalWhere, "Reset", () => Studio.Decals.Act(Studio.Decals.Reset), 0, Look.Normal).label;
    _decalMoveLabel = Btn(decalWhere, "Move to click", () => Studio.DecalPlace.Arm("move"), 0, Look.Normal).label;
    _decalUndoLabel = Btn(decalWhere, "Undo", () => Say(Studio.Decals.Undo()), 0, Look.Normal).label;
    _decalHint = Label(decals, "", 12, Muted);
    _decalHint.enableWordWrapping = true;
    Height(_decalHint.gameObject, 74);

    Line(body);
    var photo = Row(body, 30);
    _uiLabel = Btn(photo, "Picture (F7)", Studio.Photo.Save, 0, Look.Primary).label;
    Btn(photo, "UI off (F6)", Studio.HideUi.Toggle, 110, Look.Normal);
    var folder = Row(body, 22);
    Btn(folder, "Open the pictures folder", Studio.Photo.OpenFolder, 0, Look.Link);

    var busy = Row(body, 26);
    _busy = busy.gameObject;
    Btn(busy, "Stop", Studio.Parade.Cancel, 0, Look.Normal);
    _busy.SetActive(false);
    _status = Label(body, "", 13, Muted);
    _status.enableWordWrapping = true;
    Height(_status.gameObject, 34);
    _root.SetActive(false);
    Plugin.Logger.LogInfo("Studio panel built");
  }

  /// <summary>The symbol grid's cells: the army's own first, then every symbol the army can pick; the picked decal's
  /// symbol shows gold.</summary>
  static void FillGrid()
  {
    var list = Studio.Decals.Symbols();
    if (list.Count > 0 && _gridFor != list)
    {
      for (var i = _symbolGrid!.childCount - 1; i >= 0; i--)
      {
        Object.Destroy(_symbolGrid.GetChild(i).gameObject);
      }
      SymbolCells.Clear();
      _gridFor = list;
      SymbolCell(-1, null, "Army's own");
      for (var i = 0; i < list.Count; i++)
      {
        SymbolCell(i, Studio.Decals.ThumbFor(list[i]), Studio.Decals.SymbolLabel(i));
      }
    }
    var current = Studio.Decals.PickedSymbol();
    foreach (var (symbol, back) in SymbolCells)
    {
      back.color = symbol == current ? new Color(0.62f, 0.5f, 0.22f, 1f) : SymbolBack;
    }
  }

  static void SymbolCell(int symbol, Sprite? sprite, string name)
  {
    var r = Node("Symbol", _symbolGrid!);
    var back = Add<Image>(r.gameObject);
    back.color = SymbolBack;
    Frame(r.gameObject, LineColor);
    var b = Add<Button>(r.gameObject);
    b.targetGraphic = back;
    b.onClick.AddListener((UnityEngine.Events.UnityAction)(() =>
    {
      Studio.Decals.SetSymbol(Studio.Decals.Picked, symbol);
      Say(Studio.Decals.Blocked is { Length: > 0 } why ? why : "Symbol: " + name);
    }));
    if (sprite != null)
    {
      var pic = Node("Picture", r);
      Stretch(pic, 4);
      var img = Add<Image>(pic.gameObject);
      img.sprite = sprite;
      img.preserveAspect = true;
      img.raycastTarget = false;
    }
    else
    {
      var label = Label(r, name, 9, TextColor, TextAlignmentOptions.Center);
      label.enableWordWrapping = true;
      label.overflowMode = TextOverflowModes.Truncate;
      Stretch(label.rectTransform, 2);
    }
    SymbolCells.Add((symbol, back));
  }

  // A mid grey behind the symbols, as the Painter's own decal grid has, so dark and light symbols both show.
  static readonly Color SymbolBack = new(0.36f, 0.36f, 0.37f, 1f);

  static (Vector2 At, float Radius)? _mark;

  /// <summary>Every frame: a gold ring over the picked decal while the Decals section is open (the model is re-read every
  /// third frame).</summary>
  internal static void Mark()
  {
    if (_ring == null || _ring.WasCollected || _ringImage == null)
    {
      return;
    }
    var t = Studio.Decals.PickedPlace;
    // While the Decals section is open, and a moment after a slot is picked in the Painter's own decal list. Not while
    // it's switched off, nor while the freehand brush is on (a stroke starting on the ring would drag the decal).
    var on = _open && _root != null && _root.activeSelf && _decalsSection != null && t != null
      && Plugin.Cfg.DecalRing.Value && !Studio.DecalShare.Freehand.BrushOn
      && (_decalsSection.activeInHierarchy || Time.unscaledTime - Studio.DecalStore.SlotPickedAt < 3f)
      && Studio.Decals.Blocked == "";
    if (!on)
    {
      _mark = null;
      _ring.gameObject.SetActive(false);
      return;
    }
    if (_mark == null || Time.frameCount % 3 == 0)
    {
      _mark = Studio.DecalPlace.Marker(t!);
    }
    if (_mark is not { } m)
    {
      _ring.gameObject.SetActive(false);
      return;
    }
    var k = 1080f / Mathf.Max(1, Screen.height);
    _ring.anchoredPosition = m.At * k;
    var size = Mathf.Max(28f, (m.Radius * 2f + 12f) * k);
    _ring.sizeDelta = new Vector2(size, size);
    _ringImage.color = Studio.DecalPlace.Hovering ? Color.white : new Color(Gold.r, Gold.g, Gold.b, 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 4f));
    _ring.gameObject.SetActive(true);
  }

  /// <summary>A ring: gold in a thin dark rim, so it shows on light and dark paint.</summary>
  static Sprite RingSprite()
  {
    const int n = 128;
    var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "DoW4Painter_ring", hideFlags = HideFlags.DontUnloadUnusedAsset };
    for (var y = 0; y < n; y++)
    {
      for (var x = 0; x < n; x++)
      {
        var d = Mathf.Sqrt((x - 63.5f) * (x - 63.5f) + (y - 63.5f) * (y - 63.5f));
        var gold = Mathf.Clamp01(2.5f - Mathf.Abs(d - 58f));
        var rim = Mathf.Clamp01(4.5f - Mathf.Abs(d - 58f)) * 0.6f;
        tex.SetPixel(x, y, gold > 0 ? new Color(1, 1, 1, gold) : new Color(0, 0, 0, rim));
      }
    }
    tex.Apply(false, true);
    var s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
    s.hideFlags = HideFlags.DontUnloadUnusedAsset;
    return s;
  }

  /// <summary>A section of the Studio: its caption folds and unfolds it (the panel outgrew the screen).</summary>
  static RectTransform Section(RectTransform body, string title, bool open)
  {
    var head = Row(body, 18);
    var caption = Label(head, title, 13, Muted);
    caption.fontStyle = FontStyles.UpperCase;
    Flex(caption.gameObject, true);
    var sign = Label(head, open ? "–" : "+", 14, Muted, TextAlignmentOptions.MidlineRight);
    Width(sign.gameObject, 20);
    var content = Column(body, title);
    content.gameObject.SetActive(open);
    var b = Add<Button>(head.gameObject);
    b.onClick.AddListener((UnityEngine.Events.UnityAction)(() =>
    {
      var now = !content.gameObject.activeSelf;
      content.gameObject.SetActive(now);
      sign.text = now ? "–" : "+";
    }));
    Add<Image>(head.gameObject).color = Clear;
    return content;
  }

  /// <summary>Pose arrows: the picked parade copy while arranging, else the model on show.</summary>
  static void PoseBy(int by)
  {
    if (Studio.Parade.HasPicked)
    {
      Studio.Parade.Repose(by, 0);
    }
    else
    {
      Studio.Pose.Next(by);
    }
  }

  static void FrameBy(int frames)
  {
    if (Studio.Parade.HasPicked)
    {
      Studio.Parade.Repose(0, frames);
    }
    else
    {
      Studio.Pose.Step(frames);
    }
  }

  /// <summary>The Painter's scheme list covers the middle of the screen while it's open (closed, it stays active off view).</summary>
  static bool ListOpen()
  {
    var es = UnityEngine.EventSystems.EventSystem.current;
    if (es == null)
    {
      return false;
    }
    var data = new UnityEngine.EventSystems.PointerEventData(es) { position = new Vector2(Screen.width * 0.55f, Screen.height * 0.5f) };
    var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
    es.RaycastAll(data, hits);
    for (var i = 0; i < hits.Count && i < 4; i++)
    {
      for (var t = hits[i].gameObject?.transform; t != null; t = t.parent)
      {
        if (t.name.StartsWith("PresetSelector") || t.name.StartsWith("MenuModule_ScrollGrid_PainterPresets"))
        {
          return true;
        }
      }
    }
    return false;
  }

  /// <summary>On screen: active, and not faded out by a canvas group above it (the Painter fades its scheme list).</summary>
  static bool Shown(GameObject? go)
  {
    if (go == null || !go.activeInHierarchy)
    {
      return false;
    }
    foreach (var c in go.GetComponentsInParent(Il2CppInterop.Runtime.Il2CppType.Of<CanvasGroup>(), true))
    {
      var g = c.Cast<CanvasGroup>();
      if (g.alpha < 0.05f)
      {
        return false;
      }
      if (g.ignoreParentGroups)
      {
        break;
      }
    }
    return true;
  }

  /// <summary>Every frame: the scroll area as tall as the sections, at most down to the bottom of the screen (the canvas is
  /// 1080 units high; the panel's top sits at StudioTop, under it the header and the panel's padding).</summary>
  internal static void FitScroll()
  {
    if (_scrollRow == null || _scrollRow.WasCollected || _content == null || !_open)
    {
      return;
    }
    var max = 1080f * (1f - Plugin.Cfg.StudioTop.Value) - 26 - 6 - 16 - 24;
    var h = Mathf.Clamp(_content.rect.height, 40, Mathf.Max(120, max));
    var l = _scrollRow.GetComponent<LayoutElement>();
    if (l != null && Mathf.Abs(l.preferredHeight - h) > 0.5f)
    {
      l.preferredHeight = h;
      l.minHeight = h;
    }
  }

  /// <summary>Just left of the Painter's right-hand column (Studio settings).</summary>
  static void Place()
  {
    if (_panel == null)
    {
      return;
    }
    var c = Plugin.Cfg;
    var right = c.StudioRight.Value;
    var width = c.StudioWidth.Value;
    _panel.anchorMin = new Vector2(right - width, 1f - c.StudioTop.Value);
    _panel.anchorMax = new Vector2(right, 1f - c.StudioTop.Value);
    _panel.pivot = new Vector2(0.5f, 1f);
    _panel.anchoredPosition = Vector2.zero;
    _panel.sizeDelta = new Vector2(0, _panel.sizeDelta.y);
  }

  static void Refresh()
  {
    if (_freeLabel == null)
    {
      return;
    }
    _freeLabel.text = Studio.FreeCam.On ? "Free cam: on" : "Free camera";
    _freeLabel.color = Studio.FreeCam.On ? Gold : TextColor;
    _speedLabel!.text = $"Speed {Studio.FreeCam.Speed:0.#} m/s";
    _poseLabel!.text = Studio.Parade.HasPicked ? "Copy: " + Studio.Parade.PickedPose.Split(" · ").Last() : Studio.Pose.Name;
    _pauseLabel!.text = Studio.Pose.Paused ? "Play" : "Pause";
    _ridersLabel!.text = Studio.Riders.Label;
    var pod = Studio.Pod.Has;
    if (_podRow != null && _podRow.activeSelf != pod)
    {
      _podRow.SetActive(pod);
    }
    _podLabel!.text = Studio.Pod.Label;
    _podLabel.color = Studio.Pod.Closed ? Gold : TextColor;
    _poseSpeed!.text = $"Speed {Studio.Pose.Speed:0.##}x";
    _formationLabel!.text = Studio.Parade.Formation + (Studio.Parade.Count > 0 ? $" ({Studio.Parade.Count})" : "");
    _arrangeLabel!.text = Studio.Parade.Arranging ? "Arranging" : "Arrange";
    _arrangeLabel.color = Studio.Parade.Arranging ? Gold : TextColor;
    _removeLabel!.text = Studio.Parade.Selected != "" ? "Remove" : "Undo";
    _picked?.SetActive(Studio.Parade.Arranging);
    _pickedLabel!.text = Studio.Parade.Selected == "" ? "Nothing picked"
      : "Picked: " + Studio.Parade.Selected + (Studio.Parade.PickedFromOtherArmy ? " (another army)" : "");
    _modelLabel!.text = Studio.Parade.ModelHidden ? "Show model" : "Hide model";
    _uiLabel!.text = "Picture (F7)";
    _sceneLabel!.text = "Scene: " + Studio.Scenes.Current;
    _playLabel!.text = Studio.Parade.PickedPlaying ? "Freeze" : "Play";
    _heightLabel!.text = Studio.Parade.HeightUnlocked ? "Height: free" : "Height: locked";
    _heightLabel.color = Studio.Parade.HeightUnlocked ? Gold : TextColor;
    _effectGroupLabel!.text = Studio.Effects.GroupName;
    _effectLabel!.text = Studio.Effects.Current;
    _freezeEffectsLabel!.text = Studio.Parade.EffectsFrozen ? "Play all" : "Freeze all";
    _dioramaLabel!.text = Studio.Diorama.Current;
    _decalLabel!.text = Studio.Decals.PickedName;
    _decalResetLabel!.text = Studio.Decals.PickedIsFree ? "Delete" : "Reset";
    _decalSymbolLabel!.text = Studio.Decals.SymbolName;
    var sprite = Studio.Decals.SymbolSprite;
    _decalSymbol!.sprite = sprite;
    _decalSymbol.enabled = sprite != null;
    var gridOpen = _symbolGrid != null && _symbolGrid.gameObject.activeSelf;
    _symbolGridLabel!.text = gridOpen ? "Hide the symbols" : "Show all symbols";
    if (gridOpen)
    {
      FillGrid();
    }
    _decalPlaceLabel!.text = Studio.DecalPlace.Armed == "add" ? "Click the model (right-click cancels)" : "+ New decal";
    _decalHint!.text = Studio.Decals.Hint;
    _armyTypeLabel!.text = Studio.Decals.ArmyTypeName;
    var undos = Studio.Decals.UndoCount;
    _decalUndoLabel!.text = undos > 0 ? $"Undo {undos}" : "Undo";
    _decalRingLabel!.text = Plugin.Cfg.DecalRing.Value ? "Ring: on" : "Ring: off";
    _decalTileLabel!.text = Studio.Decals.TilingText;
    _decalUndoLabel.color = undos > 0 ? TextColor : Muted;
    _decalMoveLabel!.text = Studio.DecalPlace.Armed == "move" ? "Click the model…" : "Move to click";
    _decalMoveLabel.color = Studio.DecalPlace.Armed == "move" ? Gold : TextColor;
    PatternSize.Tick();
    _patternSizeLabel!.text = PatternSize.Text;
    _settingTuners = true;
    _patternSizeSlider!.SetValueWithoutNotify(PatternSize.Position);
    _settingTuners = false;
    _decalToggleLabel!.text = Studio.Decals.Blocked == "" && Studio.Decals.Hidden(Studio.Decals.Picked) ? "Show" : "Hide";
    var (t, length) = Studio.Parade.HasPicked && Studio.Parade.PickedIsLive ? Studio.Parade.PickedProgress : Studio.Pose.Progress;
    _settingTimeline = true;
    var fraction = length > 0 ? (float)(t / length) : 0f;
    _timeline!.SetValueWithoutNotify(Studio.Parade.PickedIsEffect ? Mathf.Sqrt(fraction) : fraction);
    _settingTimeline = false;
    _timeLabel!.text = length > 0 ? $"{t:0.00} / {length:0.00} s" : "–";
    foreach (var (name, img) in LightButtons)
    {
      img.color = name == Studio.Lighting.Current ? new Color(0.35f, 0.28f, 0.12f, 1f) : ButtonColor;
    }
    var battles = Studio.BattleLight.List;
    // A new backdrop: the battle light of its biome comes up first (Andreas, Dec 9: one for each scene).
    if (Studio.Scenes.Loaded != _battleFor)
    {
      _battleFor = Studio.Scenes.Loaded;
      var match = battles.FindIndex(f => f.Backdrop() == _battleFor);
      if (match >= 0)
      {
        _battleIndex = match;
      }
    }
    var battleName = battles.Count == 0 ? "" : Studio.BattleLight.Prefix + battles[Math.Clamp(_battleIndex, 0, battles.Count - 1)].Name;
    _battleLabel!.text = battles.Count == 0 ? "No battle lights" : battleName;
    _battleButton!.color = battleName != "" && battleName == Studio.Lighting.Current ? new Color(0.35f, 0.28f, 0.12f, 1f) : ButtonColor;
    _settingTuners = true;
    foreach (var (slider, value, position, text) in Tuners)
    {
      slider.SetValueWithoutNotify(Mathf.Clamp01(position()));
      value.text = text();
    }
    _settingTuners = false;
    // A running job shows what it's doing (after any message), with its Stop button.
    _busy?.SetActive(Studio.Parade.Busy);
    if (_status != null && (_sayUntil == 0 || Time.unscaledTime > _sayUntil))
    {
      _sayUntil = 0;
      _status.text = Studio.Parade.Busy ? Studio.Parade.Activity : "";
    }
  }

  /// <summary>A light slider: its name, the slider and its value.</summary>
  static void Tuner(RectTransform parent, string name, Action<float> set, bool picture, Func<float> position, Func<string> text)
  {
    var row = Row(parent, 20);
    var label = Label(row, name, 12, Muted, TextAlignmentOptions.MidlineLeft);
    Width(label.gameObject, 76);
    var slider = Slide(row, f =>
    {
      if (_settingTuners)
      {
        return;
      }
      set(f);
      Studio.Lighting.Adjusted(picture);
    });
    var value = Label(row, "", 12, Muted, TextAlignmentOptions.MidlineRight);
    Width(value.gameObject, 44);
    Tuners.Add((slider, value, position, text));
  }

  /// <summary>The next battle light (<paramref name="by"/> = ±1), or the one shown (0), used at once.</summary>
  static void BattleBy(int by)
  {
    var list = Studio.BattleLight.List;
    if (list.Count == 0)
    {
      Say("No battle lights yet.");
      return;
    }
    _battleIndex = ((_battleIndex + by) % list.Count + list.Count) % list.Count;
    Studio.Lighting.Apply(Studio.BattleLight.Prefix + list[_battleIndex].Name);
  }

  /// <summary>The game's font, from any label on screen.</summary>
  static TMP_FontAsset? NativeFont()
  {
    foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<TMP_Text>(), FindObjectsSortMode.None))
    {
      var t = obj.Cast<TMP_Text>();
      if (t.isActiveAndEnabled && t.font != null)
      {
        return t.font;
      }
    }
    return null;
  }
}
