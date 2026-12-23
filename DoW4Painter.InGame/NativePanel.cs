using System.Text.Json;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// The DoW4Painter.com panel drawn by the game itself (Unity UI on its own canvas, in the game's font), so it works in
/// exclusive fullscreen. Browse: the site's schemes for an army, search, sort and pages; clicking one puts its code in
/// the Redeem box. Share: the scheme the Painter shows, with its code, screenshots and the player's Steam login.
/// Same place and size as the browser panel (Panel settings). Everything here runs on Unity's thread; site calls run
/// on the thread pool and hand their results back through Driver.RunOnMain.
/// </summary>
internal static class NativePanel
{
  static readonly string[] Sorts = { "new", "top", "copied" };
  static readonly string[] SortNames = { "Newest", "Most upvoted", "Most copied" };
  const int MaxShots = 6;


  static GameObject? _root;
  static Canvas? _canvas;
  static bool _visible;

  internal static bool Visible => _visible && _root != null && !_root.WasCollected;

  internal static void Toggle()
  {
    if (Visible)
    {
      Hide();
    }
    else
    {
      Show();
    }
  }

  internal static void Show()
  {
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    _root!.SetActive(true);
    // One anonymous count per opening for the site's daily totals (site 0.50.7; no device token).
    if (!_visible)
    {
      SiteApi.Opened();
    }
    _visible = true;
    Place();
    // Opens on the army the Painter shows; again after the player switched armies.
    var army = ArmyNow();
    if ((_page == null && !_loading) || army != _armyOpened)
    {
      _armyOpened = army;
      _faction = army;
      Load(1);
    }
    if (!_checkedLogin)
    {
      _checkedLogin = true;
      CheckLogin();
    }
  }

  internal static void Hide()
  {
    ClosePicker();
    _visible = false;
    if (_root != null && !_root.WasCollected)
    {
      _root.SetActive(false);
    }
  }

  /// <summary>After Create Scheme Code: the Share view with the new code.</summary>
  internal static void ShowShare()
  {
    Show();
    Tab(false);
  }

  // --- Building ---

  static RectTransform? _panel;
  static GameObject? _browse;
  static GameObject? _share;
  static (Image bar, TextMeshProUGUI label) _browseTab;
  static (Image bar, TextMeshProUGUI label) _shareTab;
  static GameObject? _runTab;
  static TextMeshProUGUI? _loginLabel;
  static TextMeshProUGUI? _status;

  static void Build()
  {
    Font = GameFont();
    _root = new GameObject("DoW4Painter_NativePanel");
    Object.DontDestroyOnLoad(_root);
    _canvas = Add<Canvas>(_root);
    _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    _canvas.sortingOrder = 5000;
    var scaler = Add<CanvasScaler>(_root);
    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    scaler.referenceResolution = new Vector2(1920, 1080);
    scaler.matchWidthOrHeight = 1f;
    Add<GraphicRaycaster>(_root);

    _panel = Node("Panel", _root.transform);
    Add<Image>(_panel.gameObject).color = PanelColor;
    Frame(_panel.gameObject, FrameColor);
    var v = Add<VerticalLayoutGroup>(_panel.gameObject);
    v.padding = new RectOffset(14, 14, 10, 10);
    v.spacing = 8;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;

    // Header: the site's name, the Steam login, the browser panel, close.
    var head = Row(_panel, 30);
    var title = Label(head, Plugin.Cfg.TabLabel.Value, 20, Gold);
    title.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
    Flex(title.gameObject, true);
    _loginLabel = Btn(head, "Log in with Steam", LoginClicked, 230, Look.Link).label;
    _loginLabel.alignment = TextAlignmentOptions.MidlineRight;
    Btn(head, "Website", () =>
    {
      Hide();
      BrowserPanel.Show(Plugin.Cfg.HomeUrl);
    }, 90, Look.Link);
    Btn(head, "X", Hide, 30, Look.Link);
    // The header drags the panel (PanelPlaces); its own place, so the browser panel and the screenshot area stay put.
    PanelPlaces.Grip(head, _panel, PanelPlaces.Site, Place);

    // Tabs, as the Painter's own: capitals, the active one gold and underlined.
    var tabs = Row(_panel, 30);
    _browseTab = TabBtn(tabs, "Browse", () => Tab(true));
    _shareTab = TabBtn(tabs, "Share", () => Tab(false));
    _runTab = TabBtn(tabs, "Screenshot run", () =>
    {
      Hide();
      BrowserPanel.Show(Plugin.Cfg.Base + "/screenshot-run/?ingame=1");
    }).bar.transform.parent.gameObject;
    _runTab.SetActive(Plugin.Cfg.RunTab.Value);
    Spacer(tabs);
    Line(_panel);

    _browse = BuildBrowse(_panel);
    _share = BuildShare(_panel);
    Line(_panel);
    _status = Label(_panel, "", 15, Muted);
    Height(_status.gameObject, 20);
    Tab(true);
    _root.SetActive(false);
    Plugin.Logger.LogInfo("Native panel built" + (Font == null ? " (no game font found)" : " in " + Font.name));
  }

  static void Place()
  {
    if (_panel == null)
    {
      return;
    }
    var c = Plugin.Cfg;
    var left = c.OnRight ? 1f - c.PanelLeft.Value - c.PanelWidth.Value : c.PanelLeft.Value;
    _panel.anchorMin = new Vector2(left, 1f - c.PanelTop.Value - c.PanelHeight.Value);
    _panel.anchorMax = new Vector2(left + c.PanelWidth.Value, 1f - c.PanelTop.Value);
    _panel.offsetMin = Vector2.zero;
    _panel.offsetMax = Vector2.zero;
    PanelPlaces.Apply(_panel, PanelPlaces.Site);
  }

  static void Tab(bool browse)
  {
    _browse?.SetActive(browse);
    _share?.SetActive(!browse);
    SetTab(_browseTab, browse);
    SetTab(_shareTab, !browse);
    if (!browse)
    {
      FillShare();
    }
  }

  static void SetTab((Image bar, TextMeshProUGUI label) tab, bool on)
  {
    if (tab.bar == null)
    {
      return;
    }
    tab.bar.color = on ? Gold : Clear;
    tab.label.color = on ? Gold : Muted;
  }

  static void Status(string text, bool bad = false)
  {
    if (_status != null && !_status.WasCollected)
    {
      _status.text = text;
      _status.color = bad ? Bad : Muted;
    }
  }

  // --- Browse ---

  static TMP_InputField? _search;
  static TextMeshProUGUI? _armyLabel;
  static TextMeshProUGUI? _sortLabel;
  static TextMeshProUGUI? _pageLabel;
  static RectTransform? _viewport;
  static RectTransform? _content;
  static GridLayoutGroup? _grid;
  static ScrollRect? _scroll;
  static string _faction = "";
  static string? _armyOpened;
  static int _sort;
  static string _query = "";
  static float _searchAt;
  static bool _loading;
  static int _request;
  static SiteApi.SchemePage? _page;
  static readonly List<Texture2D> Textures = new();

  static GameObject BuildBrowse(RectTransform parent)
  {
    var box = Column(parent, "Browse");
    Flex(box.gameObject);
    var filters = Row(box, 32);
    _armyLabel = Btn(filters, "All armies", PickArmy, 190, Look.Normal).label;
    _sortLabel = Btn(filters, SortNames[0], NextSort, 150, Look.Normal).label;
    _search = Field(filters, "Search names, chapters, colours...", 60);
    var more = Row(box, 28);
    for (var i = 0; i < FilterNames.Length; i++)
    {
      var which = i;
      var label = Btn(more, FilterNames[i] + ": any", () => PickFilter(which), -1, Look.Normal).label;
      label.fontSize = 13;
      _filterLabels[i] = label;
    }
    var hint = Label(box, "Click a scheme to put its code in the Redeem box. The arrow upvotes it.", 13, Muted);
    Height(hint.gameObject, 16);

    var scroll = Node("Scroll", box);
    Flex(scroll.gameObject);
    Add<Image>(scroll.gameObject).color = new Color(0, 0, 0, 0.25f);
    _scroll = Add<ScrollRect>(scroll.gameObject);
    _scroll.horizontal = false;
    _scroll.vertical = true;
    _scroll.movementType = ScrollRect.MovementType.Clamped;
    _scroll.scrollSensitivity = 40;
    _viewport = Node("Viewport", scroll);
    Stretch(_viewport, 0);
    Add<RectMask2D>(_viewport.gameObject);
    _content = Node("Content", _viewport);
    _content.anchorMin = new Vector2(0, 1);
    _content.anchorMax = new Vector2(1, 1);
    _content.pivot = new Vector2(0.5f, 1);
    _content.sizeDelta = Vector2.zero;
    _grid = Add<GridLayoutGroup>(_content.gameObject);
    _grid.spacing = new Vector2(10, 10);
    _grid.padding = new RectOffset(8, 8, 8, 8);
    _grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
    _grid.constraintCount = 2;
    _grid.cellSize = new Vector2(300, 230);
    Add<ContentSizeFitter>(_content.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    // A scrollbar to drag, on the right.
    var bar = Node("Scrollbar", scroll);
    bar.anchorMin = new Vector2(1, 0);
    bar.anchorMax = new Vector2(1, 1);
    bar.pivot = new Vector2(1, 0.5f);
    bar.sizeDelta = new Vector2(12, 0);
    bar.anchoredPosition = Vector2.zero;
    Add<Image>(bar.gameObject).color = new Color(0.1f, 0.1f, 0.11f, 1f);
    var slide = Node("Sliding Area", bar);
    Stretch(slide, 0);
    var handle = Node("Handle", slide);
    handle.offsetMin = Vector2.zero;
    handle.offsetMax = Vector2.zero;
    var grip = Add<Image>(handle.gameObject);
    grip.color = FrameColor;
    var sb = Add<Scrollbar>(bar.gameObject);
    sb.handleRect = handle;
    sb.targetGraphic = grip;
    sb.direction = Scrollbar.Direction.BottomToTop;
    _scroll.viewport = _viewport;
    _scroll.content = _content;
    _scroll.verticalScrollbar = sb;
    _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
    _scroll.verticalScrollbarSpacing = 4;

    var pager = Row(box, 30);
    Btn(pager, "< Prev", () => Load((_page?.Page ?? 1) - 1), 100, Look.Normal);
    _pageLabel = Label(pager, "", 15, Muted, TextAlignmentOptions.Center);
    Flex(_pageLabel.gameObject, true);
    Btn(pager, "Next >", () => Load((_page?.Page ?? 1) + 1), 100, Look.Normal);
    return box.gameObject;
  }

  /// <summary>The army of the scheme the Painter shows (the game's name; the site understands it).</summary>
  static string ArmyNow()
  {
    var army = SharingHooks.Shown().Army;
    return army is "" or "None" ? "" : army;
  }

  static readonly string[] FilterNames = { "Colour", "Style", "Lore", "Mode" };
  static readonly TextMeshProUGUI?[] _filterLabels = new TextMeshProUGUI?[4];
  static SiteApi.Picks _picks = new();
  static SiteApi.Filters? _filters;

  static void PickArmy()
  {
    var opts = new List<SiteApi.Option> { new("", "All armies") };
    opts.AddRange((_page?.Factions ?? new List<SiteApi.Army>()).Select(a => new SiteApi.Option(a.Slug, $"{a.Name} ({a.Count})")));
    Picker("Army", opts, _faction, slug =>
    {
      _faction = slug;
      Load(1);
    });
  }

  static void PickFilter(int which)
  {
    var f = _filters;
    if (f == null)
    {
      return;
    }
    var (list, current) = which switch
    {
      0 => (f.Colors, _picks.Color),
      1 => (f.Styles, _picks.Style),
      2 => (f.Origins, _picks.Origin),
      _ => (f.Modes, _picks.Mode),
    };
    var opts = new List<SiteApi.Option> { new("", "Any") };
    opts.AddRange(list ?? new List<SiteApi.Option>());
    Picker(FilterNames[which], opts, current, slug =>
    {
      _picks = which switch
      {
        0 => _picks with { Color = slug },
        1 => _picks with { Style = slug },
        2 => _picks with { Origin = slug },
        _ => _picks with { Mode = slug },
      };
      Load(1);
    });
  }

  /// <summary>The filter buttons show what is picked ("Colour: Red").</summary>
  static void FilterLabels()
  {
    var f = _filters;
    string Name(List<SiteApi.Option>? list, string slug) => slug == "" ? "any" : list?.Find(o => o.Slug == slug)?.Name ?? slug;
    var names = new[] { Name(f?.Colors, _picks.Color), Name(f?.Styles, _picks.Style), Name(f?.Origins, _picks.Origin), Name(f?.Modes, _picks.Mode) };
    for (var i = 0; i < _filterLabels.Length; i++)
    {
      if (_filterLabels[i] is { } l && !l.WasCollected)
      {
        l.text = FilterNames[i] + ": " + names[i];
        l.color = names[i] == "any" ? TextColor : Gold;
      }
    }
  }

  static GameObject? _picker;

  /// <summary>A list of choices over the panel; picking one closes it.</summary>
  static void Picker(string title, List<SiteApi.Option> options, string current, Action<string> chose)
  {
    ClosePicker();
    if (_panel == null)
    {
      return;
    }
    var p = Node("Picker", _panel);
    Add<LayoutElement>(p.gameObject).ignoreLayout = true;
    p.anchorMin = Vector2.zero;
    p.anchorMax = Vector2.one;
    p.offsetMin = new Vector2(14, 40);
    p.offsetMax = new Vector2(-14, -120);
    Add<Image>(p.gameObject).color = new Color(0.03f, 0.03f, 0.035f, 0.98f);
    Frame(p.gameObject, FrameColor);
    var v = Add<VerticalLayoutGroup>(p.gameObject);
    v.padding = new RectOffset(12, 12, 10, 10);
    v.spacing = 10;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;
    var head = Row(p, 30);
    var t = Label(head, title, 18, Gold);
    t.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
    Flex(t.gameObject, true);
    Btn(head, "X", ClosePicker, 30, Look.Link);
    var grid = Node("Choices", p);
    Flex(grid.gameObject);
    var g = Add<GridLayoutGroup>(grid.gameObject);
    g.cellSize = new Vector2(180, 30);
    g.spacing = new Vector2(8, 8);
    foreach (var o in options)
    {
      var slug = o.Slug;
      var (img, label) = Btn(grid, o.Name, () =>
      {
        ClosePicker();
        chose(slug);
      }, -1, Look.Normal);
      label.fontSize = 14;
      if (slug == current)
      {
        img.color = Gold;
        label.color = Dark;
      }
      if (o.Hex is { Length: 7 } hex && ColorUtility.TryParseHtmlString(hex, out var col))
      {
        var sw = Node("Swatch", img.transform);
        sw.anchorMin = new Vector2(0, 0.5f);
        sw.anchorMax = new Vector2(0, 0.5f);
        sw.pivot = new Vector2(0, 0.5f);
        sw.sizeDelta = new Vector2(16, 16);
        sw.anchoredPosition = new Vector2(8, 0);
        var si = Add<Image>(sw.gameObject);
        si.color = col;
        si.raycastTarget = false;
        label.rectTransform.offsetMin = new Vector2(30, 0);
        label.alignment = TextAlignmentOptions.MidlineLeft;
      }
    }
    p.SetAsLastSibling();
    _picker = p.gameObject;
  }

  static void ClosePicker()
  {
    if (_picker != null)
    {
      Object.Destroy(_picker);
      _picker = null;
    }
  }

  static void NextSort()
  {
    _sort = (_sort + 1) % Sorts.Length;
    Load(1);
  }

  static void Load(int page)
  {
    if (_page != null && (page < 1 || page > Math.Max(1, _page.Pages)))
    {
      return;
    }
    var id = ++_request;
    _loading = true;
    _query = _search?.text ?? "";
    Status("Loading...");
    string faction = _faction, query = _query, sort = Sorts[_sort];
    var picks = _picks;
    Task.Run(async () =>
    {
      try
      {
        var result = await SiteApi.Schemes(faction, query, page, sort, picks);
        Driver.RunOnMain(() =>
        {
          if (id == _request)
          {
            Fill(result);
          }
        });
      }
      catch (Exception e)
      {
        Driver.RunOnMain(() =>
        {
          if (id == _request)
          {
            _loading = false;
            Status("Couldn't load schemes: " + e.Message, true);
          }
        });
      }
    });
  }

  static void Fill(SiteApi.SchemePage page)
  {
    _loading = false;
    _page = page;
    _faction = page.Faction;
    _filters = page.Filters ?? _filters;
    FilterLabels();
    if (_armyLabel != null)
    {
      _armyLabel.text = page.Factions.Find(a => a.Slug == page.Faction)?.Name ?? "All armies";
    }
    if (_sortLabel != null)
    {
      _sortLabel.text = SortNames[_sort];
    }
    if (_pageLabel != null)
    {
      _pageLabel.text = page.Total == 0 ? "No schemes" : $"Page {page.Page} of {Math.Max(1, page.Pages)}  ·  {page.Total} schemes";
    }
    Status(page.Total == 0 && _query != "" ? "Nothing found. Try fewer words." : "");
    if (_content == null)
    {
      return;
    }
    for (var i = _content.childCount - 1; i >= 0; i--)
    {
      Object.Destroy(_content.GetChild(i).gameObject);
    }
    foreach (var t in Textures)
    {
      Object.Destroy(t);
    }
    Textures.Clear();
    SizeGrid();
    foreach (var s in page.Items)
    {
      Card(s);
    }
    if (_scroll != null)
    {
      _scroll.verticalNormalizedPosition = 1;
    }
  }

  /// <summary>Two cards per row, as wide as the panel allows; the picture keeps 16:9.</summary>
  static void SizeGrid()
  {
    if (_grid == null || _viewport == null)
    {
      return;
    }
    var w = Math.Max(160f, (_viewport.rect.width - 16 - _grid.spacing.x) / 2f);
    var size = new Vector2(w, (w - 8) * 9f / 16f + 70);
    if ((_grid.cellSize - size).sqrMagnitude > 1f)
    {
      _grid.cellSize = size;
    }
  }

  static readonly SemaphoreSlim Downloads = new(4);

  static void Card(SiteApi.Scheme s)
  {
    var card = Node("Scheme_" + s.Id, _content!);
    var bg = Add<Image>(card.gameObject);
    bg.color = CardColor;
    Frame(card.gameObject, LineColor);
    var b = Add<Button>(card.gameObject);
    b.targetGraphic = bg;
    Hover(b);
    b.onClick.AddListener((UnityEngine.Events.UnityAction)new Action(() => Apply(s)));

    var pic = Node("Picture", card);
    pic.anchorMin = Vector2.zero;
    pic.anchorMax = Vector2.one;
    pic.offsetMin = new Vector2(4, 66);
    pic.offsetMax = new Vector2(-4, -4);
    var raw = Add<RawImage>(pic.gameObject);
    raw.color = new Color(0.03f, 0.03f, 0.03f, 1f);
    raw.raycastTarget = false;

    var name = Label(card, s.Title, 16, TextColor);
    name.fontStyle = FontStyles.Bold;
    Bottom(name.rectTransform, 42, 20);
    var by = Label(card, (s.IsCreator ? "by " : "made by ") + s.Creator + (s.Lore != "" ? "  ·  " + s.Lore : ""), 13, Muted);
    Bottom(by.rectTransform, 23, 17);
    var meta = Label(card, s.Dead ? "Code no longer works" : $"{s.Code}    {s.Copies} copies", 13, s.Dead ? Bad : Gold);
    Bottom(meta.rectTransform, 5, 17);
    meta.rectTransform.offsetMax = new Vector2(-76, 22);
    VoteBox(card, s);

    if (s.Thumb == "")
    {
      return;
    }
    Task.Run(async () =>
    {
      await Downloads.WaitAsync();
      try
      {
        var bytes = await SiteApi.Bytes(s.Thumb);
        Driver.RunOnMain(() => Picture(raw, bytes));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Picture for {s.Title}: {e.Message}");
      }
      finally
      {
        Downloads.Release();
      }
    });
  }

  /// <summary>The upvote button on a card: an arrow (a square turned 45 degrees, its lower half cut off) and the count.</summary>
  static void VoteBox(RectTransform card, SiteApi.Scheme s)
  {
    var r = Node("Vote", card);
    r.anchorMin = new Vector2(1, 0);
    r.anchorMax = new Vector2(1, 0);
    r.pivot = new Vector2(1, 0);
    r.sizeDelta = new Vector2(62, 22);
    r.anchoredPosition = new Vector2(-6, 4);
    var bg = Add<Image>(r.gameObject);
    bg.color = ButtonColor;
    Frame(r.gameObject, LineColor);
    var b = Add<Button>(r.gameObject);
    b.targetGraphic = bg;
    Hover(b);
    var clip = Node("Arrow", r);
    clip.anchorMin = new Vector2(0, 0.5f);
    clip.anchorMax = new Vector2(0, 0.5f);
    clip.pivot = new Vector2(0, 0.5f);
    clip.sizeDelta = new Vector2(14, 8);
    clip.anchoredPosition = new Vector2(8, 1);
    Add<RectMask2D>(clip.gameObject);
    var sq = Node("Square", clip);
    sq.anchorMin = new Vector2(0.5f, 0);
    sq.anchorMax = new Vector2(0.5f, 0);
    sq.pivot = new Vector2(0.5f, 0.5f);
    sq.sizeDelta = new Vector2(10, 10);
    sq.anchoredPosition = Vector2.zero;
    sq.localRotation = Quaternion.Euler(0, 0, 45);
    var arrow = Add<Image>(sq.gameObject);
    arrow.color = s.Voted ? Gold : Muted;
    arrow.raycastTarget = false;
    var n = Label(r, s.Votes.ToString(), 14, s.Voted ? Gold : TextColor, TextAlignmentOptions.MidlineRight);
    n.rectTransform.anchorMin = Vector2.zero;
    n.rectTransform.anchorMax = Vector2.one;
    n.rectTransform.offsetMin = new Vector2(24, 0);
    n.rectTransform.offsetMax = new Vector2(-8, 0);
    b.onClick.AddListener((UnityEngine.Events.UnityAction)new Action(() => Vote(s, arrow, n)));
  }

  static void Vote(SiteApi.Scheme s, Image arrow, TextMeshProUGUI n)
  {
    if (!SiteApi.HasToken)
    {
      Status("Log in with Steam (top right) to upvote.", true);
      return;
    }
    Task.Run(async () =>
    {
      try
      {
        var (ok, votes, voted, message) = await SiteApi.Vote(s.Id);
        Driver.RunOnMain(() =>
        {
          if (!ok)
          {
            Status(message, true);
            return;
          }
          if (arrow != null && !arrow.WasCollected)
          {
            arrow.color = voted ? Gold : Muted;
          }
          if (n != null && !n.WasCollected)
          {
            n.text = votes.ToString();
            n.color = voted ? Gold : TextColor;
          }
          Status(voted ? $"Upvoted {s.Title}." : $"Took the upvote on {s.Title} back.");
        });
      }
      catch (Exception e)
      {
        Driver.RunOnMain(() => Status("Upvote failed: " + e.Message, true));
      }
    });
  }

  /// <summary>Shows a downloaded picture, cropped to fill its frame.</summary>
  static void Picture(RawImage raw, byte[] bytes)
  {
    if (raw == null || raw.WasCollected)
    {
      return;
    }
    var tex = new Texture2D(2, 2);
    if (!ImageConversion.LoadImage(tex, bytes))
    {
      Object.Destroy(tex);
      return;
    }
    Textures.Add(tex);
    raw.texture = tex;
    raw.color = Color.white;
    Cover(raw, tex);
  }

  static void Cover(RawImage raw, Texture2D tex)
  {
    var r = raw.rectTransform.rect;
    float frame = r.height > 0 ? r.width / r.height : 16f / 9f, pic = (float)tex.width / tex.height;
    raw.uvRect = pic > frame
      ? new Rect((1 - frame / pic) / 2, 0, frame / pic, 1)
      : new Rect(0, (1 - pic / frame) / 2, 1, pic / frame);
  }

  static void Apply(SiteApi.Scheme s)
  {
    if (SharingHooks.Live == null)
    {
      Status("Open Share Scheme in the Painter first, then click the scheme again.", true);
      return;
    }
    if (PopUps.Open || PopUps.Busy)
    {
      Status(PopUps.Open ? "Close the game's pop-up first, then click the scheme again." : "The Painter is still loading. Click the scheme again in a moment.", true);
      return;
    }
    Status($"Getting the code for {s.Title}...");
    Task.Run(async () =>
    {
      var code = await SiteApi.Copied(s.Id) ?? s.Code;
      Driver.RunOnMain(() =>
      {
        if (!SharingHooks.ApplyCode(code))
        {
          Status("The Painter is busy (a pop-up or loading). Click the scheme again in a moment.", true);
          return;
        }
        Status(Plugin.Cfg.AutoRedeem.Value ? $"Redeeming {code} ({s.Title})" : $"{code} ({s.Title}) is in the Redeem box: press Redeem.");
      });
    });
  }

  // --- Share ---

  static TMP_InputField? _name;
  static TMP_InputField? _notes;
  static TMP_InputField? _canon;
  static TextMeshProUGUI? _codeLabel;
  static TextMeshProUGUI? _armyShare;
  static (Image img, TextMeshProUGUI label) _custom;
  static (Image img, TextMeshProUGUI label) _canonBtn;
  static Image? _agreeFill;
  static TextMeshProUGUI? _shotsCaption;
  static TextMeshProUGUI? _shareLabel;
  static RectTransform? _strip;
  static GameObject? _canonRow;
  static bool _canonOrigin;
  static bool _agree;
  static readonly List<(byte[] Png, Texture2D Tex)> Shots = new();
  static string _code = "";
  static bool _sending;

  static GameObject BuildShare(RectTransform parent)
  {
    var box = Column(parent, "Share");
    Flex(box.gameObject);

    var codeRow = Row(box, 26);
    _codeLabel = Label(codeRow, "", 17, Gold);
    _codeLabel.fontStyle = FontStyles.Bold;
    Flex(_codeLabel.gameObject, true);
    _armyShare = Label(codeRow, "", 16, TextColor, TextAlignmentOptions.MidlineRight);
    Width(_armyShare.gameObject, 220);

    Caption(box, "Name");
    _name = Field(box, "Name of the scheme", 80);
    Caption(box, "Canon or custom");
    var originRow = Row(box, 32);
    _custom = Btn(originRow, "Custom / Homebrew", () => Origin(false), -1, Look.Normal);
    _canonBtn = Btn(originRow, "Canon (from the lore)", () => Origin(true), -1, Look.Normal);
    _canonRow = Row(box, 32).gameObject;
    _canon = Field(_canonRow.transform.Cast<RectTransform>(), "Which chapter, clan, dynasty or forge world?", 40);
    _canonRow.SetActive(false);
    Origin(false);
    Caption(box, "Notes (optional, no links)");
    _notes = Field(box, "How you painted it, what it's based on...", 1000);

    _shotsCaption = Caption(box, "");
    var shotRow = Row(box, 32);
    Btn(shotRow, "Take screenshot", TakeShot, 180, Look.Normal);
    _agreeFill = Check(shotRow, "The screenshots are OK to share", ToggleAgree);
    _strip = Column(box, "Shots");
    ShowShots();

    Spacer(box, true);
    var send = Row(box, 40);
    _shareLabel = Btn(send, "Share on DoW4Painter.com", ShareClicked, -1, Look.Primary).label;
    return box.gameObject;
  }

  /// <summary>
  /// The "Made with mods" tags of the scheme on show, for the site's share form (dow4painter.com 0.58.0 pre-ticks them):
  /// this mod's decal changes and freehand paint, Imperial Red Beams switched on, a God Machines Titan on show, an Astra
  /// Militarum army. Comma separated; empty when none.
  /// </summary>
  internal static string ModTags(string army)
  {
    var tags = new List<string>();
    try
    {
      var id = SharingHooks.Painter?.SelectedPreset?.SchemeData?.Identifier ?? "";
      if (id != "")
      {
        if (Studio.DecalStore.Export(id) != null)
        {
          tags.Add("custom-decals");
        }
        var paint = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter.Freehand", "paint", id);
        if (Directory.Exists(paint) && Directory.EnumerateFiles(paint, "*", SearchOption.AllDirectories).Any())
        {
          tags.Add("freehand-paint");
        }
        if (SchemeExtras.Export(id) is { } json
          && JsonSerializer.Deserialize<Dictionary<string, string>>(json) is { } mods
          && mods.Any(m => m.Key.Contains("redbeam", StringComparison.OrdinalIgnoreCase)
            && !new[] { "", "0", "off", "false" }.Contains((m.Value ?? "").Trim().ToLowerInvariant())))
        {
          tags.Add("beam-colours");
        }
        if (SchemeExtras.MarkVII(id) != null)
        {
          tags.Add("mark-vii-helmets");
        }
      }
      // God Machines' unit on show: warlord-titan, reaver-titan, warhound-titan, ork-stompa, ... (Titans.Tag; the site
      // ignores tags it doesn't know yet). "gm_warlord": God Machines 0.1.0's type.
      var shown = Studio.Scene?._archetype?.Identifier ?? "";
      if (Studio.Titans.Tag(shown) is { } titan)
      {
        tags.Add(titan);
      }
      else if (shown.Contains("warlord", StringComparison.OrdinalIgnoreCase))
      {
        tags.Add("warlord-titan");
      }
      if (army.Contains("guard", StringComparison.OrdinalIgnoreCase) || army.Contains("militarum", StringComparison.OrdinalIgnoreCase))
      {
        tags.Add("imperial-guard");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Share: mod tags: " + e.Message);
    }
    return string.Join(",", tags);
  }

  /// <summary>The Share view's facts from the game: the code just created, the scheme's name and army.</summary>
  static void FillShare()
  {
    _code = (SharingHooks.Live?.GeneratedCode ?? "").Trim();
    var (name, army, _) = SharingHooks.Shown();
    if (_codeLabel != null)
    {
      _codeLabel.text = _code.Length >= 4 ? "Code " + _code : "No code yet: click Create Scheme Code";
      _codeLabel.color = _code.Length >= 4 ? Gold : Bad;
    }
    if (_armyShare != null)
    {
      _armyShare.text = ArmyName(army);
    }
    if (_name != null && string.IsNullOrWhiteSpace(_name.text) && name != "")
    {
      _name.text = name;
    }
    if (_shareLabel != null)
    {
      _shareLabel.text = SiteApi.HasToken ? "Share on DoW4Painter.com" : "Log in with Steam to share";
    }
  }

  /// <summary>The site's name for the game's army ("SpaceMarine" is Space Marines), as the site maps it.</summary>
  static string ArmyName(string game)
  {
    var k = new string(game.ToLowerInvariant().Where(char.IsLetter).ToArray());
    var slug = k.Contains("marine") || k.Contains("astartes") ? "space-marines" : k.Contains("ork") ? "orks" : k.Contains("necron") ? "necrons" : k.Contains("mech") ? "adeptus-mechanicus" : "";
    return _page?.Factions.Find(a => a.Slug == slug)?.Name ?? game;
  }

  /// <summary>Custom / Homebrew or Canon: two choices, the picked one gold.</summary>
  static void Origin(bool canon)
  {
    _canonOrigin = canon;
    Pick(_custom, !canon);
    Pick(_canonBtn, canon);
    _canonRow?.SetActive(canon);
  }

  static void Pick((Image img, TextMeshProUGUI label) b, bool on)
  {
    if (b.img == null)
    {
      return;
    }
    b.img.color = on ? Gold : ButtonColor;
    b.label.color = on ? Dark : TextColor;
  }

  static void ToggleAgree()
  {
    _agree = !_agree;
    if (_agreeFill != null)
    {
      _agreeFill.color = _agree ? Gold : Clear;
    }
  }

  static void TakeShot()
  {
    if (Shots.Count >= MaxShots)
    {
      Status($"Up to {MaxShots} screenshots. Click one to remove it.", true);
      return;
    }
    Status("Taking the screenshot...");
    NativeShot.Take(_canvas, (png, tex) =>
    {
      if (png == null || tex == null)
      {
        Status("The screenshot didn't work. Check the BepInEx log.", true);
        return;
      }
      Shots.Add((png, tex));
      ShowShots();
      Status($"Screenshot {Shots.Count} taken ({tex.width}x{tex.height}). Show other units or variants and take more.");
    });
  }

  /// <summary>The screenshots taken so far, small, three to a row in the panel's width, each in its own proportions;
  /// clicking one removes it. (A row of fixed 160 px cells pushed the whole Share view wider than the panel, and the
  /// pictures were squeezed to 16:9; Andreas, Dec 10: "screenshots seem to stretch and not align in rows".)</summary>
  static void ShowShots()
  {
    if (_shotsCaption != null)
    {
      _shotsCaption.text = Shots.Count == 0
        ? $"Screenshots (up to {MaxShots}): show the units or variants you like"
        : $"Screenshots: {Shots.Count} of {MaxShots}. Click one to remove it.";
    }
    if (_strip == null)
    {
      return;
    }
    for (var i = _strip.childCount - 1; i >= 0; i--)
    {
      Object.Destroy(_strip.GetChild(i).gameObject);
    }
    const int perRow = 3;
    RectTransform? row = null;
    for (var i = 0; i < (Shots.Count + perRow - 1) / perRow * perRow; i++)
    {
      if (i % perRow == 0)
      {
        row = Row(_strip, 140);
      }
      // Cells share the row's width (no minimum, so the row never outgrows the panel); empty ones keep the columns.
      var cell = Node("Shot", row!);
      var l = Layout(cell.gameObject);
      l.minWidth = 0;
      l.preferredWidth = 0;
      l.flexibleWidth = 1;
      if (i >= Shots.Count)
      {
        continue;
      }
      var at = i;
      var tex = Shots[i].Tex;
      var pic = Node("Picture", cell);
      Stretch(pic, 0);
      var fit = Add<AspectRatioFitter>(pic.gameObject);
      fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
      fit.aspectRatio = tex.height > 0 ? (float)tex.width / tex.height : 16f / 9f;
      var raw = Add<RawImage>(pic.gameObject);
      raw.texture = tex;
      var b = Add<Button>(pic.gameObject);
      b.targetGraphic = raw;
      Hover(b);
      b.onClick.AddListener((UnityEngine.Events.UnityAction)new Action(() => RemoveShot(at)));
      Frame(pic.gameObject, LineColor);
    }
  }

  static void RemoveShot(int at)
  {
    if (at < 0 || at >= Shots.Count)
    {
      return;
    }
    Object.Destroy(Shots[at].Tex);
    Shots.RemoveAt(at);
    ShowShots();
    Status("Screenshot removed.");
  }

  static void ShareClicked()
  {
    if (_sending)
    {
      return;
    }
    if (!SiteApi.HasToken)
    {
      LoginClicked();
      return;
    }
    FillShare();
    var (_, army, paints) = SharingHooks.Shown();
    if (_code.Length < 4)
    {
      Status("Click Create Scheme Code in the Painter first.", true);
      return;
    }
    if (Shots.Count == 0)
    {
      Status("Take at least one screenshot first.", true);
      return;
    }
    if (!_agree)
    {
      Status("Tick \"The screenshots are OK to share\" first.", true);
      return;
    }
    var fields = new Dictionary<string, string>
    {
      ["title"] = (_name?.text ?? "").Trim(),
      ["code"] = _code,
      ["faction"] = army,
      ["origin"] = _canonOrigin ? "canon" : "custom",
      ["canon"] = _canonOrigin ? (_canon?.text ?? "").Trim() : "",
      ["description"] = (_notes?.text ?? "").Trim(),
      ["paints"] = JsonSerializer.Serialize(paints.Select(p => new { hex = p.Hex, metal = Math.Round(p.Metal, 2) })),
      ["agree"] = "1",
      ["mods"] = ModTags(army),
    };
    var pngs = Shots.Select(s => s.Png).ToList();
    _sending = true;
    Status($"Sharing with {pngs.Count} screenshot{(pngs.Count > 1 ? "s" : "")}...");
    Task.Run(async () =>
    {
      try
      {
        var r = await SiteApi.Share(fields, pngs);
        Driver.RunOnMain(() =>
        {
          _sending = false;
          Status(r.Message, !r.Ok);
          if (r.Ok)
          {
            foreach (var s in Shots)
            {
              Object.Destroy(s.Tex);
            }
            Shots.Clear();
            ShowShots();
            if (_notes != null)
            {
              _notes.text = "";
            }
            Plugin.Logger.LogInfo($"Shared {fields["code"]}: {r.Url ?? "waiting for review"}");
          }
        });
      }
      catch (Exception e)
      {
        Driver.RunOnMain(() =>
        {
          _sending = false;
          Status("Sharing failed: " + e.Message, true);
        });
      }
    });
  }

  // --- Steam login ---

  static bool _checkedLogin;
  static string? _user;
  static CancellationTokenSource? _loginWait;

  static void CheckLogin()
  {
    Task.Run(async () =>
    {
      try
      {
        var me = await SiteApi.Me();
        Driver.RunOnMain(() => LoggedIn(me?.Name, me?.Staff ?? false));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Login check: " + e.Message);
      }
    });
  }

  static void LoggedIn(string? name, bool staff)
  {
    _user = name;
    if (_loginLabel != null)
    {
      _loginLabel.text = name == null ? "Log in with Steam" : name + "  ·  Log out";
    }
    _runTab?.SetActive(staff || Plugin.Cfg.RunTab.Value);
    if (_share != null && _share.activeSelf)
    {
      FillShare();
    }
  }

  static void LoginClicked()
  {
    if (_user != null)
    {
      _user = null;
      Task.Run(async () =>
      {
        await SiteApi.Logout();
        Driver.RunOnMain(() =>
        {
          LoggedIn(null, false);
          Status("Logged out.");
        });
      });
      return;
    }
    _loginWait?.Cancel();
    _loginWait = new CancellationTokenSource();
    var stop = _loginWait.Token;
    Status("Opening the Steam login...");
    Task.Run(async () =>
    {
      try
      {
        var (token, secret, url) = await SiteApi.LoginStart();
        var opened = false;
        var ready = new TaskCompletionSource();
        Driver.RunOnMain(() =>
        {
          opened = SteamOverlay.Open(url, false);
          Status(opened ? "Log in with Steam in the overlay, then close it (Shift+Tab). This panel notices by itself." : "Turn on the Steam overlay (Steam > Settings > In game) to log in.", !opened);
          ready.SetResult();
        });
        await ready.Task;
        if (!opened)
        {
          return;
        }
        var name = await SiteApi.LoginWait(token, secret, stop);
        if (name == null)
        {
          Driver.RunOnMain(() => Status("The login timed out. Try again.", true));
          return;
        }
        Plugin.Logger.LogInfo("Logged in to the site as " + name);
        var me = await SiteApi.Me();
        Driver.RunOnMain(() =>
        {
          LoggedIn(me?.Name ?? name, me?.Staff ?? false);
          Status("Logged in as " + (me?.Name ?? name) + ".");
        });
      }
      catch (OperationCanceledException)
      {
        // A newer login attempt took over.
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Login: " + e.Message);
        Driver.RunOnMain(() => Status("Login failed: " + e.Message, true));
      }
    });
  }

  // --- Every frame / twice a second (Driver) ---

  internal static void EveryFrame()
  {
    if (!Visible || _search == null)
    {
      return;
    }
    // Search as you type, after a short pause.
    var text = _search.text ?? "";
    if (text != _query && _searchAt == 0)
    {
      _searchAt = Time.unscaledTime + 0.6f;
    }
    else if (text == _query)
    {
      _searchAt = 0;
    }
    if (_searchAt > 0 && Time.unscaledTime >= _searchAt)
    {
      _searchAt = 0;
      Load(1);
    }
  }

  internal static void Tick()
  {
    if (!Visible)
    {
      return;
    }
    Place();
    SizeGrid();
    if (_share != null && _share.activeSelf)
    {
      FillShare();
    }
  }
}
