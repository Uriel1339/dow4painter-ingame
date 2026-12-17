using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Other armies' symbols on a decal (Andreas, Dec 16: "trying to put this ork decal just puts red squares"): a bake looks
/// a decal's picture up by name in its model's resource library, and each army's library holds that army's pictures only,
/// so an Ork moon on a Space Marine found nothing and the decal drew as a full square. Every loaded library gets the
/// pictures of every pickable decal that another loaded library has (the same texture, scale and offset; nothing is
/// copied in memory but the entry). Runs before a bake when the set of libraries changed, so battles get it too.
/// </summary>
internal static class SymbolLibrary
{
  static long _signature;
  static float _checkedAt = -100f;
  internal static string Last = "not run";

  /// <summary>Before a bake: the libraries share their symbol pictures (at most every 5 s, only after a change).</summary>
  internal static void BeforeBake()
  {
    if (Time.unscaledTime - _checkedAt < 5f)
    {
      return;
    }
    _checkedAt = Time.unscaledTime;
    try
    {
      Share(false);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Symbols of other armies: " + e.Message);
      _signature = 0;
    }
  }

  /// <summary>Every pickable decal's picture name (all armies), read again on each share (it runs only when the
  /// libraries changed).</summary>
  static HashSet<string> Names()
  {
    var names = new HashSet<string>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterPickableDecalDefinition>()))
    {
      var d = o.Cast<ArmyPainterPickableDecalDefinition>();
      if (!string.IsNullOrEmpty(d.TexturePattern))
      {
        names.Add(d.TexturePattern);
      }
    }
    return names;
  }

  static List<ArmyPainterResourceLibrary> Libraries()
  {
    var list = new List<ArmyPainterResourceLibrary>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterResourceLibrary>()))
    {
      var lib = o.Cast<ArmyPainterResourceLibrary>();
      if (lib._textures != null && lib._textureLookupTable != null)
      {
        list.Add(lib);
      }
    }
    return list;
  }

  static long Signature(List<ArmyPainterResourceLibrary> libs)
  {
    long s = libs.Count;
    foreach (var l in libs)
    {
      s = s * 31 + l.Pointer.ToInt64() + l._textures!.Length * 7919 + (l._sprites?.Length ?? 0);
    }
    return s;
  }

  /// <summary>Adds each library the symbol pictures it lacks and another library has. force: even when nothing
  /// changed since the last run.</summary>
  internal static string Share(bool force)
  {
    var libs = Libraries();
    var sig = Signature(libs);
    if (!force && sig == _signature)
    {
      return Last;
    }
    var names = Names();
    // name -> where its picture is (the first library that has one with a texture)
    var source = new Dictionary<string, ArmyPainterResourceLibrary.TexturePattern>();
    foreach (var lib in libs)
    {
      var lookup = lib._textureLookupTable!;
      var tex = lib._textures!;
      foreach (var n in names)
      {
        if (!source.ContainsKey(n) && lookup.ContainsKey(n) && lookup[n] is var i && i >= 0 && i < tex.Length && tex[i]?.texture != null)
        {
          source[n] = tex[i];
        }
      }
    }
    var added = 0;
    var parts = new List<string>();
    foreach (var lib in libs)
    {
      var lookup = lib._textureLookupTable!;
      var old = lib._textures!;
      var missing = source.Keys.Where(n => !lookup.ContainsKey(n)).ToList();
      if (missing.Count == 0)
      {
        continue;
      }
      var list = new Il2CppReferenceArray<ArmyPainterResourceLibrary.TexturePattern>(old.Length + missing.Count);
      for (var i = 0; i < old.Length; i++)
      {
        list[i] = old[i];
      }
      for (var k = 0; k < missing.Count; k++)
      {
        var from = source[missing[k]];
        var p = new ArmyPainterResourceLibrary.TexturePattern();
        p.name = missing[k];
        p.texture = from.texture;
        p.scale = from.scale;
        p.offset = from.offset;
        list[old.Length + k] = p;
        lookup[missing[k]] = old.Length + k;
      }
      lib._textures = list;
      added += missing.Count;
      parts.Add($"{lib.name} +{missing.Count}");
    }
    // The symbols themselves are sprites (Dec 16 evening: every pickable decal's picture is in its own army's
    // _sprites, none in _textures): each library gets every other library's sprites it lacks, by name.
    var sprites = new Dictionary<string, Sprite>();
    foreach (var lib in libs)
    {
      if (lib._spriteLookupTable is not { } sl || lib._sprites is not { } sp)
      {
        continue;
      }
      foreach (var kv in sl)
      {
        if (!sprites.ContainsKey(kv.Key) && kv.Value >= 0 && kv.Value < sp.Length && sp[kv.Value] != null)
        {
          sprites[kv.Key] = sp[kv.Value];
        }
      }
    }
    var addedSprites = 0;
    foreach (var lib in libs)
    {
      if (lib._spriteLookupTable is not { } sl || lib._sprites is not { } old)
      {
        continue;
      }
      var missing = sprites.Keys.Where(n => !sl.ContainsKey(n)).ToList();
      if (missing.Count == 0)
      {
        continue;
      }
      var list = new Il2CppReferenceArray<Sprite>(old.Length + missing.Count);
      for (var i = 0; i < old.Length; i++)
      {
        list[i] = old[i];
      }
      for (var k = 0; k < missing.Count; k++)
      {
        list[old.Length + k] = sprites[missing[k]];
        sl[missing[k]] = old.Length + k;
      }
      lib._sprites = list;
      addedSprites += missing.Count;
      parts.Add($"{lib.name} +{missing.Count} sprites");
    }
    added += addedSprites;
    _signature = Signature(libs);
    var without = names.Count(n => !source.ContainsKey(n));
    Last = $"{libs.Count} libraries, {sprites.Count} symbol sprites, {source.Count} of {names.Count} pattern pictures loaded ({without} in no loaded library); added {added}"
      + (parts.Count > 0 ? ": " + string.Join(", ", parts) : "");
    if (added > 0)
    {
      Plugin.Logger.LogInfo("Symbols of other armies: " + Last);
    }
    return Last;
  }

  /// <summary>For the dev bridge: which libraries have a picture, by name.</summary>
  internal static string Describe(string name)
  {
    var lines = new List<string>();
    foreach (var lib in Libraries())
    {
      var lookup = lib._textureLookupTable!;
      var has = lookup.ContainsKey(name) ? lookup[name] : -1;
      var tex = has >= 0 && has < lib._textures!.Length ? lib._textures[has] : null;
      lines.Add($"{lib.name}: {lib._textures!.Length} pictures; '{name}' {(tex == null ? "missing" : $"#{has} {tex.texture?.name ?? "no texture"} {tex.texture?.width}x{tex.texture?.height} scale {tex.scale} offset {tex.offset}")}");
      var sl = lib._spriteLookupTable;
      var si = sl != null && sl.ContainsKey(name) ? sl[name] : -1;
      lines.Add($"  sprites {lib._sprites?.Length ?? -1}; '{name}' {(si >= 0 && si < (lib._sprites?.Length ?? 0) ? $"sprite #{si} {lib._sprites![si]?.name} on {lib._sprites![si]?.texture?.name}" : "no sprite")}");
    }
    var svc = Studio.Painter?.ArmyPainterSchemeService;
    var roots = svc?._rootSchemesConfig?.RootSchemeObjects;
    for (var i = 0; roots != null && i < roots.Count; i++)
    {
      var r = roots[i];
      lines.Add($"root {r?.RootSchemeIdentifier}: library {(r?.ResourceLibrary == null ? "none" : r.ResourceLibrary.name)}");
    }
    lines.Add("last share: " + Last);
    return string.Join("\n", lines);
  }
}
