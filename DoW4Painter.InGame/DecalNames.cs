using System.Reflection;
using System.Text.Json;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.Ingame.Config;
using HarmonyLib;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Decal names (Andreas, Dec 18: "a toggle via MCM and in the bottom of our painter panel ... 'show decal name on hover'
/// so you can tell what the file name represents"): each decal picture's readable name, from dow4painter.com's decal
/// guide (the master list Resources/decal-names.json, made by tools/make_decal_names.py; the site's /dow4/v1/decal-names
/// has the newest names and is read once a game start). With [Painter] DecalNames on, the mouse over a picture in the
/// Painter's decal grid or the Studio's symbol grid shows its name next to the cursor. The Studio uses the names for its
/// symbol labels either way.
/// </summary>
[HarmonyPatch]
internal static class DecalNames
{
  static Dictionary<string, string>? _names;
  static bool _fetched;
  static DecalTextureInteractable? _hovered;

  internal static bool On => Plugin.Cfg.DecalNames.Value;

  internal static string Label => On ? "Decal names: on" : "Decal names: off";

  internal static void Toggle() => Plugin.Cfg.DecalNames.Value = !Plugin.Cfg.DecalNames.Value;

  /// <summary>The name of a picture ("spm_salamanders_emblem_skull01_r" or its decal "pd_..."), or null.</summary>
  internal static string? Name(string? picture)
  {
    if (string.IsNullOrEmpty(picture))
    {
      return null;
    }
    var names = Names();
    var key = picture.StartsWith("pd_", StringComparison.OrdinalIgnoreCase) ? picture.Substring(3) : picture;
    return names.TryGetValue(key, out var name) ? name : null;
  }

  /// <summary>The name for the game's decal id when it differs from its picture's (two definitions, one picture).</summary>
  internal static string? NameOfId(string? id) =>
    !string.IsNullOrEmpty(id) && Names().TryGetValue("id:" + id, out var name) ? name : null;

  /// <summary>A definition's name: by its id first, then its picture, else words from the file name.</summary>
  internal static string? HoveredNameOf(ArmyPainterPickableDecalDefinition? d)
  {
    var pattern = d?.TexturePattern;
    return string.IsNullOrEmpty(pattern) ? null : NameOfId(d!.Identifier) ?? Name(pattern) ?? Studio.Decals.SymbolWords(pattern, true);
  }

  internal static int Count => Names().Count;

  static Dictionary<string, string> Names()
  {
    if (_names != null)
    {
      return _names;
    }
    var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    try
    {
      using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("decal-names.json");
      if (s != null)
      {
        using var doc = JsonDocument.Parse(s);
        foreach (var d in doc.RootElement.GetProperty("decals").EnumerateArray())
        {
          if (d.GetProperty("picture").GetString() is { Length: > 0 } pic && d.GetProperty("name").GetString() is { Length: > 0 } name)
          {
            names[pic] = name;
          }
        }
        // Names by the game's decal id, for definitions that share a picture (keys "id:<identifier>").
        if (doc.RootElement.TryGetProperty("ids", out var ids))
        {
          foreach (var p in ids.EnumerateObject())
          {
            if (p.Value.GetString() is { Length: > 0 } name)
            {
              names["id:" + p.Name] = name;
            }
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Decal names: " + e.Message);
    }
    _names = names;
    if (!_fetched)
    {
      _fetched = true;
      _ = FromSite();
    }
    return names;
  }

  /// <summary>The site's names (newer pictures, renamed ones) over the built-in list; the list is swapped whole, so the
  /// game's thread never reads a half-filled one.</summary>
  static async Task FromSite()
  {
    try
    {
      var text = await SiteApi.Get("decal-names").ConfigureAwait(false);
      using var doc = JsonDocument.Parse(text);
      var merged = new Dictionary<string, string>(_names ?? new(), StringComparer.OrdinalIgnoreCase);
      foreach (var p in doc.RootElement.GetProperty("names").EnumerateObject())
      {
        if (p.Value.GetString() is { Length: > 0 } name)
        {
          merged[p.Name] = name;
        }
      }
      _names = merged;
      Plugin.Logger.LogInfo($"Decal names: {merged.Count} (with the site's list)");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Decal names: the site's list wasn't read (" + e.Message + "); the built-in names stay.");
    }
  }

  // The Painter's decal grid. Its pictures are interactables with an IsHovered flag the game sets as the mouse comes and
  // goes; the flag is read here (every third frame while nothing is under the mouse). A hook on their OnHovered crashed
  // the game at start (Dec 18): that one-line method is likely shared with other methods in the compiled game.
  static AdvancedDecalModule? _module;
  static readonly List<DecalTextureInteractable> Tiles = new();
  static IntPtr _tilesFor;
  static int _tilesCount = -1;
  static int _frame;

  [HarmonyPostfix, HarmonyPatch(typeof(AdvancedDecalModule), nameof(AdvancedDecalModule.PopulatePickableDecals))]
  static void Populated(AdvancedDecalModule __instance)
  {
    _module = __instance;
    _tilesCount = -1;
  }

  /// <summary>The picture under the mouse in the Painter's decal grid, or null.</summary>
  static DecalTextureInteractable? Under()
  {
    var t = _hovered;
    if (t != null && !t.WasCollected && t.IsHovered)
    {
      return t;
    }
    _hovered = null;
    if (++_frame % 3 != 0)
    {
      return null;
    }
    if (_module != null && !_module.WasCollected && _module.PickableDecals?.Slots is { } slots)
    {
      // The tiles again after the grid changed (another slot, the tiles the Studio adds).
      if (slots.Pointer != _tilesFor || slots.Count != _tilesCount)
      {
        Tiles.Clear();
        for (var i = 0; i < slots.Count; i++)
        {
          if (slots[i]?.TryCast<DecalTextureInteractable>() is { } tile)
          {
            Tiles.Add(tile);
          }
        }
        _tilesFor = slots.Pointer;
        _tilesCount = slots.Count;
      }
      if (Hovered(Tiles) is { } hit)
      {
        return _hovered = hit;
      }
    }
    return _hovered = Hovered(BasicTiles());
  }

  // The Basic Painter's decal grid (Dan [RC], Dec 18: "at some moment the decal names disappeared"): a picker of its own,
  // not the Advanced Painter's module, so its pictures had no names.
  static readonly List<DecalTextureInteractable> Basic = new();
  static IntPtr _basicFor;
  static int _basicCount = -1;

  static List<DecalTextureInteractable> BasicTiles()
  {
    var module = Studio.Painter?.DecalModule;
    var decals = module != null && module.IsActive ? module.DecalPicker?.Decals : null;
    if (decals == null)
    {
      Basic.Clear();
      _basicFor = IntPtr.Zero;
      _basicCount = -1;
      return Basic;
    }
    if (decals.Pointer != _basicFor || decals.Count != _basicCount)
    {
      Basic.Clear();
      for (var i = 0; i < decals.Count; i++)
      {
        if (decals[i]?.TryCast<DecalTextureInteractable>() is { } tile)
        {
          Basic.Add(tile);
        }
      }
      _basicFor = decals.Pointer;
      _basicCount = decals.Count;
    }
    return Basic;
  }

  static DecalTextureInteractable? Hovered(List<DecalTextureInteractable> tiles)
  {
    foreach (var tile in tiles)
    {
      if (!tile.WasCollected && tile.IsHovered)
      {
        return tile;
      }
    }
    return null;
  }

  /// <summary>The hovered picture's name for the label: the list's, else words from its file name.</summary>
  internal static string? HoveredName()
  {
    return HoveredNameOf(Under()?.DecalDefinition);
  }

  /// <summary>Each frame in the Painter: the name next to the cursor while it's on a decal picture. False when there
  /// is none (or the setting is off), so the style label can have the cursor.</summary>
  internal static bool Tick(Vector2 cursor)
  {
    if (!On || Studio.HideUi.On || HoveredName() is not { } name)
    {
      return false;
    }
    StudioPanel.ShowTip(null, name, cursor);
    return true;
  }

  /// <summary>Bridge: the Painter's decal definitions whose id or picture holds the text, and the Basic grid's tiles that do
  /// (two definitions can share one picture, e.g. the Imperial Fists and Crimson Fists chapter icons).</summary>
  internal static string Find(string text)
  {
    var sb = new System.Text.StringBuilder();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<ArmyPainterPickableDecalDefinition>()))
    {
      var d = o.Cast<ArmyPainterPickableDecalDefinition>();
      if ((d.Identifier ?? "").Contains(text, StringComparison.OrdinalIgnoreCase) || (d.TexturePattern ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))
      {
        sb.Append($"def {d.Identifier} | {d.TexturePattern} | {d.name} -> {HoveredNameOf(d)}\n");
      }
    }
    foreach (var t in BasicTiles())
    {
      var d = t.WasCollected ? null : t.DecalDefinition;
      if (d != null && ((d.Identifier ?? "").Contains(text, StringComparison.OrdinalIgnoreCase) || (d.TexturePattern ?? "").Contains(text, StringComparison.OrdinalIgnoreCase)))
      {
        sb.Append($"basic tile {d.Identifier} | {d.TexturePattern} -> {HoveredNameOf(d)}\n");
      }
    }
    return sb.Length == 0 ? "none" : sb.ToString();
  }

  internal static string State()
  {
    var t = _hovered;
    return $"decal names {(On ? "on" : "off")}, {Count} names; advanced grid {Tiles.Count}, basic grid {BasicTiles().Count} tiles; hovered: "
      + (t == null || t.WasCollected ? "none" : $"{t.DecalDefinition?.TexturePattern} ({t.IsHovered}) -> {HoveredName()}");
  }
}
