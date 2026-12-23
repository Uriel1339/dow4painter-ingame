using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// A safe copy of one of your schemes (DblArchangel on Discord, Dec 11: "not being able to duplicate a custom scheme and
/// make a 'safe copy' is also kind of bad"). Each tile of your schemes gets a "Copy" box left of the game's checkmark; a click
/// makes a new scheme "&lt;title&gt; (copy)" with everything the original has: the game's scheme (through the same
/// compressed form a scheme code carries, stored as the game stores a redeemed scheme), the mod's decal record, other
/// mods' settings (SchemeExtras) and freehand paint. The original is not touched.
/// </summary>
internal static class SchemeCopy
{
  const string BoxName = "DoW4Painter_Copy";

  /// <summary>Twice a second while the Painter is open: every tile of your schemes has its Copy box.</summary>
  internal static void TilesTick()
  {
    var manager = SharingHooks.Painter?.SchemesManager;
    if (manager == null)
    {
      return;
    }
    Tick();
    Tiles("MenuModule_ScrollGrid_PainterPresets_Custom", manager.CustomCollection);
    Tiles("MenuModule_ScrollGrid_PainterPresets_CustomAdvanced", manager.CustomAdvancedCollection);
    SquadLooks.Watch();
    Studio.BaseArmy.BoxTick();
  }

  static void Tiles(string gridName, ArmyPainterSchemesCollection? collection)
  {
    var grid = GameObject.Find(gridName)?.transform.Find("ContentGrid");
    var schemes = collection?.Schemes;
    if (grid == null || schemes == null)
    {
      return;
    }
    var n = 0;
    for (var i = 0; i < grid.childCount && n < schemes.Count; i++)
    {
      var tile = grid.GetChild(i);
      if (!tile.gameObject.activeSelf)
      {
        continue;
      }
      if (schemes[n++]?.SchemeData is { } data)
      {
        Box(tile);
        LookTile(tile, SquadLooks.IsLookOnly(data.Identifier));
      }
    }
  }

  /// <summary>Look-only schemes (Squad looks' + New look, looks from an army code) stay out of your scheme list (Andreas,
  /// Dec 22: his list filled up with "(Intercessor 4)" copies): the tile is folded away (no size, out of the grid's
  /// layout) and the Squad looks section's Look schemes lists them. The game's list itself is untouched (showing,
  /// editing and saving a look work as for any scheme).</summary>
  static void LookTile(Transform tile, bool hide)
  {
    if (tile.localScale.x > 0.5f != hide)
    {
      return;
    }
    Ui.Layout(tile.gameObject).ignoreLayout = hide;
    tile.localScale = hide ? Vector3.zero : Vector3.one;
    if (tile.parent?.TryCast<RectTransform>() is { } grid)
    {
      LayoutRebuilder.MarkLayoutForRebuild(grid);
    }
  }

  /// <summary>The scheme a tile of your schemes shows right now (null when it shows none).</summary>
  internal static ArmyPainterSchemeData? DataOf(Transform tile)
  {
    var manager = SharingHooks.Painter?.SchemesManager;
    var grid = tile.parent;
    var collection = grid?.parent?.name == "MenuModule_ScrollGrid_PainterPresets_CustomAdvanced" ? manager?.CustomAdvancedCollection : manager?.CustomCollection;
    var schemes = collection?.Schemes;
    if (grid == null || schemes == null)
    {
      return null;
    }
    var n = 0;
    for (var i = 0; i < grid.childCount && n < schemes.Count; i++)
    {
      var t = grid.GetChild(i);
      if (!t.gameObject.activeSelf)
      {
        continue;
      }
      if (t.Pointer == tile.Pointer)
      {
        return schemes[n]?.SchemeData;
      }
      n++;
    }
    return null;
  }

  /// <summary>The tile's Copy box (made once per tile; tiles are reused as the list scrolls, so a click looks the
  /// scheme up again).</summary>
  internal static void Box(Transform tile)
  {
    if (tile.Find(BoxName) != null)
    {
      return;
    }
    var rt = Node(BoxName, tile);
    // Just left of the game's own corner checkmark (the "AI" box sat here until 0.9.3).
    rt.anchorMin = new Vector2(0.6f, 0.86f);
    rt.anchorMax = new Vector2(0.84f, 0.98f);
    rt.offsetMin = rt.offsetMax = Vector2.zero;
    var img = Add<Image>(rt.gameObject);
    img.color = new Color(0.12f, 0.12f, 0.13f, 0.75f);
    Add<Outline>(rt.gameObject).effectDistance = new Vector2(1, -1);
    rt.GetComponent(Il2CppType.Of<Outline>()).Cast<Outline>().effectColor = new Color(0.4f, 0.4f, 0.4f, 0.5f);
    var label = Label(rt, "Copy", 14, new Color(0.75f, 0.75f, 0.75f, 0.85f), TextAlignmentOptions.Center);
    label.fontStyle = FontStyles.Bold;
    label.enableAutoSizing = true;
    label.fontSizeMin = 6;
    label.fontSizeMax = 72;
    var lr = label.rectTransform;
    lr.anchorMin = Vector2.zero;
    lr.anchorMax = Vector2.one;
    lr.offsetMin = lr.offsetMax = Vector2.zero;
    var b = Add<Button>(rt.gameObject);
    b.targetGraphic = img;
    var tileRef = tile;
    b.onClick.AddListener((UnityEngine.Events.UnityAction)(() =>
    {
      if (DataOf(tileRef) is { } data)
      {
        StudioPanel.Say(Copy(data));
      }
    }));
  }

  /// <summary>Copies a scheme of yours; returns what happened, for the player. With a title the copy takes it; done gets
  /// the copy's id once it is stored (Squad looks' + New look).</summary>
  internal static string Copy(ArmyPainterSchemeData source, string? title = null, Action<string>? done = null)
  {
    var vm = SharingHooks.Painter;
    var svc = vm?.ArmyPainterSchemeService;
    var from = source.Identifier;
    if (vm == null || svc == null || string.IsNullOrEmpty(from))
    {
      return "Copy: the Army Painter isn't ready";
    }
    if (vm.InEditMode)
    {
      return "Copy: save or leave the scheme you're editing first";
    }
    if (svc.GetCustomScheme(from) == null)
    {
      return "Copy: only your own saved schemes can be copied";
    }
    try
    {
      var copy = svc.GetDecompressedArmyPainterScheme(svc.GetCompressedSchemeAsBytes(source));
      if (copy == null)
      {
        return "Copy: the game couldn't read the scheme";
      }
      copy.Identifier = NewId();
      copy.Title = title ?? Title(source.Title);
      // Not the original's share code: with it the copy showed the original's code and "Update scheme" (Dec 13 report:
      // "wenn ich den copy benutze, dann übernimmt er den alten code"). Without one, sharing the copy makes a new code.
      var code = copy.ShortId;
      copy.ShortId = "";
      Plugin.Logger.LogInfo($"Scheme copy: {from} -> {copy.Identifier} \"{copy.Title}\" (the original's code {(string.IsNullOrEmpty(code) ? "none" : code)} not copied)");
      // Stored as the game stores a redeemed scheme; Tick finishes once the game lists it.
      svc.StoreSharedScheme(copy);
      _pending = (from, copy, Time.unscaledTime + 10f, done);
      return $"Copying to \"{copy.Title}\"…";
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Scheme copy: " + e);
      return "Copy failed: " + e.Message;
    }
  }

  static (string From, ArmyPainterSchemeData Copy, float Until, Action<string>? Done)? _pending;

  /// <summary>Twice a second while the Painter is open: a stored copy is shown and gets the original's decal record,
  /// mod settings and freehand paint.</summary>
  internal static void Tick()
  {
    SquadLooks.Tick();
    if (_pending is not { } p)
    {
      return;
    }
    var vm = SharingHooks.Painter;
    var to = p.Copy.Identifier;
    if (vm?.ArmyPainterSchemeService?.GetCustomScheme(to) == null)
    {
      if (Time.unscaledTime > p.Until)
      {
        _pending = null;
        Plugin.Logger.LogWarning($"Scheme copy: {to} never showed up in your schemes");
        StudioPanel.Say("Copy failed: the game didn't store it (details in the BepInEx log)");
      }
      return;
    }
    _pending = null;
    try
    {
      // Not a redeem: a redeem code still waiting (a failed one) mustn't lay its site extras on the copy.
      Studio.DecalShare.ForgetRedeem();
      vm!.OnSchemeDownloaded(p.Copy);
      var units = Studio.DecalStore.Copy(p.From, to);
      SchemeExtras.Copy(p.From, to);
      var paint = Studio.DecalShare.Freehand.Export(p.From) is { } zip ? Studio.DecalShare.Freehand.Import(to, zip) : null;
      Plugin.Logger.LogInfo($"Scheme copy: {to} stored ({units} decal unit types, paint {paint ?? "none"})");
      StudioPanel.Say($"Copied to \"{p.Copy.Title}\"" + (units > 0 ? $", decals of {units} unit type{(units == 1 ? "" : "s")}" : "") + (paint != null ? ", freehand paint: " + paint : ""));
      p.Done?.Invoke(to);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Scheme copy: " + e);
      StudioPanel.Say("Copy stored, but showing it failed: " + e.Message);
    }
  }

  /// <summary>"Title (copy)", "Title (copy 2)", ...: the first your schemes don't use yet.</summary>
  static string Title(string? title)
  {
    var stem = System.Text.RegularExpressions.Regex.Replace(title ?? "Scheme", @" \(copy( \d+)?\)$", "");
    var used = new HashSet<string>();
    var list = SharingHooks.Painter?.ArmyPainterSchemeService?._customSchemes;
    for (var i = 0; list != null && i < list.Count; i++)
    {
      if (list[i]?.Title is { } t)
      {
        used.Add(t);
      }
    }
    var name = stem + " (copy)";
    for (var n = 2; used.Contains(name); n++)
    {
      name = $"{stem} (copy {n})";
    }
    return name;
  }

  /// <summary>A scheme id in the game's form: a GUID's base64 without '+', '/' and padding (21-22 characters).</summary>
  static string NewId() => Convert.ToBase64String(Guid.NewGuid().ToByteArray()).Replace("+", "").Replace("/", "").TrimEnd('=');
}
