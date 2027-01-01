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
  static GameObject? _notice;
  // "Update dow4painter.com scheme" (Studio.SiteUpdate): under the notice while the scheme on show has a code with extras.
  static GameObject? _update;
  static TextMeshProUGUI? _updateLabel, _updateLine;
  const float UpdateHeight = 26 + 6 + 30;
  static TextMeshProUGUI? _noticeText;
  static TextMeshProUGUI? _previewLabel, _effectGridLabel, _effectPageLabel, _effectPickedLabel;
  static RectTransform? _effectGrid;
  static GameObject? _effectPageRow;
  static int _effectPage;
  const int EffectsPerPage = 40;
  static TextMeshProUGUI? _tiltLabel;
  static TextMeshProUGUI? _liftLabel;
  static ScrollRect? _scroll;
  static RectTransform? _remForgeRow;
#if DESK
  static bool DeskOn => Plugin.Cfg.Desk.Value;
  static RectTransform? _deskRow;
  static TextMeshProUGUI? _deskLabel;
#else
  const bool DeskOn = false;
#endif
  static RectTransform? _titanRow;
  static TextMeshProUGUI? _titanLabel;
  static TextMeshProUGUI? _remForgeLabel;
  const float NoticeHeight = 34;
  const string FileNote = "Decals: this scheme's file has other decal places than the Painter's record (saved without the mod, or copied). You see the record; Save writes it to the file.";
  const string EarlyNote = "Experimental: The Lion and the Astra Militarum are early additions. Expect rough edges; feedback is welcome (dow4painter.com or Nexus).";
  static bool _open = true;
  static TextMeshProUGUI? _freeLabel;
  static TextMeshProUGUI? _speedLabel;
  static TextMeshProUGUI? _poseLabel;
  static TextMeshProUGUI? _pauseLabel;
  static TextMeshProUGUI? _poseSpeed;
  static TextMeshProUGUI? _ridersLabel;
  static TextMeshProUGUI? _tposeLabel;
  static TextMeshProUGUI? _weaponsLabel;
  static TextMeshProUGUI? _cageLabel, _sentinelCageLabel;
  static GameObject? _cageRow, _warsuitCageBtn, _sentinelCageBtn;
  static TextMeshProUGUI? _podLabel;
  static GameObject? _podRow;
  static TextMeshProUGUI? _removeLabel;
  static TextMeshProUGUI? _arrangeLabel;
  static TextMeshProUGUI? _pickedLabel;
  static TextMeshProUGUI? _modelLabel;
  static GameObject? _picked;
  static GameObject? _blocker;
  static TextMeshProUGUI? _partLabel;
  static TextMeshProUGUI? _clickAddsLabel;
  static TextMeshProUGUI? _undoKeyLabel;
  static TextMeshProUGUI? _quickBodyLabel;
  static TextMeshProUGUI? _quickKindLabel;
  static TextMeshProUGUI? _boxLabel;
  static RectTransform? _box;
  // A clear layer over the scene while the pointer is on the picked decal (drag, wheel): the Painter neither turns nor
  // selects then.
  static GameObject? _decalBlocker;
  static TextMeshProUGUI? _formationLabel;
  static TextMeshProUGUI? _squadRoleLabel;
  static TextMeshProUGUI? _squadLabel, _squadOrderLabel, _squadLookLabel, _squadBackLabel, _squadPreviewLabel, _squadPickTitle, _squadPageLabel;
  static GameObject? _squadBack, _squadPick;
  static readonly (Image img, TextMeshProUGUI label)[] _squadPickRows = new (Image, TextMeshProUGUI)[SquadLooks.PickRows];
  static TextMeshProUGUI? _uiLabel;
  static TextMeshProUGUI? _decalNamesLabel;
  static TextMeshProUGUI? _status;
  static Slider? _timeline;
  static TextMeshProUGUI? _timeLabel;
  static bool _settingTimeline;
  static TextMeshProUGUI? _sceneLabel;
  static TextMeshProUGUI? _decalLabel;
  static Slider? _patternSizeSlider;
  static Slider? _seeSlider;
  static TextMeshProUGUI? _seeLabel, _seeScopeLabel;
  static int _seeWanted = -1;
  static float _seeAt;
  static TextMeshProUGUI? _patternSizeLabel;
  static TextMeshProUGUI? _decalToggleLabel;
  static TextMeshProUGUI? _decalResetLabel, _decalMoveLabel, _decalPlaceLabel, _decalSymbolLabel, _decalHint;
  static Image? _decalSymbol;
  static readonly TextMeshProUGUI?[] _decalHideLabels = new TextMeshProUGUI?[4];
  static TextMeshProUGUI? _baseArmyLabel;
  static TextMeshProUGUI? _decalUndoLabel, _decalRingLabel, _decalArrowsLabel, _decalTileLabel, _decalSizeLabel, _decalLayerLabel, _decalFinishLabel, _decalSeeLabel, _animeLabel, _animeComicLabel, _animeRimLabel, _animeScopeLabel;
  static TextMeshProUGUI? _backgroundLabel, _lampLabel, _lampColourLabel, _painterLightsLabel;
  static TextMeshProUGUI? _armyTypeLabel;
  static TextMeshProUGUI? _symbolArmyLabel, _decalCopyLabel, _pasteModeLabel;
  static TextMeshProUGUI? _symbolGridLabel;
  static RectTransform? _symbolGrid;
  static GameObject? _decalsSection;
  // The Mods section (line, head, rows) and its rows: a label per SchemeExtras toggle.
  static RectTransform? _modsBox;
  static GameObject[]? _modsParts;
  static readonly List<(SchemeExtras.Toggle Toggle, TextMeshProUGUI Label)> ModRows = new();
  static readonly List<(SchemeExtras.ColourRow Row, TextMeshProUGUI Caption, TextMeshProUGUI Stock, List<(string Hex, Outline Frame)> Swatches, ColourPicker Picker)> ModColours = new();
  // The Building colours section (BuildingColours): head, content and the rule under them; its rows, the note for
  // schemes that aren't the player's, and the rows' "Scheme" lines.
  const string BuildingsTitle = "Building colours";
  static GameObject[]? _buildingsParts;
  static RectTransform? _buildingsBox;
  static GameObject? _buildingsNote;
  static int _buildingsVersion = -1;
  static bool _schemeLines;
  // Folded by its header this session (it opens whenever it appears otherwise), and the header's +/– sign.
  static bool _buildingsFolded;
  static TextMeshProUGUI? _buildingsSign;
  static readonly List<(BuildingColours.PanelRow Row, TextMeshProUGUI Caption, TextMeshProUGUI Stock, List<(int Pick, Image Img, Outline Frame)> Swatches, GameObject SchemeLine, ColourPicker Picker)> BuildingRows = new();
  // What a building row's swatches pick: the four fixed colours, then the scheme's own three (filled in by
  // RefreshBuildings). Every row's ColourPicker holds this same array, so a scheme colour counts as a swatch there too.
  static readonly string[] BuildingPicks = BuildingColours.Swatches.Concat(new[] { "", "", "" }).ToArray();
  // The grid's cells (symbol index, -1 the army's own) and the symbol list they were made for.
  static readonly List<(int Symbol, Image Back)> SymbolCells = new();
  // The symbol grid's names for the hover label (with [Painter] DecalNames on).
  static readonly List<(RectTransform Rect, string Name)> SymbolTips = new();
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
    // A panel drag that lost its end (its panel hidden mid-drag) ends once the button is up.
    PanelPlaces.Watch();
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
    using (Perf.Measure(Perf.PanelCover))
    {
      var cover = ListOpen() || PopUps.Open;
      _root!.SetActive(!cover);
    }
    using (Perf.Measure(Perf.PanelPlace))
    {
      Place();
    }
    // A new model: its own animations; a hidden model stays hidden when the Painter loads another one.
    using (Perf.Measure(Perf.PanelModel))
    {
      Studio.Pose.Refresh();
      Studio.DecalStore.Tick();
      Studio.Anime.Tick();
      Studio.PhotoStudio.Tick();
      AutoParts.Tick();
      if (Studio.Parade.ModelHidden)
      {
        Studio.Parade.ShowModel(false);
      }
    }
    using (Perf.Measure(Perf.PanelRefresh))
    {
      Refresh();
    }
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

  /// <summary>Box select's rectangle between two screen points (pixels from the bottom left).</summary>
  internal static void ShowBox(Vector2 a, Vector2 b)
  {
    if (_box == null || _box.WasCollected)
    {
      return;
    }
    var k = Tall / Mathf.Max(1, Screen.height);
    _box.anchoredPosition = Vector2.Min(a, b) * k;
    _box.sizeDelta = new Vector2(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y)) * k;
    _box.gameObject.SetActive(true);
  }

  internal static void HideBox()
  {
    if (_box != null && !_box.WasCollected)
    {
      _box.gameObject.SetActive(false);
    }
  }

  /// <summary>The pointer (screen pixels from the bottom left) is over the Studio's panel.</summary>
  /// <summary>The panel's rectangle in screen pixels (overlay canvas), or null while it's hidden.</summary>
  internal static Rect? ScreenRect()
  {
    if (_panel == null || _root == null || !_root.activeSelf)
    {
      return null;
    }
    var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
    _panel.GetWorldCorners(corners);
    return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
  }

  /// <summary>For the bridge: scrolls the panel (1 top, 0 bottom).</summary>
  internal static string ScrollTo(float at)
  {
    if (_scroll == null || _scroll.WasCollected)
    {
      return "no panel";
    }
    _scroll.verticalNormalizedPosition = Mathf.Clamp01(at);
    return $"scrolled to {_scroll.verticalNormalizedPosition:0.00}";
  }

  // While a panel is dragged the pointer counts as on the panel (no parade pick, decal or box select where it can't follow).
  internal static bool Over(Vector2 at) => PanelPlaces.Dragging
    || !ModUi.Hidden && _panel != null && _root != null && _root.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_panel, at, null);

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

  /// <summary>The line under the New decal button also says how to stop.</summary>
  internal static void HintCancel()
  {
    if (_decalSaid != null && !_decalSaid.WasCollected)
    {
      _decalSaid.text += "\n<size=11>Right-click cancels, drag beside the model to turn it</size>";
    }
  }

  /// <summary>A line about placing a decal, also right under the New decal button.</summary>
  internal static void SayDecal(string text)
  {
    Say(text);
    if (_decalSaid != null && !_decalSaid.WasCollected)
    {
      _decalSaid.text = text;
      _decalSaid.gameObject.SetActive(text != "");
      _decalSaidUntil = Time.unscaledTime + 6f;
    }
  }

  static TextMeshProUGUI? _decalSaid;
  static float _decalSaidUntil;

  static void Build()
  {
    Font ??= MostUsedFont();
    Sections.Clear();
    ModRows.Clear();
    ModColours.Clear();
    BuildingRows.Clear();
    _buildingsVersion = -1;
    ShowRows.Clear();
    _root = new GameObject("DoW4Painter_Studio");
    Object.DontDestroyOnLoad(_root);
    var canvas = Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    canvas.sortingOrder = 4990;
    Scaler(_root);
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
    // Box select's rectangle.
    _box = Node("SelectBox", _root.transform);
    _box.anchorMin = Vector2.zero;
    _box.anchorMax = Vector2.zero;
    _box.pivot = Vector2.zero;
    var boxImage = Add<Image>(_box.gameObject);
    boxImage.color = new Color(Gold.r, Gold.g, Gold.b, 0.12f);
    boxImage.raycastTarget = false;
    Frame(_box.gameObject, Gold);
    _box.gameObject.SetActive(false);
    // The gold ring over the picked decal (Mark), under the panel.
    _ring = Node("DecalRing", _root.transform);
    _ring.anchorMin = Vector2.zero;
    _ring.anchorMax = Vector2.zero;
    _ring.pivot = new Vector2(0.5f, 0.5f);
    _ringImage = Add<Image>(_ring.gameObject);
    _ringImage.sprite = RingSprite();
    _ringImage.raycastTarget = false;
    _ring.gameObject.SetActive(false);
    DecalGizmo.Build(_root.transform.Cast<RectTransform>());
    // The style label at the cursor (StyleTools): a swatch and the style's name, surface, source and part count.
    _tip = Node("StyleTip", _root.transform);
    _tip.anchorMin = Vector2.zero;
    _tip.anchorMax = Vector2.zero;
    _tip.pivot = new Vector2(0, 1);
    var tipBack = Add<Image>(_tip.gameObject);
    tipBack.color = PanelColor;
    tipBack.raycastTarget = false;
    Frame(_tip.gameObject, FrameColor);
    var tipRow = Add<HorizontalLayoutGroup>(_tip.gameObject);
    tipRow.padding = new RectOffset(7, 9, 5, 5);
    tipRow.spacing = 7;
    tipRow.childControlWidth = true;
    tipRow.childControlHeight = true;
    tipRow.childForceExpandWidth = false;
    tipRow.childForceExpandHeight = false;
    var tipFit = Add<ContentSizeFitter>(_tip.gameObject);
    tipFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
    tipFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    var swatch = Node("Swatch", _tip);
    _tipSwatch = Add<Image>(swatch.gameObject);
    _tipSwatch.raycastTarget = false;
    Frame(swatch.gameObject, FrameColor);
    Width(swatch.gameObject, 22);
    Height(swatch.gameObject, 22);
    _tipText = Label(_tip, "", 13, TextColor);
    _tipText.raycastTarget = false;
    _tipText.enableWordWrapping = false;
    _tip.gameObject.SetActive(false);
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
    // The title bar drags the panel (PanelPlaces); the header, the minimum scroll area and the padding stay on screen.
    PanelPlaces.Grip(head, _panel, PanelPlaces.Studio, Place, KeepOnScreen);

    // Early additions (The Lion, the Astra Militarum): a note under the title while one is on show (Andreas, Dec 13:
    // "add a notice when lion model or guard faction is selected that the features are experimental and early").
    var notice = Label(_panel, EarlyNote, 12, Gold);
    notice.enableWordWrapping = true;
    Height(notice.gameObject, NoticeHeight);
    _notice = notice.gameObject;
    _noticeText = notice;
    _notice.SetActive(false);

    var update = Column(_panel, "Site update");
    _update = update.gameObject;
    _updateLabel = Btn(Row(update, 26), "", Studio.SiteUpdate.Click, 0, Look.Normal).label;
    _updateLine = Label(update, "", 11, Muted);
    _updateLine.enableWordWrapping = true;
    Height(_updateLine.gameObject, 30);
    _update.SetActive(false);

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
    _scroll = scroll;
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
    var tilt = Row(camera, 26);
    _tiltLabel = Btn(tilt, Studio.Tilt.Label, Studio.Tilt.Toggle, 0, Look.Normal).label;
    Btn(tilt, "Level", () => Say(Studio.Tilt.Level()), 70, Look.Normal);
    // Lift: the model off the ground (flying poses, jump packs); click the label to put it down.
    var lift = Row(camera, 26);
    Btn(lift, "–", () => Studio.Tilt.LiftBy(-1), 30, Look.Normal);
    _liftLabel = Btn(lift, Studio.Tilt.LiftText, Studio.Tilt.Ground, 0, Look.Normal).label;
    Btn(lift, "+", () => Studio.Tilt.LiftBy(1), 30, Look.Normal);
    var hint = Label(camera, "Ctrl + right-drag tilts the model · Lift: Shift for 50 cm steps, click to land · Free camera: WASD move · Q/E down, up · right mouse look · Shift fast · F8", 12, Muted);
    hint.enableWordWrapping = true;
    Height(hint.gameObject, 44);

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
    // FentaRino's requests (Dec 9): every part selected at once, and riders apart from their rides (lifted or hidden).
    var partsRow = Row(poseSection, 26);
    Btn(partsRow, "All parts (Shift+A)", () => Say(Studio.Parts.SelectAll()), 0, Look.Normal);
    Btn(partsRow, "Model (Ctrl+A)", () => Say(Studio.Parts.SelectAll(true)), 0, Look.Normal);
    _ridersLabel = Btn(partsRow, "Riders: seated", Studio.Riders.Cycle, 0, Look.Normal).label;
    // T-pose built from the skeleton and weapons out of the hands (Andreas, Dec 19).
    var tposeRow = Row(poseSection, 26);
    _tposeLabel = Btn(tposeRow, "T-pose: off", Studio.TPose.Toggle, 0, Look.Normal).label;
    _weaponsLabel = Btn(tposeRow, "Weapons: shown", Studio.Weapons.Cycle, 0, Look.Normal).label;
    // Roll cages off per scheme, the Tactical Warsuit's and the Scout Sentinel's: for the scheme on show, in the
    // Painter and on that army's vehicles in battles (Andreas, Dec 19).
    // Dec 22 (Andreas: options only on the units they fit, as the Armoury's Cockpit): each on its own unit only.
    var cageRow = Row(poseSection, 26);
    _cageRow = cageRow.gameObject;
    var warsuitCage = Btn(cageRow, "Warsuit cage: on", () => RollCage.Toggle(RollCage.Kind.Warsuit), 0, Look.Normal);
    _cageLabel = warsuitCage.label;
    _warsuitCageBtn = warsuitCage.img.gameObject;
    var sentinelCage = Btn(cageRow, "Sentinel cage: on", () => RollCage.Toggle(RollCage.Kind.Sentinel), 0, Look.Normal);
    _sentinelCageLabel = sentinelCage.label;
    _sentinelCageBtn = sentinelCage.img.gameObject;
    // Every part one by one (Magos SpongeBob, Dec 10), and a box dragged over the model (Discord, Dec 10).
    var listRow = Row(poseSection, 26);
    Btn(listRow, "<", () => Say(Studio.Parts.Step(-1, false)), 30, Look.Normal);
    _partLabel = Label(listRow, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_partLabel.gameObject, true);
    Btn(listRow, ">", () => Say(Studio.Parts.Step(1, false)), 30, Look.Normal);
    var listRow2 = Row(poseSection, 26);
    Btn(listRow2, "Add this part", () => Say(Studio.Parts.Step(0, true)), 0, Look.Normal);
    Btn(listRow2, "Clear", () => Say(Studio.Parts.ClearKept()), 64, Look.Normal);
    var listRow3 = Row(poseSection, 26);
    _clickAddsLabel = Btn(listRow3, "Click adds: off", Studio.Parts.ToggleClickAdds, 0, Look.Normal).label;
    // Undo on the selected parts alone (Andreas, Dec 31), and what a plain Ctrl+Z means while parts are selected.
    var partUndoRow = Row(poseSection, 26);
    Btn(partUndoRow, "Undo on this part (Ctrl+Alt+Z)", () => Say(Studio.History.UndoParts()), 0, Look.Normal);
    var undoKeyRow = Row(poseSection, 26);
    _undoKeyLabel = Btn(undoKeyRow, "Ctrl+Z: whole scheme", () =>
    {
      Plugin.Cfg.UndoSelectedPart.Value = !Plugin.Cfg.UndoSelectedPart.Value;
      Say(Plugin.Cfg.UndoSelectedPart.Value ? "Ctrl+Z now undoes only the selected part, or the whole scheme with nothing selected" : "Ctrl+Z now undoes the whole scheme");
    }, 0, Look.Normal).label;
    // Quick select: a body part and a kind of material (Andreas, Dec 11).
    var quickBody = Row(poseSection, 26);
    Btn(quickBody, "<", () => Studio.Parts.PickBody(-1), 30, Look.Normal);
    _quickBodyLabel = Label(quickBody, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_quickBodyLabel.gameObject, true);
    Btn(quickBody, ">", () => Studio.Parts.PickBody(1), 30, Look.Normal);
    var quickKind = Row(poseSection, 26);
    Btn(quickKind, "<", () => Studio.Parts.PickKind(-1), 30, Look.Normal);
    _quickKindLabel = Label(quickKind, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_quickKindLabel.gameObject, true);
    Btn(quickKind, ">", () => Studio.Parts.PickKind(1), 30, Look.Normal);
    var quickGo = Row(poseSection, 26);
    Btn(quickGo, "Select these", () => Say(Studio.Parts.SelectMatching(false)), 0, Look.Normal);
    Btn(quickGo, "Add these", () => Say(Studio.Parts.SelectMatching(true)), 0, Look.Normal);
    _boxLabel = Btn(listRow2, "Box select", Studio.Parts.ToggleBox, 0, Look.Normal).label;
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
    // Anime look (Studio.Anime): a cel-shading pass over the picture.
    var animeRow = Row(light, 26);
    TextMeshProUGUI? animeLabel = null;
    var animeButton = Btn(animeRow, Studio.Anime.Label, () => Say(Studio.Anime.Toggle()), 0, Look.Normal);
    animeLabel = animeButton.label;
    _animeLabel = animeLabel;
    Tip(animeButton.img, PainterOnly);
    var animeOptions = Row(light, 24);
    var comic = Btn(animeOptions, Studio.Anime.ComicLabel, () => Say(Studio.Anime.ToggleComic()), 0, Look.Normal);
    _animeComicLabel = comic.label;
    Tip(comic.img, PainterOnly);
    var rim = Btn(animeOptions, Studio.Anime.RimLabel, () => Say(Studio.Anime.ToggleRim()), 0, Look.Normal);
    _animeRimLabel = rim.label;
    Tip(rim.img, PainterOnly);
    _animeScopeLabel = Btn(animeOptions, Studio.Anime.ScopeLabel, () => Say(Studio.Anime.ToggleScope()), 0, Look.Normal).label;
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

    // Photo studio (Studio.PhotoStudio): a plain background to key out, lights of your own.
    Line(body);
    var studio = Section(body, "Photo studio", false);
    var backgroundRow = Row(studio, 26);
    _backgroundLabel = Btn(backgroundRow, "", Studio.PhotoStudio.NextBackground, 0, Look.Normal).label;
    // Dec 25: every unit of the army as a transparent PNG for the site's poster page (Studio.Parade.PosterShots).
    var posterRow = Row(studio, 26);
    Btn(posterRow, "Poster shots", Studio.Parade.PosterShots, 0, Look.Normal);
    var addRow = Row(studio, 26);
    Btn(addRow, "+ Light", () => Studio.PhotoStudio.Add(false), 0, Look.Normal);
    Btn(addRow, "+ Spot", () => Studio.PhotoStudio.Add(true), 0, Look.Normal);
    Btn(addRow, "Remove", Studio.PhotoStudio.Remove, 84, Look.Normal);
    var lampPickRow = Row(studio, 26);
    Btn(lampPickRow, "<", () => Studio.PhotoStudio.Pick(-1), 30, Look.Normal);
    _lampLabel = Label(lampPickRow, "", 13, TextColor, TextAlignmentOptions.Center);
    Flex(_lampLabel.gameObject, true);
    Btn(lampPickRow, ">", () => Studio.PhotoStudio.Pick(1), 30, Look.Normal);
    var lampRow = Row(studio, 26);
    _lampColourLabel = Btn(lampRow, "", Studio.PhotoStudio.NextColour, 0, Look.Normal).label;
    Btn(lampRow, "From camera", Studio.PhotoStudio.FromCamera, 0, Look.Normal);
    // Strength from a hundredth to twice the copied light's as it lights the model (a fifth of it lit a model about as
    // the Painter's own lights do, Dec 12).
    LampTuner(studio, "Strength", (l, f) => l.Strength = 0.01f * Mathf.Pow(200f, f), l => Mathf.Log(l.Strength / 0.01f, 200f), l => $"x{l.Strength:0.0##}");
    LampTuner(studio, "Turn", (l, f) => l.Turn = (f - 0.5f) * 360f, l => l.Turn / 360f + 0.5f, l => $"{l.Turn:0}°");
    LampTuner(studio, "Height", (l, f) => l.Height = f * 100f - 10f, l => (l.Height + 10f) / 100f, l => $"{l.Height:0}°");
    LampTuner(studio, "Distance", (l, f) => l.Distance = 0.5f + f * 14.5f, l => (l.Distance - 0.5f) / 14.5f, l => $"{l.Distance:0.0} m");
    var painterRow = Row(studio, 24);
    _painterLightsLabel = Btn(painterRow, "", Studio.PhotoStudio.TogglePainterLights, 0, Look.Normal).label;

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

    // Squad looks (SquadLooks.cs): several paint jobs of the unit on show in one scheme.
    Line(body);
    var squad = Section(body, "Squad looks", false);
    var squad1 = Row(squad, 26);
    Btn(squad1, "<", () => SquadLooks.Step(-1), 30, Look.Normal);
    _squadLabel = Label(squad1, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_squadLabel);
    Flex(_squadLabel.gameObject, true);
    Btn(squad1, ">", () => SquadLooks.Step(1), 30, Look.Normal);
    var squad2 = Row(squad, 26);
    Btn(squad2, "Edit", SquadLooks.Edit, 0, Look.Normal);
    Btn(squad2, "+ New look", SquadLooks.NewLook, 0, Look.Normal);
    Btn(squad2, "Remove", SquadLooks.Remove, 0, Look.Normal);
    var squad3 = Row(squad, 26);
    _squadOrderLabel = Btn(squad3, "In order", SquadLooks.ToggleOrder, 0, Look.Normal).label;
    _squadPreviewLabel = Btn(squad3, "Preview squad", () => SquadNow(SquadLooks.Preview), 0, Look.Normal).label;
    // Dec 25 (Dan, Andreas): who the look on show is for, as the Armoury's "Apply clicks to".
    var squadRole = Row(squad, 26);
    _squadRoleLabel = Btn(squadRole, "For: whole unit", SquadLooks.ToggleRole, 0, Look.Normal).label;
    var squad4 = Row(squad, 26);
    Btn(squad4, "Use existing", () => SquadNow(SquadLooks.UseExisting), 0, Look.Normal);
    Btn(squad4, "Look schemes", () => SquadNow(SquadLooks.LookSchemes), 0, Look.Normal);
    // The list Use existing and Look schemes open: a page of rows, < page >, Close.
    var squadPick = Column(squad, "SquadPick");
    _squadPick = squadPick.gameObject;
    _squadPickTitle = Label(squadPick, "", 12, Gold);
    _squadPickTitle.enableWordWrapping = true;
    Height(_squadPickTitle.gameObject, 34);
    for (var i = 0; i < SquadLooks.PickRows; i++)
    {
      var row = i;
      var b = Btn(squadPick, "", () => SquadNow(() => SquadLooks.Pick(row)), 0, Look.Normal);
      Height(b.img.gameObject, 24);
      b.label.fontStyle = FontStyles.Normal;
      b.label.alignment = TextAlignmentOptions.MidlineLeft;
      Fit(b.label, 13);
      _squadPickRows[i] = b;
    }
    var pickNav = Row(squadPick, 24);
    Btn(pickNav, "<", () => SquadNow(() => SquadLooks.PickStep(-1)), 30, Look.Normal);
    _squadPageLabel = Label(pickNav, "", 12, Muted, TextAlignmentOptions.Center);
    Flex(_squadPageLabel.gameObject, true);
    Btn(pickNav, ">", () => SquadNow(() => SquadLooks.PickStep(1)), 30, Look.Normal);
    Btn(pickNav, "Close", () => SquadNow(SquadLooks.PickClose), 70, Look.Normal);
    _squadPick.SetActive(false);
    var back = Column(squad, "SquadBack");
    _squadBack = back.gameObject;
    _squadLookLabel = Label(back, "", 12, Gold);
    Height(_squadLookLabel.gameObject, 18);
    _squadBackLabel = Btn(Row(back, 26), "Back", SquadLooks.Back, 0, Look.Normal).label;
    var squadHint = Label(squad, "Each look is a scheme of its own. + New look copies the scheme on show into a look scheme (kept out of your scheme list: Look schemes lists them); Use existing links a scheme you have, which stays in your list. Edit puts a look on show for Edit scheme. One look scheme can serve several units: paint each of them in it and link it on each. A look covers all of a unit's variants (they share one paint job). In single-player battles the unit's models wear the looks in order or at random.", 12, Muted);
    squadHint.enableWordWrapping = true;
    Height(squadHint.gameObject, 118);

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
    Fit(_effectLabel);
    Flex(_effectLabel.gameObject, true);
    Btn(effect, ">", () => Studio.Effects.Next(1), 30, Look.Normal);
    var effects = Row(effectsSection, 26);
    _previewLabel = Btn(effects, "Preview", () => Say(Studio.Effects.TogglePreview()), 0, Look.Normal).label;
    Btn(effects, "Place", Studio.Effects.Place, 0, Look.Normal);
    _freezeEffectsLabel = Btn(effects, "Freeze all", Studio.Parade.FreezeEffects, 0, Look.Normal).label;
    Btn(effects, "Clear", Studio.Parade.ClearEffects, 60, Look.Normal);
    // Every effect of the group by name, four to a row, a page at a time; a click shows it (Andreas, Dec 13).
    var effectHead = Row(effectsSection, 22);
    _effectGridLabel = Btn(effectHead, "Show the list", () =>
    {
      var on = _effectGrid != null && !_effectGrid.gameObject.activeSelf;
      _effectGrid?.gameObject.SetActive(on);
      _effectPageRow?.SetActive(on);
      Studio.Effects.GridChanged = true;
    }, 0, Look.Link).label;
    var effectPages = Row(effectsSection, 24);
    Btn(effectPages, "<", () => { _effectPage--; Studio.Effects.GridChanged = true; }, 30, Look.Normal);
    _effectPageLabel = Label(effectPages, "", 12, Muted, TextAlignmentOptions.Center);
    Flex(_effectPageLabel.gameObject, true);
    Btn(effectPages, ">", () => { _effectPage++; Studio.Effects.GridChanged = true; }, 30, Look.Normal);
    _effectPageRow = effectPages.gameObject;
    _effectPageRow.SetActive(false);
    _effectGrid = Node("EffectGrid", effectsSection);
    var egrid = Add<GridLayoutGroup>(_effectGrid.gameObject);
    egrid.cellSize = new Vector2(96, 26);
    egrid.spacing = new Vector2(3, 3);
    egrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
    egrid.constraintCount = 4;
    _effectGrid.gameObject.SetActive(false);
    // The placed effects one by one: move, raise, turn or remove the one picked.
    var placedRow = Row(effectsSection, 26);
    Btn(placedRow, "<", () => Studio.Parade.PickEffect(-1), 30, Look.Normal);
    _effectPickedLabel = Label(placedRow, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_effectPickedLabel);
    Flex(_effectPickedLabel.gameObject, true);
    Btn(placedRow, ">", () => Studio.Parade.PickEffect(1), 30, Look.Normal);
    var nudge = Row(effectsSection, 24);
    Btn(nudge, "Left", () => Studio.Parade.NudgeEffect(-0.25f, 0, 0, 0), 0, Look.Normal);
    Btn(nudge, "Right", () => Studio.Parade.NudgeEffect(0.25f, 0, 0, 0), 0, Look.Normal);
    Btn(nudge, "Closer", () => Studio.Parade.NudgeEffect(0, -0.25f, 0, 0), 0, Look.Normal);
    Btn(nudge, "Farther", () => Studio.Parade.NudgeEffect(0, 0.25f, 0, 0), 0, Look.Normal);
    var nudge2 = Row(effectsSection, 24);
    Btn(nudge2, "Up", () => Studio.Parade.NudgeEffect(0, 0, 0.25f, 0), 0, Look.Normal);
    Btn(nudge2, "Down", () => Studio.Parade.NudgeEffect(0, 0, -0.25f, 0), 0, Look.Normal);
    Btn(nudge2, "-15°", () => Studio.Parade.NudgeEffect(0, 0, 0, -15f), 0, Look.Normal);
    Btn(nudge2, "+15°", () => Studio.Parade.NudgeEffect(0, 0, 0, 15f), 0, Look.Normal);
    Btn(nudge2, "Remove", Studio.Parade.RemovePickedEffect, 0, Look.Normal);

    var diorama = Section(body, "Diorama", false);
    var pick = Row(diorama, 26);
    Btn(pick, "<", () => Studio.Diorama.Next(-1), 30, Look.Normal);
    _dioramaLabel = Label(pick, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_dioramaLabel);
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

    // Studio setups (Studio.Setup): everything above as a 5-character code on dow4painter.com (Andreas, Dec 13).
    Line(body);
    var room = Section(body, "Studio Room", false);
    Btn(Row(room, 26), "Copy studio setup code", Studio.Setup.Copy, 0, Look.Normal);
    Btn(Row(room, 26), "Load studio setup code", Studio.Setup.LoadFromClipboard, 0, Look.Normal);
    var roomHint = Label(room, "Copy: the parade, effects, lights, photo studio, pose and camera go to dow4painter.com under a 5-character code (logged in, it shows in the site's Studio Room). Load: copy a code, then click.", 12, Muted);
    roomHint.enableWordWrapping = true;
    Height(roomHint.gameObject, 58);

    Line(body);
    // Any size for the mod's patterns, on the style being edited (PatternSize).
    var patternSize = Section(body, "Patterns and gradients", false);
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
    // A mirrored copy of the edited style for the other shoulder (CommanderSlayer, Dec 11).
    var mirrorRow = Row(patternSize, 24);
    Btn(mirrorRow, "Mirrored copy for the other side", () => Say(Palette.MirrorEdited()), 0, Look.Normal);
    // A gradient lies over the whole model; this makes a copy that runs over the selected parts (Andreas, Dec 26).
    var fitRow = Row(patternSize, 24);
    Btn(fitRow, "Fit gradient to the selected parts", () => Say(Studio.GradientFit.Fit()), 0, Look.Normal);
    _patternSizeLabel = Label(patternSize, "", 12, Muted, TextAlignmentOptions.Center);
    Height(_patternSizeLabel.gameObject, 18);

    Line(body);
    // Decals (Andreas, Dec 8-9): the unit's decals, each with its own symbol, moved in fine steps, new ones placed by a
    // click. Saved with the scheme (and by the mod, as the game rebuilds decal places when a scheme loads).
    var decals = Section(body, "Decals", false);
    var newRow = Row(decals, 30);
    _decalPlaceLabel = Btn(newRow, "+ New decal", () => Studio.DecalPlace.Arm("add"), 0, Look.Primary).label;
    // Andreas, Dec 10: "we also need a disable decal ring button ... it is unclear how to make it go away".
    _decalRingLabel = Btn(newRow, "Ring: on", () => Plugin.Cfg.DecalRing.Value = !Plugin.Cfg.DecalRing.Value, 74, Look.Normal).label;
    // The handles to move, tilt and stretch the decal on the model (DblArchangel and Dan, Dec 28).
    var arrows = Btn(newRow, "Arrows: on", () => Plugin.Cfg.DecalArrows.Value = !Plugin.Cfg.DecalArrows.Value, 88, Look.Normal);
    _decalArrowsLabel = arrows.label;
    Tip(arrows.img, "Handles on the picked decal: drag a square to move it,\na bar to tilt it, a tip to stretch it, and the dot on the ring to turn it.");
    // What the last click on a decal button or the model did: the panel's own line is far below, off screen (DblArchangel,
    // Dec 27: "nothing happens").
    _decalSaid = Label(decals, "", 13, TextColor, TextAlignmentOptions.Center);
    _decalSaid.enableWordWrapping = true;
    Height(_decalSaid.gameObject, 34);
    _decalSaid.gameObject.SetActive(false);
    var decalPick = Row(decals, 26);
    Btn(decalPick, "<", () => Studio.Decals.Pick(-1), 30, Look.Normal);
    _decalLabel = Label(decalPick, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalLabel);
    Flex(_decalLabel.gameObject, true);
    Btn(decalPick, ">", () => Studio.Decals.Pick(1), 30, Look.Normal);
    var symbolRow = Row(decals, 30);
    var thumb = Node("Symbol", symbolRow);
    Width(thumb.gameObject, 28);
    _decalSymbol = Add<Image>(thumb.gameObject);
    _decalSymbol.preserveAspect = true;
    Btn(symbolRow, "<", () => Studio.Decals.Act(i => Studio.Decals.SymbolBy(i, -1)), 30, Look.Normal);
    _decalSymbolLabel = Label(symbolRow, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalSymbolLabel);
    Flex(_decalSymbolLabel.gameObject, true);
    Btn(symbolRow, ">", () => Studio.Decals.Act(i => Studio.Decals.SymbolBy(i, 1)), 30, Look.Normal);
    // Whose symbols the arrows and the grid list: this army's first, the other factions' on request (Dan [RC], Dec 15).
    var symbolArmyRow = Row(decals, 24);
    Btn(symbolArmyRow, "<", () => Studio.Decals.SymbolArmyBy(-1), 30, Look.Normal);
    _symbolArmyLabel = Label(symbolArmyRow, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_symbolArmyLabel);
    Flex(_symbolArmyLabel.gameObject, true);
    Btn(symbolArmyRow, ">", () => Studio.Decals.SymbolArmyBy(1), 30, Look.Normal);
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
    Fit(_armyTypeLabel);
    Flex(_armyTypeLabel.gameObject, true);
    Btn(armyRow, ">", () => Studio.Decals.ArmyPickBy(1), 30, Look.Normal);
    var armyAdd = Row(decals, 26);
    Btn(armyAdd, "Add to every unit with a place for it", () => SayDecal(Studio.Decals.AddArmyType()), 0, Look.Normal);
    var copyAll = Row(decals, 28);
    Btn(copyAll, "Copy the picked decal to all units", () => SayDecal(Studio.Decals.CopyToAllUnits()), 0, Look.Normal);
    // The arrows and the ring do all of this with the mouse; the buttons, for exact steps, sit in a closed group (Dan's notes,
    // Andreas, Dec 29). Hide stays out: it shows the unit with and without the decal.
    var fineRow = Row(decals, 26);
    _decalToggleLabel = Btn(fineRow, "Hide", () => Studio.Decals.Act(Studio.Decals.Toggle), 90, Look.Normal).label;
    const string FineTuning = "Fine tuning";
    var fineOpen = Names(Plugin.Cfg.StudioOpenSections.Value).Contains(FineTuning);
    TextMeshProUGUI? fineLabel = null;
    RectTransform? fine = null;
    var fineBtn = Btn(fineRow, FineTuning + (fineOpen ? " –" : " +"), () =>
    {
      var now = !fine!.gameObject.activeSelf;
      fine.gameObject.SetActive(now);
      fineLabel!.text = FineTuning + (now ? " –" : " +");
      var open = Names(Plugin.Cfg.StudioOpenSections.Value);
      if (now)
      {
        open.Add(FineTuning);
      }
      else
      {
        open.Remove(FineTuning);
      }
      Plugin.Cfg.StudioOpenSections.Value = string.Join(",", open);
      FitScroll();
    }, 0, Look.Normal);
    fineLabel = fineBtn.label;
    Tip(fineBtn.img, "Move, size, turn, flip, in and out in exact steps.\nThe arrows and the ring on the decal do the same with the mouse.");
    fine = Column(decals, FineTuning);
    fine.gameObject.SetActive(fineOpen);
    var decalMove = Row(fine, 26);
    Btn(decalMove, "Left", () => Studio.Decals.Nudge(Vector2.left), 0, Look.Normal);
    Btn(decalMove, "Up", () => Studio.Decals.Nudge(Vector2.up), 0, Look.Normal);
    Btn(decalMove, "Down", () => Studio.Decals.Nudge(Vector2.down), 0, Look.Normal);
    Btn(decalMove, "Right", () => Studio.Decals.Nudge(Vector2.right), 0, Look.Normal);
    var decalSize = Row(fine, 26);
    Btn(decalSize, "Smaller", () => Studio.Decals.Act(i => Studio.Decals.Resize(i, 1 / Studio.Decals.SizeStep)), 0, Look.Normal);
    Btn(decalSize, "Bigger", () => Studio.Decals.Act(i => Studio.Decals.Resize(i, Studio.Decals.SizeStep)), 0, Look.Normal);
    Btn(decalSize, "-5°", () => Studio.Decals.Act(i => Studio.Decals.Turn(i, -Studio.Decals.TurnStep)), 40, Look.Normal);
    Btn(decalSize, "+5°", () => Studio.Decals.Act(i => Studio.Decals.Turn(i, Studio.Decals.TurnStep)), 40, Look.Normal);
    // Flip in place (Andreas, Dec 18): one click mirrors the symbol where it is.
    var decalFlip = Row(fine, 26);
    var flipX = Btn(decalFlip, "Flip left-right", () => Say(Studio.Decals.Flip(true)), 0, Look.Normal);
    Tip(flipX.img, "Mirror the picked decal where it is:\nleft and right swap. Click again to undo.");
    var flipY = Btn(decalFlip, "Flip upside down", () => Say(Studio.Decals.Flip(false)), 0, Look.Normal);
    Tip(flipY.img, "Mirror the picked decal where it is:\ntop and bottom swap. Click again to undo.");
    // Layers (Andreas, Dec 18): where decals overlap, the higher layer lies on top.
    var decalLayer = Row(decals, 26);
    var layerDown = Btn(decalLayer, "Send back", () => Say(Studio.Decals.LayerBy(-1)), 0, Look.Normal);
    Tip(layerDown.img, "One layer down: where decals overlap,\nthe ones above cover this one.");
    _decalLayerLabel = Label(decalLayer, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalLayerLabel);
    Width(_decalLayerLabel.gameObject, 84);
    var layerUp = Btn(decalLayer, "Bring forward", () => Say(Studio.Decals.LayerBy(1)), 0, Look.Normal);
    Tip(layerUp.img, "One layer up: where decals overlap,\nthis one covers the ones below.");
    // Copies of the picked decal, placed by a click (Andreas, Dec 18: link a new decal to an existing one).
    var decalCopyAdd = Row(decals, 26);
    var linkedAdd = Btn(decalCopyAdd, "Add a linked copy", () => Studio.DecalPlace.Arm("linked"), 0, Look.Normal);
    Tip(linkedAdd.img, "Click the model to add a copy of the picked decal\nthat shares its symbol and colours (recolour one, both change).");
    var copyAdd = Btn(decalCopyAdd, "Add a copy", () => Studio.DecalPlace.Arm("copy"), 0, Look.Normal);
    Tip(copyAdd.img, "Click the model to add a copy of the picked decal\nwith colours of its own.");
    var decalDeep = Row(fine, 26);
    Btn(decalDeep, "In", () => Studio.Decals.Sink(1), 0, Look.Normal);
    Btn(decalDeep, "Out", () => Studio.Decals.Sink(-1), 0, Look.Normal);
    // Width and height alone (a square into a long stripe).
    var decalStretch = Row(decals, 26);
    Btn(decalStretch, "-", () => Studio.Decals.StretchBy(-1, 0), 26, Look.Normal);
    Btn(decalStretch, "+", () => Studio.Decals.StretchBy(1, 0), 26, Look.Normal);
    _decalSizeLabel = Label(decalStretch, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalSizeLabel);
    Flex(_decalSizeLabel.gameObject, true);
    Btn(decalStretch, "-", () => Studio.Decals.StretchBy(0, -1), 26, Look.Normal);
    Btn(decalStretch, "+", () => Studio.Decals.StretchBy(0, 1), 26, Look.Normal);
    // Tiling: the symbol repeated across and down the decal (fill a pauldron with small icons).
    var decalTile = Row(decals, 26);
    Btn(decalTile, "-", () => Studio.Decals.TileBy(-1, 0), 26, Look.Normal);
    Btn(decalTile, "+", () => Studio.Decals.TileBy(1, 0), 26, Look.Normal);
    _decalTileLabel = Label(decalTile, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalTileLabel);
    Flex(_decalTileLabel.gameObject, true);
    Btn(decalTile, "-", () => Studio.Decals.TileBy(0, -1), 26, Look.Normal);
    Btn(decalTile, "+", () => Studio.Decals.TileBy(0, 1), 26, Look.Normal);
    // Finish: metallic and gloss of the picked decal (DecalFinish; the game draws decals without either).
    var decalFinish = Row(decals, 26);
    Btn(decalFinish, "-", () => Say(Studio.DecalFinish.StepBy(-1, 0)), 26, Look.Normal);
    Btn(decalFinish, "+", () => Say(Studio.DecalFinish.StepBy(1, 0)), 26, Look.Normal);
    _decalFinishLabel = Label(decalFinish, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalFinishLabel);
    Flex(_decalFinishLabel.gameObject, true);
    Btn(decalFinish, "-", () => Say(Studio.DecalFinish.StepBy(0, -1)), 26, Look.Normal);
    Btn(decalFinish, "+", () => Say(Studio.DecalFinish.StepBy(0, 1)), 26, Look.Normal);
    var decalFinishReset = Row(decals, 26);
    Btn(decalFinishReset, "Use the game's metal and gloss", () => Say(Studio.DecalFinish.Set(-1, -1)), 0, Look.Normal);
    // See-through: the picked decal's opacity, and each of its four colours hidden or shown (DecalFinish).
    var decalSee = Row(decals, 26);
    Btn(decalSee, "-", () => Say(Studio.DecalFinish.SeeBy(-1)), 26, Look.Normal);
    _decalSeeLabel = Label(decalSee, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_decalSeeLabel);
    Flex(_decalSeeLabel.gameObject, true);
    Btn(decalSee, "+", () => Say(Studio.DecalFinish.SeeBy(1)), 26, Look.Normal);
    var decalHide = Row(decals, 26);
    for (var n = 0; n < 4; n++)
    {
      var colour = n;
      _decalHideLabels[n] = Btn(decalHide, $"Hide {n + 1}", () => Say(Studio.DecalFinish.HideColour(colour)), 0, Look.Normal).label;
    }
    Btn(decalHide, "Solid", () => Say(Studio.DecalFinish.SetSee(null)), 0, Look.Normal);
    // Leave out a part (eyes, lenses) by clicking it.
    var skipRow = Row(decals, 26);
    Btn(skipRow, "Leave out a part (click it on the model)", () => Studio.DecalPlace.Arm("skip"), 0, Look.Normal);
    var onlyRow = Row(decals, 26);
    Btn(onlyRow, "Only on the part I click (knee pads, shields)", () => Studio.DecalPlace.Arm("only"), 0, Look.Normal);
    var allRow = Row(decals, 26);
    Btn(allRow, "On all parts", () => Say(Studio.Decals.AllParts()), 0, Look.Normal);
    var ownRow = Row(decals, 26);
    Btn(ownRow, "Give this decal its own colours", () => Say(Studio.Decals.OwnColours()), 0, Look.Normal);
    var armyColoursRow = Row(decals, 26);
    Btn(armyColoursRow, "Back to the army decal's colours", () => Say(Studio.Decals.ArmyColours()), 0, Look.Normal);
    // Copy and paste a decal's symbol and colours (Dan [RC], Dec 15), and unlink decals that share one type.
    var copyRow = Row(decals, 26);
    Btn(copyRow, "Copy", () => Say(Studio.Decals.Copy()), 0, Look.Normal);
    Btn(copyRow, "Paste", () => Say(Studio.Decals.Paste()), 0, Look.Normal);
    // Link (Dan [RC], Dec 18): the picked decal shares the copied decal's type, so both count as one when painting.
    var linkBtn = Btn(copyRow, "Link", () => Say(Studio.Decals.Link()), 0, Look.Normal);
    Tip(linkBtn.img, "Link the picked decal to the copied one (any unit of this scheme):\nthey share one symbol and one set of colours. Unlink separates them.");
    var pasteAllRow = Row(decals, 26);
    Btn(pasteAllRow, "Paste on all decals like it", () => Say(Studio.Decals.PasteOnAllLikeIt()), 0, Look.Normal);
    var pasteModeRow = Row(decals, 26);
    _pasteModeLabel = Btn(pasteModeRow, Studio.Decals.PasteModeText, () => Say(Studio.Decals.TogglePasteMode()), 0, Look.Normal).label;
    var unlinkRow = Row(decals, 26);
    Btn(unlinkRow, "Unlink", () => Say(Studio.Decals.Unlink()), 0, Look.Normal);
    Btn(unlinkRow, "Unlink all decals", () => Say(Studio.Decals.UnlinkAll()), 0, Look.Normal);
    _decalCopyLabel = Label(decals, "", 12, Muted, TextAlignmentOptions.Center);
    _decalCopyLabel.enableWordWrapping = true;
    Height(_decalCopyLabel.gameObject, 32);
    var decalWhere = Row(decals, 26);
    _decalResetLabel = Btn(decalWhere, "Reset", () => Studio.Decals.Act(Studio.Decals.Reset), 0, Look.Normal).label;
    _decalMoveLabel = Btn(decalWhere, "Move to click", () => Studio.DecalPlace.Arm("move"), 0, Look.Normal).label;
    _decalUndoLabel = Btn(decalWhere, "Undo", () => Say(Studio.History.On ? Studio.History.Undo() : Studio.Decals.Undo()), 0, Look.Normal).label;
    var decalMirrorRow = Row(decals, 26);
    Btn(decalMirrorRow, "Mirrored copy on the other side", () => Say(Studio.Decals.MirrorCopy()), 0, Look.Normal);
    _decalHint = Label(decals, "", 12, Muted);
    _decalHint.enableWordWrapping = true;
    Height(_decalHint.gameObject, 74);

    // See-through parts (Andreas, Dec 29: "bake in the per piece opacity select"; SeeThrough).
    Line(body);
    var see = Section(body, "See-through", false);
    var seeScope = Row(see, 26);
    _seeScopeLabel = Btn(seeScope, SeeThrough.ScopeText, SeeThrough.NextScope, 0, Look.Normal).label;
    var seeRow = Row(see, 20);
    _seeSlider = Slide(seeRow, f =>
    {
      if (!_settingTuners)
      {
        _seeWanted = Mathf.RoundToInt(f * 20f) * 5;
        _seeAt = Time.unscaledTime + 0.15f;
      }
    });
    _seeLabel = Label(see, "", 12, TextColor, TextAlignmentOptions.Center);
    Height(_seeLabel.gameObject, 18);
    var seeButtons = Row(see, 24);
    foreach (var (label, percent) in new[] { ("Gone", 0), ("25 %", 25), ("50 %", 50), ("75 %", 75), ("Solid", 100) })
    {
      Btn(seeButtons, label, () => Say(SeeThrough.Set(percent)), 0, Look.Normal);
    }
    var seeClear = Row(see, 24);
    Btn(seeClear, "Everything in this scheme solid", () => Say(SeeThrough.Clear()), 0, Look.Normal);
    var seeHint = Label(see, "Pick parts on the model, then an opacity. Saved with the scheme, also in battles on your screen.", 11, Muted);
    seeHint.enableWordWrapping = true;
    Height(seeHint.gameObject, 34);

    // Adjust all styles (StyleTools.SchemeAdjust, Dec 11): dirt, gloss, metallic and glow on every style at once.
    Line(body);
    var whole = Section(body, "Adjust all styles", false);
    var scopeRow = Row(whole, 24);
    TextMeshProUGUI? scopeLabel = null;
    scopeLabel = Btn(scopeRow, Studio.SchemeAdjust.ScopeText, () =>
    {
      Studio.SchemeAdjust.ToggleScope();
      scopeLabel!.text = Studio.SchemeAdjust.ScopeText;
    }, 0, Look.Normal).label;
    foreach (var (name, kind) in new[] { ("Dirt", Studio.SchemeAdjust.Kind.Dirt), ("Gloss", Studio.SchemeAdjust.Kind.Gloss), ("Metallic", Studio.SchemeAdjust.Kind.Metallic), ("Glow", Studio.SchemeAdjust.Kind.Glow) })
    {
      AdjustRow(whole, name, kind);
    }
    var adjustReset = Row(whole, 24);
    Btn(adjustReset, "Reset", () => Say(Studio.SchemeAdjust.Reset()), 0, Look.Normal);
    var adjustHint = Label(whole, "Moves every style by the same amount, so they keep their differences. \"Styles on the selected parts\" works with the quick select in Pose. Reset goes back; Discard Changes drops it all. PageUp / PageDown: dirt.", 11, Muted);
    adjustHint.enableWordWrapping = true;
    Height(adjustHint.gameObject, 66);

    // Based on: the scheme's army base (chapter, dynasty, clan, forge world; BaseArmy).
    var baseSection = Section(body, "Army base", false);
    var baseRow = Row(baseSection, 26);
    Btn(baseRow, "<", () => Say(Studio.BaseArmy.Step(-1)), 26, Look.Normal);
    _baseArmyLabel = Label(baseRow, "", 12, TextColor, TextAlignmentOptions.Center);
    Fit(_baseArmyLabel);
    Flex(_baseArmyLabel.gameObject, true);
    Btn(baseRow, ">", () => Say(Studio.BaseArmy.Step(1)), 26, Look.Normal);
    var baseHint = Label(baseSection, "The chapter, dynasty, clan or forge world your scheme is built on: its decal places and decals. Colours stay. Save the scheme to keep it.", 11, Muted);
    baseHint.enableWordWrapping = true;
    Height(baseHint.gameObject, 44);

    // Mods (SchemeExtras, Dec 11): an on/off row per mod that asked for one, for the scheme on show, and Rem-Forge's
    // helmet panel button (Andreas, Dec 13: it belongs in the Mod panel). Hidden until there is something to show; rows
    // are made in Refresh, as other plugins may ask after the panel is built.
    Line(body);
    var modsSection = Section(body, "Mods", false);
    _modsBox = Column(modsSection, "Mod toggles");
    // Rem-Forge Mark VII's helmet panel: shown only while it's on screen.
    _remForgeRow = Row(modsSection, 26);
    _remForgeLabel = Btn(_remForgeRow, RemForgePanel.Label, RemForgePanel.ToggleHidden, 0, Look.Normal).label;
    _remForgeRow.gameObject.SetActive(false);
    // God Machines' Warlord Titan: full size or a quarter (Studio.TitanSize).
    _titanRow = Row(modsSection, 26);
    _titanLabel = Btn(_titanRow, Studio.TitanSize.Label, Studio.TitanSize.Toggle, 0, Look.Normal).label;
    _titanRow.gameObject.SetActive(false);
#if DESK
    // Commission desk (WIP, local dev builds only: -p:Desk=true): DeskPanel.
    _deskRow = Row(modsSection, 26);
    _deskLabel = Btn(_deskRow, DeskPanel.Label, DeskPanel.Toggle, 0, Look.Normal).label;
    _deskRow.gameObject.SetActive(false);
#endif
    _modsParts = new[] { Sections[^1].Line!, Sections[^1].Head, modsSection.gameObject };
    foreach (var g in _modsParts)
    {
      g.SetActive(false);
    }

    // Show sections: a switch per section, so the panel holds only what the player uses (Andreas, Dec 13: "our UI is
    // super crowded").
    Line(body);
    var showBox = Section(body, "Show sections", false);
    var shown = Sections.Where(x => x.Key is not ("Mods" or "Show sections" or BuildingsTitle)).Select(x => x.Key).ToList();
    for (var i = 0; i < shown.Count; i += 2)
    {
      var row = Row(showBox, 24);
      foreach (var key in shown.Skip(i).Take(2))
      {
        var k = key;
        ShowRows.Add((k, Btn(row, k, () => FlipHidden(k), 0, Look.Normal).label));
      }
    }
    var showHint = Label(showBox, "Hidden sections come back here. Decals, riders and drop pod doors can also be switched off for good in the mod's settings ([Studio features]).", 12, Muted);
    showHint.enableWordWrapping = true;
    Height(showHint.gameObject, 34);
    ApplySections();

    // Building colours (Dec 20): at the top of the sections while a building is on show (Andreas: the rows were out of
    // place in Mods, under the beam colours).
    BuildBuildings(body);

    Line(body);
    var photo = Row(body, 30);
    _uiLabel = Btn(photo, "Picture (F7)", Studio.Photo.Save, 0, Look.Primary).label;
    Btn(photo, "UI off (F6)", Studio.HideUi.Toggle, 110, Look.Normal);
    var folder = Row(body, 22);
    Btn(folder, "Open the pictures folder", Studio.Photo.OpenFolder, 0, Look.Link);
    // Show decal names (Andreas, Dec 18): the name of the decal picture under the mouse; also in MCM ([Painter] DecalNames).
    var names = Row(body, 26);
    var namesBtn = Btn(names, DecalNames.Label, DecalNames.Toggle, 0, Look.Normal);
    _decalNamesLabel = namesBtn.label;
    Tip(namesBtn.img, "Show decal names: the mouse on a decal picture in the Painter\nshows its name, as dow4painter.com's decal guide lists it.");
    // Smaller menus (Dec 27, the same player): text, rows and buttons of every panel of the mod.
    var size = Row(body, 26);
    Btn(size, "-", () => MenuSizeBy(-10), 30, Look.Normal);
    _menuSizeLabel = Label(size, MenuSizeText, 13, TextColor, TextAlignmentOptions.Center);
    Fit(_menuSizeLabel);
    Flex(_menuSizeLabel.gameObject, true);
    Btn(size, "+", () => MenuSizeBy(10), 30, Look.Normal);
    // Movable panels (Dec 20, a player with a 49" screen): every panel back where it started.
    var places = Row(body, 26);
    var placesBtn = Btn(places, "Reset panel places", () =>
    {
      PanelPlaces.ResetAll();
      Say("Every panel is back in its place");
    }, 0, Look.Normal);
    Tip(placesBtn.img, "Drag the Studio, the DoW4Painter.com panel and the campaign colours box by their title bars,\nFreehand's bar and colour picker by their tabs; they stay where you leave them.\nThis puts them all back where they started.");

    var busy = Row(body, 26);
    _busy = busy.gameObject;
    Btn(busy, "Stop", Studio.Parade.Cancel, 0, Look.Normal);
    _busy.SetActive(false);
    _status = Label(body, "", 13, Muted);
    _status.enableWordWrapping = true;
    Height(_status.gameObject, 34);
    // The style label over everything, the panel included.
    _tip.SetAsLastSibling();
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
      SymbolTips.Clear();
      _gridFor = list;
      SymbolCell(-1, null, "Army's own");
      for (var i = 0; i < list.Count; i++)
      {
        SymbolCell(i, Studio.Decals.ThumbFor(list[i]), Studio.Decals.SymbolLabel(i));
      }
    }
    var current = Studio.Decals.PickedGridCell;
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
    SymbolTips.Add((r, name));
  }

  // A mid grey behind the symbols, as the Painter's own decal grid has, so dark and light symbols both show.
  static readonly Color SymbolBack = new(0.36f, 0.36f, 0.37f, 1f);

  static (Vector2 At, float Radius)? _mark;

  internal static float UnitsPerPixel => Tall / Mathf.Max(1, Screen.height);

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
      && (Plugin.Cfg.DecalRing.Value || Plugin.Cfg.DecalArrows.Value) && !Studio.DecalShare.Freehand.BrushOn
      && (_decalsSection.activeInHierarchy || Time.unscaledTime - Studio.DecalStore.SlotPickedAt < 3f)
      && Studio.Decals.Blocked == "";
    if (!on)
    {
      _mark = null;
      _ring.gameObject.SetActive(false);
      DecalGizmo.Hide();
      return;
    }
    if (_mark == null || Time.frameCount % 3 == 0)
    {
      _mark = Studio.DecalPlace.Marker(t!);
    }
    if (_mark is not { } m)
    {
      _ring.gameObject.SetActive(false);
      DecalGizmo.Hide();
      return;
    }
    var k = UnitsPerPixel;
    if (Plugin.Cfg.DecalArrows.Value && Studio.DecalPlace.Armed == "")
    {
      DecalGizmo.Show(m.At, m.Radius, k);
    }
    else
    {
      DecalGizmo.Hide();
    }
    _ring.anchoredPosition = m.At * k;
    var size = Mathf.Max(28f, (m.Radius * 2f + 12f) * k);
    _ring.sizeDelta = new Vector2(size, size);
    // With the ring off and the arrows on it's a faint circle under the arrows' turning dot.
    _ringImage.color = !Plugin.Cfg.DecalRing.Value ? new Color(1f, 1f, 1f, 0.3f) : Studio.DecalPlace.Hovering ? Color.white : new Color(Gold.r, Gold.g, Gold.b, 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 4f));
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
  /// <summary>The sections by title: header, content and the rule above them (Show sections hides all three).</summary>
  static readonly List<(string Key, GameObject Head, GameObject Content, GameObject? Line)> Sections = new();
  static readonly List<(string Key, TextMeshProUGUI Label)> ShowRows = new();

  // Alternating section backgrounds, light and dark (Andreas, Dec 13: "to differentiate easier").
  static readonly Color BandLight = new(1f, 1f, 1f, 0.055f), BandDark = new(0f, 0f, 0f, 0.2f);

  static HashSet<string> Names(string list) =>
    new(list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

  /// <summary>A section: a header that opens and closes it, and its content. Every section starts closed unless the
  /// player left it open last time (Plugin.Cfg.StudioOpenSections); the "open" argument is no longer the default.</summary>
  static RectTransform Section(RectTransform body, string title, bool open)
  {
    var prev = body.childCount > 0 ? body.GetChild(body.childCount - 1).gameObject : null;
    open = Names(Plugin.Cfg.StudioOpenSections.Value).Contains(title);
    var band = Sections.Count % 2 == 0 ? BandLight : BandDark;
    var head = Row(body, 22);
    var caption = Label(head, title, 13, Muted);
    caption.fontStyle = FontStyles.UpperCase;
    caption.margin = new Vector4(6, 0, 0, 0);
    Flex(caption.gameObject, true);
    var sign = Label(head, open ? "–" : "+", 14, Muted, TextAlignmentOptions.MidlineRight);
    sign.margin = new Vector4(0, 0, 6, 0);
    Width(sign.gameObject, 26);
    var content = Column(body, title);
    content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(6, 6, 4, 8);
    Add<Image>(content.gameObject).color = band;
    content.gameObject.SetActive(open);
    var b = Add<Button>(head.gameObject);
    b.onClick.AddListener((UnityEngine.Events.UnityAction)(() =>
    {
      var now = !content.gameObject.activeSelf;
      content.gameObject.SetActive(now);
      sign.text = now ? "–" : "+";
      var names = Names(Plugin.Cfg.StudioOpenSections.Value);
      if (now)
      {
        names.Add(title);
      }
      else
      {
        names.Remove(title);
      }
      Plugin.Cfg.StudioOpenSections.Value = string.Join(",", names);
      FitScroll();
    }));
    Add<Image>(head.gameObject).color = band;
    Sections.Add((title, head.gameObject, content.gameObject, prev != null && prev.name == "Line" ? prev : null));
    return content;
  }

  static bool IsHidden(string key) =>
    Names(Plugin.Cfg.StudioHiddenSections.Value).Contains(key) || (key == "Decals" && !Plugin.DecalsOn);

  static void FlipHidden(string key)
  {
    var names = Names(Plugin.Cfg.StudioHiddenSections.Value);
    if (!names.Remove(key))
    {
      names.Add(key);
    }
    Plugin.Cfg.StudioHiddenSections.Value = string.Join(",", names);
    ApplySections();
  }

  /// <summary>Hidden sections off the panel (header, content and rule); the Show sections rows say which.</summary>
  static void ApplySections()
  {
    foreach (var (key, head, content, line) in Sections)
    {
      if (key is "Mods" or "Show sections" or BuildingsTitle)
      {
        continue;
      }
      var hidden = IsHidden(key);
      head.SetActive(!hidden);
      line?.SetActive(!hidden);
      if (hidden)
      {
        content.SetActive(false);
      }
      else
      {
        content.SetActive(Names(Plugin.Cfg.StudioOpenSections.Value).Contains(key));
      }
    }
    foreach (var (key, label) in ShowRows)
    {
      var hidden = IsHidden(key);
      label.text = key + (hidden ? ": hidden" : ": shown");
      label.color = hidden ? Muted : TextColor;
    }
    FitScroll();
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
  internal static bool ListOpen()
  {
    var es = UnityEngine.EventSystems.EventSystem.current;
    if (es == null)
    {
      return false;
    }
    var data = new UnityEngine.EventSystems.PointerEventData(es) { position = new Vector2(Screen.width * 0.55f, Screen.height * 0.5f) };
    var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
    es.RaycastAll(data, hits);
    // The game's first four hits: a mod panel dragged to the middle of the screen sorts above them and doesn't count.
    for (int i = 0, seen = 0; i < hits.Count && seen < 4; i++)
    {
      var root = hits[i].gameObject?.transform.root;
      if (root != null && PanelClicks.IsPanel(root.name))
      {
        continue;
      }
      seen++;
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

  static TextMeshProUGUI? _menuSizeLabel;

  static string MenuSizeText => $"Menu size: {Mathf.Clamp(Plugin.Cfg.MenuSize.Value, 60, 100)} %";

  static void MenuSizeBy(int step) => Plugin.Cfg.MenuSize.Value = Mathf.Clamp(Plugin.Cfg.MenuSize.Value + step, 60, 100);

  /// <summary>The menu size changed, here or in the settings file.</summary>
  internal static void MenuSizeChanged()
  {
    Resize();
    if (_menuSizeLabel != null && !_menuSizeLabel.WasCollected)
    {
      _menuSizeLabel.text = MenuSizeText;
    }
  }

  /// <summary>Every frame: the scroll area as tall as the sections, at most down to the bottom of the screen (the canvas is
  /// Tall units high; the panel's top sits at StudioTop, or where the player dragged it, under it the header and the
  /// panel's padding).</summary>
  internal static void FitScroll()
  {
    if (_scrollRow == null || _scrollRow.WasCollected || _content == null || !_open)
    {
      return;
    }
    // Place keeps the top at the anchors (pivot at the top, no offset), the default place's or the dragged one's.
    var top = _panel != null && !_panel.WasCollected ? 1f - _panel.anchorMax.y : Plugin.Cfg.StudioTop.Value;
    var max = Tall * (1f - top) - 26 - 6 - 16 - 24 - (_notice != null && _notice.activeSelf ? NoticeHeight + 6 : 0)
      - (_update != null && _update.activeSelf ? UpdateHeight + 6 : 0);
    var h = Mathf.Clamp(_content.rect.height, 40, Mathf.Max(120, max));
    var l = _scrollRow.GetComponent<LayoutElement>();
    if (l != null && Mathf.Abs(l.preferredHeight - h) > 0.5f)
    {
      l.preferredHeight = h;
      l.minHeight = h;
    }
  }

  /// <summary>The panel's top part that stays on screen wherever it is dragged (canvas units): the header, the padding
  /// and the scroll area's least height (FitScroll fits the rest above the screen's bottom).</summary>
  const float KeepOnScreen = 200;

  /// <summary>Just left of the Painter's right-hand column (Studio settings), or where the player dragged it.</summary>
  static void Place()
  {
    if (_panel == null || _panel.WasCollected)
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
    PanelPlaces.Apply(_panel, PanelPlaces.Studio, KeepOnScreen);
  }

  /// <summary>The Mods section: shown once a mod asked for a toggle, a row per toggle, each saying on or off for the
  /// scheme on show.</summary>
  static void RefreshMods()
  {
    if (_modsBox == null || _modsParts == null)
    {
      return;
    }
    var toggles = SchemeExtras.Toggles;
    var colours = SchemeExtras.ColourRows;
    var any = toggles.Count > 0 || colours.Count > 0 || RemForgePanel.Showing || Studio.TitanSize.Available || DeskOn;
    if (_modsParts[1].activeSelf != any)
    {
      foreach (var g in _modsParts.Take(2))
      {
        g.SetActive(any);
      }
      _modsParts[2].SetActive(any && Names(Plugin.Cfg.StudioOpenSections.Value).Contains("Mods"));
      FitScroll();
    }
    if (ModRows.Count != toggles.Count || ModRows.Where((r, i) => r.Toggle != toggles[i]).Any()
      || ModColours.Count != colours.Count || ModColours.Where((r, i) => r.Row != colours[i]).Any())
    {
      for (var i = _modsBox.childCount - 1; i >= 0; i--)
      {
        UnityEngine.Object.Destroy(_modsBox.GetChild(i).gameObject);
      }
      ModRows.Clear();
      ModColours.Clear();
      foreach (var t in toggles)
      {
        var mod = t.Mod;
        ModRows.Add((t, Btn(Row(_modsBox, 26), t.Label, () => SchemeExtras.Flip(mod), 0, Look.Normal).label));
      }
      // Colour rows (Dec 19, DoW4 Beam Colours): a caption with the scheme's colour, then Stock and the swatches, six to
      // a line.
      foreach (var c in colours)
      {
        var mod = c.Mod;
        var caption = Caption(_modsBox, c.Label);
        var line = Row(_modsBox, 26);
        var stock = Btn(line, "Stock", () => SchemeExtras.Pick(mod, null), 70, Look.Normal).label;
        var swatches = new List<(string, Outline)>();
        var inLine = 1;
        foreach (var hex in c.Colours)
        {
          if (inLine == 6)
          {
            line = Row(_modsBox, 26);
            inLine = 0;
          }
          var h = hex;
          var (img, _) = Btn(line, "", () => SchemeExtras.Pick(mod, h), 30, Look.Normal);
          img.color = ColorUtility.TryParseHtmlString(h, out var col) ? col : TextColor;
          swatches.Add((h, img.gameObject.GetComponent<Outline>()));
          inLine++;
        }
        // Any colour (Dec 20): the rest of the last line opens a hue, saturation and brightness picker under the row.
        if (inLine == 6)
        {
          line = Row(_modsBox, 26);
        }
        var picker = new ColourPicker(_modsBox, line, mod, c.Label, c.Colours);
        ModColours.Add((c, caption, stock, swatches, picker));
      }
    }
    var scheme = SchemeExtras.Current;
    foreach (var (t, label) in ModRows)
    {
      var on = scheme != null && SchemeExtras.IsOn(t.Mod, scheme);
      label.text = t.Label + (scheme == null ? ": your saved schemes only" : on ? ": on" : ": off");
      label.color = on ? Gold : TextColor;
    }
    foreach (var (row, caption, stock, swatches, picker) in ModColours)
    {
      var now = scheme != null ? SchemeExtras.Get(row.Mod, scheme) : null;
      caption.text = row.Label + (scheme == null ? ": your saved schemes only" : now != null ? ": " + now.ToUpperInvariant() : ": stock");
      stock.color = scheme != null && now == null ? Gold : TextColor;
      picker.Refresh(now);
      foreach (var (hex, frame) in swatches)
      {
        if (frame == null || frame.WasCollected)
        {
          continue;
        }
        var picked = now != null && string.Equals(now, hex, StringComparison.OrdinalIgnoreCase);
        frame.effectColor = picked ? Gold : LineColor;
        frame.effectDistance = picked ? new Vector2(3, -3) : new Vector2(1, -1);
      }
    }
  }

  /// <summary>
  /// The Building colours section: built last, then moved to the top of the sections with a rule under it. Its band is
  /// dark so Camera's stays light below it. Hidden until a building is on show; rows are made in RefreshBuildings.
  /// </summary>
  static void BuildBuildings(RectTransform body)
  {
    var section = Section(body, BuildingsTitle, false);
    var (_, head, content, _) = Sections[^1];
    // Open whenever it appears, unless folded this session (Section's own click folds it and saves that; this one
    // remembers it for RefreshBuildings).
    _buildingsFolded = false;
    _buildingsSign = head.GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.text is "+" or "–");
    head.GetComponent<Button>().onClick.AddListener((UnityEngine.Events.UnityAction)(() => _buildingsFolded = !content.activeSelf));
    Line(body);
    var rule = body.GetChild(body.childCount - 1).gameObject;
    head.transform.SetSiblingIndex(0);
    content.transform.SetSiblingIndex(1);
    rule.transform.SetSiblingIndex(2);
    head.GetComponent<Image>().color = BandDark;
    content.GetComponent<Image>().color = BandDark;
    var hint = Label(section, "Details: fronts, doors and add-ons. Body: the rest. Saved with the scheme, for single-player battles too.", 12, Muted);
    hint.enableWordWrapping = true;
    Height(hint.gameObject, 30);
    var note = Label(section, "Pick or save one of your own schemes to colour its buildings.", 12, Gold);
    Height(note.gameObject, 18);
    _buildingsNote = note.gameObject;
    _buildingsNote.SetActive(false);
    _buildingsBox = Column(section, "Building rows");
    _buildingsParts = new[] { head, content, rule };
    foreach (var g in _buildingsParts)
    {
      g.SetActive(false);
    }
  }

  /// <summary>A building row: its label and colour, Stock, the four swatches and Any colour, then a line with the
  /// scheme's own colours.</summary>
  static void BuildBuildingRows()
  {
    for (var i = _buildingsBox!.childCount - 1; i >= 0; i--)
    {
      Object.Destroy(_buildingsBox.GetChild(i).gameObject);
    }
    BuildingRows.Clear();
    var fixedCount = BuildingColours.Swatches.Length;
    foreach (var r in BuildingColours.PanelRows)
    {
      var mod = r.Mod;
      var caption = Caption(_buildingsBox, r.Label);
      var line = Row(_buildingsBox, 26);
      var stock = Btn(line, "Stock", () => SchemeExtras.Pick(mod, null), 70, Look.Normal).label;
      var schemeLine = Row(_buildingsBox, 26);
      var schemeLabel = Label(schemeLine, "Scheme", 12, Muted, TextAlignmentOptions.MidlineRight);
      schemeLabel.margin = new Vector4(0, 0, 4, 0);
      Width(schemeLabel.gameObject, 70);
      var swatches = new List<(int, Image, Outline)>();
      for (var i = 0; i < BuildingPicks.Length; i++)
      {
        var pick = i;
        var (img, _) = Btn(i < fixedCount ? line : schemeLine, "", () =>
        {
          if (BuildingPicks[pick] != "")
          {
            SchemeExtras.Pick(mod, BuildingPicks[pick]);
          }
        }, 30, Look.Normal);
        img.color = ColorUtility.TryParseHtmlString(BuildingPicks[i], out var col) ? col : ButtonColor;
        if (i >= fixedCount)
        {
          Tip(img, $"This scheme's {new[] { "primary", "secondary", "tertiary" }[i - fixedCount]} colour");
        }
        swatches.Add((i, img, img.gameObject.GetComponent<Outline>()));
      }
      // Any colour goes at the end of the first line; its sliders open under the Scheme line.
      var picker = new ColourPicker(_buildingsBox, line, mod, r.Long, BuildingPicks);
      schemeLine.gameObject.SetActive(_schemeLines);
      BuildingRows.Add((r, caption, stock, swatches, schemeLine.gameObject, picker));
    }
    FitScroll();
  }

  /// <summary>Twice a second: the section shown while a building is on show and the Styles tab's own Building colours
  /// sections are not (BuildingSection: the Basic tab, or the sections couldn't be added), kept as it is while a parade
  /// runs through the units; its rows for the scheme on show. Open when it appears (round 2, Dec 20: a folded header at
  /// the top was easy to miss); its header still folds it. The Painter's building is painted by
  /// BuildingColours.PainterTick from the Driver.</summary>
  static float _squadAt;

  /// <summary>A Squad looks button's action, then the section's texts at once (not at the next half second).</summary>
  static void SquadNow(Action a)
  {
    a();
    _squadAt = 0;
    RefreshSquad();
  }

  /// <summary>The Squad looks section's texts, twice a second (they read the mod texts).</summary>
  static void RefreshSquad()
  {
    if (_squadLabel == null || !_squadLabel.gameObject.activeInHierarchy || Time.unscaledTime < _squadAt)
    {
      return;
    }
    _squadAt = Time.unscaledTime + 0.5f;
    _squadLabel.text = SquadLooks.Line;
    _squadOrderLabel!.text = SquadLooks.OrderLabel;
    if (_squadRoleLabel != null)
    {
      _squadRoleLabel.text = SquadLooks.RoleLabel;
    }
    var look = SquadLooks.LookOnShow(out var back);
    _squadBack?.SetActive(look != null);
    _squadLookLabel!.text = look ?? "";
    _squadBackLabel!.text = back;
    _squadPreviewLabel!.text = SquadLooks.PreviewLabel;
    var open = SquadLooks.PickMode != "";
    if (_squadPick!.activeSelf != open)
    {
      _squadPick.SetActive(open);
    }
    if (!open)
    {
      return;
    }
    _squadPickTitle!.text = SquadLooks.PickTitle;
    var items = SquadLooks.PickItems;
    for (var i = 0; i < SquadLooks.PickRows; i++)
    {
      var k = SquadLooks.PickPage * SquadLooks.PickRows + i;
      var (img, label) = _squadPickRows[i];
      img.gameObject.SetActive(k < items.Count);
      label.text = k < items.Count ? items[k].Label : "";
    }
    _squadPageLabel!.text = $"{SquadLooks.PickPage + 1} of {SquadLooks.PickPages}";
  }

  static void RefreshBuildings()
  {
    if (_buildingsParts == null || _buildingsBox == null || _buildingsBox.WasCollected)
    {
      return;
    }
    var rows = BuildingColours.PanelRows;
    var show = rows.Count > 0 && (Studio.Parade.Busy ? _buildingsParts[0].activeSelf : BuildingColours.OnShow && !BuildingSection.Showing);
    if (_buildingsParts[0].activeSelf != show)
    {
      _buildingsParts[0].SetActive(show);
      _buildingsParts[2].SetActive(show);
      _buildingsParts[1].SetActive(show && !_buildingsFolded);
      if (_buildingsSign != null && !_buildingsSign.WasCollected)
      {
        _buildingsSign.text = _buildingsFolded ? "+" : "–";
      }
      FitScroll();
    }
    if (!show)
    {
      return;
    }
    var scheme = SchemeExtras.Current;
    if (_buildingsNote != null && _buildingsNote.activeSelf != (scheme == null))
    {
      _buildingsNote.SetActive(scheme == null);
      FitScroll();
    }
    // The scheme's own colours, in place: the swatches read them when clicked.
    var colours = BuildingColours.GameColours();
    var fixedCount = BuildingColours.Swatches.Length;
    for (var i = 0; i < 3; i++)
    {
      BuildingPicks[fixedCount + i] = colours.Length == 3 ? colours[i] : "";
    }
    var lines = colours.Length == 3;
    if (_buildingsVersion != BuildingColours.RowsVersion)
    {
      _buildingsVersion = BuildingColours.RowsVersion;
      _schemeLines = lines;
      BuildBuildingRows();
    }
    else if (_schemeLines != lines)
    {
      _schemeLines = lines;
      foreach (var row in BuildingRows)
      {
        row.SchemeLine.SetActive(lines);
      }
      FitScroll();
    }
    foreach (var (row, caption, stock, swatches, _, picker) in BuildingRows)
    {
      var now = scheme != null ? SchemeExtras.Get(row.Mod, scheme) : null;
      caption.text = row.Label + (scheme == null ? "" : now != null ? ": " + now.ToUpperInvariant() : ": stock");
      stock.color = scheme != null && now == null ? Gold : TextColor;
      picker.Refresh(now);
      foreach (var (pick, img, frame) in swatches)
      {
        if (frame == null || frame.WasCollected)
        {
          continue;
        }
        var hex = BuildingPicks[pick];
        if (pick >= fixedCount && ColorUtility.TryParseHtmlString(hex, out var c))
        {
          img.color = c;
        }
        var picked = now != null && hex != "" && string.Equals(now, hex, StringComparison.OrdinalIgnoreCase);
        frame.effectColor = picked ? Gold : LineColor;
        frame.effectDistance = picked ? new Vector2(3, -3) : new Vector2(1, -1);
      }
    }
  }

  static void Refresh()
  {
    if (_freeLabel == null)
    {
      return;
    }
    var shown = Studio.Scene?._archetype?.Identifier ?? "";
    var early = shown == "spm_primarch" || shown.StartsWith("imp_");
    // Safe mode after a crash in multiplayer: why the Decals section is gone this session.
    // A scheme whose .scheme file has other decal places than the mod's record (GreyMagno, Dec 14; Andreas, Dec 16:
    // "just highlight if the mod is absent but the file is present in the painter menu as a warning").
    var fileDiffers = Studio.DecalStore.FileDiffersOf(SchemeExtras.Current).Count > 0;
    var note = fileDiffers ? FileNote : early ? EarlyNote : Session.SafeDecals ? Session.SafeNote : "";
    if (_noticeText != null && !_noticeText.WasCollected && note != "" && _noticeText.text != note)
    {
      _noticeText.text = note;
    }
    if (_notice != null && !_notice.WasCollected && _notice.activeSelf != (note != ""))
    {
      _notice.SetActive(note != "");
      FitScroll();
    }
    var update = Studio.SiteUpdate.Show;
    if (_update != null && !_update.WasCollected && _update.activeSelf != update)
    {
      _update.SetActive(update);
      FitScroll();
    }
    if (update && _updateLabel != null && _updateLine != null)
    {
      _updateLabel.text = Studio.SiteUpdate.Label;
      _updateLine.text = Studio.SiteUpdate.Line;
    }
    _freeLabel.text = Studio.FreeCam.On ? "Free cam: on" : "Free camera";
    RefreshEffects();
    if (_tiltLabel != null)
    {
      _tiltLabel.text = Studio.Tilt.Label;
      _tiltLabel.color = Studio.Tilt.Active ? Gold : TextColor;
    }
    if (_remForgeRow != null && _remForgeLabel != null)
    {
      var show = RemForgePanel.Showing;
      if (_remForgeRow.gameObject.activeSelf != show)
      {
        _remForgeRow.gameObject.SetActive(show);
        FitScroll();
      }
      _remForgeLabel.text = RemForgePanel.Label;
      _remForgeLabel.color = RemForgePanel.Hidden ? Gold : TextColor;
    }
    if (_titanRow != null && _titanLabel != null)
    {
      var show = Studio.TitanSize.Available;
      if (_titanRow.gameObject.activeSelf != show)
      {
        _titanRow.gameObject.SetActive(show);
        FitScroll();
      }
      _titanLabel.text = Studio.TitanSize.Label;
      _titanLabel.color = Studio.TitanSize.Full ? Gold : TextColor;
    }
#if DESK
    if (_deskRow != null && _deskLabel != null)
    {
      var show = Plugin.Cfg.Desk.Value;
      if (_deskRow.gameObject.activeSelf != show)
      {
        _deskRow.gameObject.SetActive(show);
        FitScroll();
      }
      _deskLabel.text = DeskPanel.Label;
      _deskLabel.color = DeskPanel.Shown ? Gold : TextColor;
    }
#endif
    if (_liftLabel != null)
    {
      _liftLabel.text = Studio.Tilt.LiftText;
      _liftLabel.color = Studio.Tilt.Lift > 0 ? Gold : TextColor;
    }
    _freeLabel.color = Studio.FreeCam.On ? Gold : TextColor;
    RefreshMods();
    RefreshBuildings();
    _speedLabel!.text = $"Speed {Studio.FreeCam.Speed:0.#} m/s";
    _poseLabel!.text = Studio.Parade.HasPicked ? "Copy: " + Studio.Parade.PickedPose.Split(" · ").Last() : Studio.Pose.Name;
    _pauseLabel!.text = Studio.Pose.Paused ? "Play" : "Pause";
    _ridersLabel!.text = Studio.Riders.Label;
    _tposeLabel!.text = Studio.TPose.Label;
    _tposeLabel.color = Studio.TPose.On ? Gold : TextColor;
    _weaponsLabel!.text = Studio.Weapons.Label;
    _cageLabel!.text = RollCage.Label(RollCage.Kind.Warsuit);
    _cageLabel.color = RollCage.Hidden(RollCage.Kind.Warsuit) ? Gold : TextColor;
    _sentinelCageLabel!.text = RollCage.Label(RollCage.Kind.Sentinel);
    _sentinelCageLabel.color = RollCage.Hidden(RollCage.Kind.Sentinel) ? Gold : TextColor;
    var unitOn = Studio.Scene?._archetype?.Identifier ?? "";
    var warsuit = unitOn == "spm_invictor" || unitOn.StartsWith("spm_invictor_", StringComparison.Ordinal);
    var sentinel = unitOn == "imp_sentinel" || unitOn.StartsWith("imp_sentinel_", StringComparison.Ordinal);
    if (_warsuitCageBtn != null && _warsuitCageBtn.activeSelf != warsuit)
    {
      _warsuitCageBtn.SetActive(warsuit);
    }
    if (_sentinelCageBtn != null && _sentinelCageBtn.activeSelf != sentinel)
    {
      _sentinelCageBtn.SetActive(sentinel);
    }
    if (_cageRow != null && _cageRow.activeSelf != (warsuit || sentinel))
    {
      _cageRow.SetActive(warsuit || sentinel);
    }
    _partLabel!.text = Studio.Parts.ListText;
    _clickAddsLabel!.text = Studio.Parts.ClickAdds ? "Click adds: on" : "Click adds: off";
    _clickAddsLabel.color = Studio.Parts.ClickAdds ? Gold : TextColor;
    _undoKeyLabel!.text = Plugin.Cfg.UndoSelectedPart.Value ? "Ctrl+Z: selected part" : "Ctrl+Z: whole scheme";
    _undoKeyLabel.color = Plugin.Cfg.UndoSelectedPart.Value ? Gold : TextColor;
    _quickBodyLabel!.text = Studio.Parts.BodyText;
    _quickKindLabel!.text = Studio.Parts.KindText;
    _boxLabel!.text = Studio.Parts.BoxArmed ? "Box: drag on the model" : "Box select";
    _boxLabel.color = Studio.Parts.BoxArmed ? Gold : TextColor;
    var pod = Studio.Pod.Has;
    if (_podRow != null && _podRow.activeSelf != pod)
    {
      _podRow.SetActive(pod);
    }
    _podLabel!.text = Studio.Pod.Label;
    _podLabel.color = Studio.Pod.Closed ? Gold : TextColor;
    _poseSpeed!.text = $"Speed {Studio.Pose.Speed:0.##}x";
    _formationLabel!.text = Studio.Parade.Formation + (Studio.Parade.Count > 0 ? $" ({Studio.Parade.Count})" : "");
    RefreshSquad();
    _arrangeLabel!.text = Studio.Parade.Arranging ? "Arranging" : "Arrange";
    _arrangeLabel.color = Studio.Parade.Arranging ? Gold : TextColor;
    _removeLabel!.text = Studio.Parade.Selected != "" ? "Remove" : "Undo";
    _picked?.SetActive(Studio.Parade.Arranging);
    _pickedLabel!.text = Studio.Parade.Selected == "" ? "Nothing picked"
      : "Picked: " + Studio.Parade.Selected + (Studio.Parade.PickedFromOtherArmy ? " (another army)" : "");
    _modelLabel!.text = Studio.Parade.ModelHidden ? "Show model" : "Hide model";
    _uiLabel!.text = "Picture (F7)";
    _decalNamesLabel!.text = DecalNames.Label;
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
    _decalPlaceLabel!.text = Studio.DecalPlace.Armed == "add" ? "Now click the model" : "+ New decal";
    _decalHint!.text = Studio.Decals.Hint;
    _armyTypeLabel!.text = Studio.Decals.ArmyTypeName;
    _symbolArmyLabel!.text = Studio.Decals.SymbolArmyText;
    _pasteModeLabel!.text = Studio.Decals.PasteModeText;
    _decalCopyLabel!.text = Studio.Decals.CopyText;
    var undos = Studio.History.On ? Studio.History.UndoCount : Studio.Decals.UndoCount;
    _decalUndoLabel!.text = undos > 0 ? $"Undo {undos}" : "Undo";
    _decalArrowsLabel!.text = Plugin.Cfg.DecalArrows.Value ? "Arrows: on" : "Arrows: off";
    _decalRingLabel!.text = Plugin.Cfg.DecalRing.Value ? "Ring: on" : "Ring: off";
    _decalTileLabel!.text = Studio.Decals.TilingText;
    _decalFinishLabel!.text = Studio.DecalFinish.Text;
    _decalSeeLabel!.text = Studio.DecalFinish.SeeLine;
    _baseArmyLabel!.text = Studio.BaseArmy.Text;
    for (var n = 0; n < 4; n++)
    {
      _decalHideLabels[n]!.text = Studio.DecalFinish.Hidden(n) ? $"Show {n + 1}" : $"Hide {n + 1}";
    }
    _animeLabel!.text = Studio.Anime.Label;
    _backgroundLabel!.text = Studio.PhotoStudio.BackgroundText;
    _lampLabel!.text = Studio.PhotoStudio.PickedText;
    _lampColourLabel!.text = Studio.PhotoStudio.ColourText;
    _painterLightsLabel!.text = Studio.PhotoStudio.PainterLightsText;
    _painterLightsLabel.color = Studio.PhotoStudio.PainterLightsOff ? Gold : TextColor;
    _animeComicLabel!.text = Studio.Anime.ComicLabel;
    _animeRimLabel!.text = Studio.Anime.RimLabel;
    _animeScopeLabel!.text = Studio.Anime.ScopeLabel;
    _decalSizeLabel!.text = Studio.Decals.SizeText;
    _decalLayerLabel!.text = Studio.Decals.LayerText;
    _decalUndoLabel.color = undos > 0 ? TextColor : Muted;
    _decalMoveLabel!.text = Studio.DecalPlace.Armed == "move" ? "Now click the model" : "Move to click";
    _decalMoveLabel.color = Studio.DecalPlace.Armed == "move" ? Gold : TextColor;
    PatternSize.Tick();
    _patternSizeLabel!.text = PatternSize.Text;
    if (_seeWanted >= 0 && Time.unscaledTime >= _seeAt)
    {
      // The slider's last place, once it rests for a moment: each opacity splits the unit's mesh again.
      var wanted = _seeWanted;
      _seeWanted = -1;
      Say(SeeThrough.Set(wanted));
    }
    _seeScopeLabel!.text = SeeThrough.ScopeText;
    _seeLabel!.text = _seeWanted >= 0 ? $"Opacity {_seeWanted} %" : SeeThrough.Line;
    if (_seeWanted < 0)
    {
      _settingTuners = true;
      _seeSlider!.SetValueWithoutNotify((SeeThrough.Percent ?? 50) / 100f);
      _settingTuners = false;
    }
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
    if (_decalSaid != null && _decalSaid.gameObject.activeSelf && Time.unscaledTime > _decalSaidUntil && Studio.DecalPlace.Armed == "")
    {
      _decalSaid.gameObject.SetActive(false);
    }
    if (_status != null && (_sayUntil == 0 || Time.unscaledTime > _sayUntil))
    {
      _sayUntil = 0;
      _status.text = Studio.Parade.Busy ? Studio.Parade.Activity : "";
    }
  }

  /// <summary>Dev: what each part of Refresh costs (ms over 5 runs each), slowest first.</summary>
  internal static string PerfPanel()
  {
    var parts = new (string, Action)[]
    {
      ("FileDiffersOf", () => Studio.DecalStore.FileDiffersOf(SchemeExtras.Current)),
      ("RefreshEffects", RefreshEffects), ("RefreshMods", RefreshMods), ("RefreshBuildings", RefreshBuildings),
      ("Parts.ListText", () => _ = Studio.Parts.ListText), ("Parts.BodyText", () => _ = Studio.Parts.BodyText), ("Parts.KindText", () => _ = Studio.Parts.KindText),
      ("Decals.PickedName", () => _ = Studio.Decals.PickedName), ("Decals.PickedIsFree", () => _ = Studio.Decals.PickedIsFree),
      ("Decals.SymbolName", () => _ = Studio.Decals.SymbolName), ("Decals.SymbolSprite", () => _ = Studio.Decals.SymbolSprite),
      ("Decals.Hint", () => _ = Studio.Decals.Hint), ("Decals.ArmyTypeName", () => _ = Studio.Decals.ArmyTypeName),
      ("Decals.SymbolArmyText", () => _ = Studio.Decals.SymbolArmyText), ("Decals.PasteModeText", () => _ = Studio.Decals.PasteModeText),
      ("Decals.CopyText", () => _ = Studio.Decals.CopyText), ("Decals.UndoCount", () => _ = Studio.Decals.UndoCount),
      ("Decals.TilingText", () => _ = Studio.Decals.TilingText), ("DecalFinish.Text", () => _ = Studio.DecalFinish.Text),
      ("DecalFinish.SeeLine", () => _ = Studio.DecalFinish.SeeLine), ("BaseArmy.Text", () => _ = Studio.BaseArmy.Text),
      ("Decals.SizeText", () => _ = Studio.Decals.SizeText), ("Decals.LayerText", () => _ = Studio.Decals.LayerText),
      ("Decals.Hidden", () => _ = Studio.Decals.Blocked == "" && Studio.Decals.Hidden(Studio.Decals.Picked)),
      ("Anime", () => { _ = Studio.Anime.Label; _ = Studio.Anime.ComicLabel; _ = Studio.Anime.RimLabel; _ = Studio.Anime.ScopeLabel; }),
      ("PhotoStudio", () => { _ = Studio.PhotoStudio.BackgroundText; _ = Studio.PhotoStudio.PickedText; _ = Studio.PhotoStudio.ColourText; _ = Studio.PhotoStudio.PainterLightsText; }),
      ("PatternSize", () => { PatternSize.Tick(); _ = PatternSize.Text; _ = PatternSize.Position; }),
      ("Pose/Parade", () => { _ = Studio.Pose.Name; _ = Studio.Pose.Progress; _ = Studio.Parade.Formation; _ = Studio.Riders.Label; _ = Studio.TPose.Label; _ = Studio.Weapons.Label; _ = RollCage.Label(RollCage.Kind.Warsuit); _ = RollCage.Label(RollCage.Kind.Sentinel); _ = Studio.Pod.Label; }),
      ("Tilt/Titan/RemForge", () => { _ = Studio.Tilt.Label; _ = Studio.Tilt.LiftText; _ = Studio.TitanSize.Available; _ = Studio.TitanSize.Label; _ = RemForgePanel.Showing; _ = RemForgePanel.Label; }),
      ("SiteUpdate", () => { _ = Studio.SiteUpdate.Show; }),
      ("BattleLight", () => _ = Studio.BattleLight.List),
      ("Tuners", () => { foreach (var (_, _, position, text) in Tuners) { _ = position(); _ = text(); } }),
      ("Scenes/Effects/Diorama", () => { _ = Studio.Scenes.Current; _ = Studio.Effects.GroupName; _ = Studio.Effects.Current; _ = Studio.Diorama.Current; }),
      ("Refresh (all)", Refresh),
    };
    var rows = new List<(double ms, string name)>();
    foreach (var (name, a) in parts)
    {
      var sw = System.Diagnostics.Stopwatch.StartNew();
      try
      {
        for (var i = 0; i < 5; i++)
        {
          a();
        }
      }
      catch (Exception e)
      {
        rows.Add((-1, name + " threw " + e.GetType().Name));
        continue;
      }
      rows.Add((sw.Elapsed.TotalMilliseconds / 5, name));
    }
    return string.Join("\n", rows.OrderByDescending(r => r.ms).Select(r => $"{r.ms,8:0.000} ms  {r.name}"));
  }

  /// <summary>Dev: the effects grid shown and built now; how many names it holds.</summary>
  internal static string EffectGridTest()
  {
    if (_effectGrid == null)
    {
      return "no grid";
    }
    _effectGrid.gameObject.SetActive(true);
    _effectPageRow?.SetActive(true);
    Studio.Effects.GridChanged = true;
    RefreshEffects();
    return $"grid tiles {_effectGrid.childCount}, page label '{_effectPageLabel?.text}'";
  }

  /// <summary>The Effects section's labels and, when it is open and something changed, its grid of names.</summary>
  static void RefreshEffects()
  {
    if (_previewLabel != null)
    {
      _previewLabel.text = Studio.Effects.PreviewMode ? "Preview: on" : "Preview";
      _previewLabel.color = Studio.Effects.PreviewMode ? Gold : TextColor;
    }
    if (_effectPickedLabel != null)
    {
      _effectPickedLabel.text = Studio.Parade.EffectPickedText;
    }
    if (_effectGrid == null || _effectGrid.WasCollected)
    {
      return;
    }
    if (_effectGridLabel != null)
    {
      _effectGridLabel.text = _effectGrid.gameObject.activeSelf ? "Hide the list" : "Show the list";
    }
    if (!_effectGrid.gameObject.activeSelf || !Studio.Effects.GridChanged)
    {
      return;
    }
    Studio.Effects.GridChanged = false;
    var names = Studio.Effects.Names();
    var pages = Math.Max(1, (names.Count + EffectsPerPage - 1) / EffectsPerPage);
    _effectPage = ((_effectPage % pages) + pages) % pages;
    if (_effectPageLabel != null)
    {
      _effectPageLabel.text = $"{Studio.Effects.GroupName}: page {_effectPage + 1}/{pages} ({names.Count})";
    }
    for (var i = _effectGrid.childCount - 1; i >= 0; i--)
    {
      UnityEngine.Object.Destroy(_effectGrid.GetChild(i).gameObject);
    }
    var width = _effectGrid.rect.width > 40 ? _effectGrid.rect.width : 393f;
    var grid = _effectGrid.GetComponent<GridLayoutGroup>();
    if (grid != null)
    {
      grid.cellSize = new Vector2(Mathf.Max(50f, (width - 9f) / 4f), 26f);
    }
    for (var i = _effectPage * EffectsPerPage; i < Math.Min(names.Count, (_effectPage + 1) * EffectsPerPage); i++)
    {
      var index = i;
      var (img, label) = Btn(_effectGrid, names[i], () =>
      {
        Studio.Effects.Choose(index);
        Studio.Effects.GridChanged = true;
      }, 0, Look.Normal);
      Fit(label, 11);
      label.fontStyle = FontStyles.Normal;
      if (i == Studio.Effects.Index)
      {
        img.color = new Color(Gold.r, Gold.g, Gold.b, 0.45f);
      }
    }
  }

  /// <summary>A light slider: its name, the slider and its value.</summary>
  /// <summary>A row of the Adjust all styles section: -, a slider from -100% to +100% (0 in the middle), +.</summary>
  static void AdjustRow(RectTransform parent, string name, Studio.SchemeAdjust.Kind kind)
  {
    var row = Row(parent, 20);
    var label = Label(row, name, 12, Muted, TextAlignmentOptions.MidlineLeft);
    Width(label.gameObject, 50);
    Btn(row, "-", () => Studio.SchemeAdjust.Step(kind, -1), 28, Look.Normal);
    var slider = Slide(row, f =>
    {
      if (!_settingTuners)
      {
        Studio.SchemeAdjust.Set(kind, (f - 0.5f) * 2f);
      }
    });
    Btn(row, "+", () => Studio.SchemeAdjust.Step(kind, 1), 28, Look.Normal);
    var value = Label(row, "", 12, Muted, TextAlignmentOptions.MidlineRight);
    Width(value.gameObject, 40);
    Tuners.Add((slider, value, () => Studio.SchemeAdjust.Offset(kind) / 2f + 0.5f, () => $"{Studio.SchemeAdjust.Offset(kind) * 100:+0;-0;0}%"));
  }

  static RectTransform? _tip;
  static Image? _tipSwatch;
  static TextMeshProUGUI? _tipText;

  const string PainterOnly = "Painter only: the anime and comic looks show in the Painter and its pictures,\nnot in battles (yet).";

  // Hover texts of panel buttons.
  static readonly List<(RectTransform rect, string text)> Tips = new();

  static void Tip(Component c, string text)
  {
    Tips.RemoveAll(t => t.rect == null || t.rect.WasCollected);
    Tips.Add((c.GetComponent<RectTransform>(), text));
  }

  /// <summary>The hover text of the panel button under the cursor. False when there is none.</summary>
  internal static bool ButtonTip(Vector2 cursor)
  {
    if (!Over(cursor))
    {
      return false;
    }
    foreach (var (rect, text) in DecalNames.On ? Tips.Concat(SymbolTips) : Tips)
    {
      if (rect != null && !rect.WasCollected && rect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rect, cursor, null))
      {
        ShowTip(null, text, cursor);
        return true;
      }
    }
    return false;
  }

  /// <summary>The style label next to the cursor (screen pixels, origin bottom left), kept on screen.</summary>
  internal static void ShowTip(Color? swatch, string text, Vector2 at)
  {
    if (_tip == null || _tip.WasCollected || _tipSwatch == null || _tipText == null)
    {
      return;
    }
    if (_tipSwatch.gameObject.activeSelf != swatch.HasValue)
    {
      _tipSwatch.gameObject.SetActive(swatch.HasValue);
    }
    if (swatch is { } c)
    {
      _tipSwatch.color = new Color(c.r, c.g, c.b, 1f);
    }
    if (_tipText.text != text)
    {
      _tipText.text = text;
    }
    var k = Tall / Mathf.Max(1, Screen.height);
    var p = (at + new Vector2(18, -18)) * k;
    var size = _tip.sizeDelta;
    var width = Screen.width * k;
    p.x = Mathf.Min(p.x, width - size.x - 4);
    p.y = Mathf.Max(p.y, size.y + 4);
    _tip.anchoredPosition = p;
    _tip.gameObject.SetActive(true);
  }

  internal static string TipState() => _tip == null || _tip.WasCollected ? "no tip"
    : $"tip active {_tip.gameObject.activeSelf}/{_tip.gameObject.activeInHierarchy} at {_tip.anchoredPosition} size {_tip.sizeDelta} text \"{_tipText?.text}\"";

  internal static void HideTip()
  {
    if (_tip != null && !_tip.WasCollected && _tip.gameObject.activeSelf)
    {
      _tip.gameObject.SetActive(false);
    }
  }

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

  /// <summary>A slider of the photo studio's picked light (at the middle while none is picked).</summary>
  static void LampTuner(RectTransform parent, string name, Action<Studio.PhotoStudio.Lamp, float> set, Func<Studio.PhotoStudio.Lamp, float> position,
    Func<Studio.PhotoStudio.Lamp, string> text)
  {
    var row = Row(parent, 20);
    var label = Label(row, name, 12, Muted, TextAlignmentOptions.MidlineLeft);
    Width(label.gameObject, 76);
    var slider = Slide(row, f =>
    {
      if (_settingTuners || Studio.PhotoStudio.Picked is not { } l)
      {
        return;
      }
      set(l, f);
      Studio.PhotoStudio.Adjusted();
    });
    var value = Label(row, "", 12, Muted, TextAlignmentOptions.MidlineRight);
    Width(value.gameObject, 44);
    Tuners.Add((slider, value, () => Studio.PhotoStudio.Picked is { } l ? position(l) : 0.5f, () => Studio.PhotoStudio.Picked is { } l ? text(l) : ""));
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
}
