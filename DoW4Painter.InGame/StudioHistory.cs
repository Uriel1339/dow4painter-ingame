using System.Diagnostics;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Input;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// One undo history for a scheme being edited (Andreas, Dec 26: "CTRL+Z does not undo some of our mods changes as a
  /// user would expect"): Ctrl+Z steps back, Ctrl+Y or Ctrl+Shift+Z forward, over every change to the scheme, the game's
  /// own as well as the mods' (palettes, styles, decals, In/Out, building colours, Armoury pieces).
  ///
  /// The game's own Ctrl+Z (ArmyPainterRevertUtil) puts back which parts a style paints, but leaves added styles behind,
  /// doesn't redraw and loses steps (tested Dec 26), so it is replaced here while a scheme is being edited. After a click
  /// or key press the scheme is compared with the last step by content; a difference becomes a step holding a full copy
  /// of the scheme and what the mods keep beside it (EditWatch.Side, the Armoury's pieces included). Freehand strokes, text,
  /// stencils and fills are steps too: Freehand keeps their data, this list their place in the order. While the brush is on
  /// it reads the keys itself and hands them here (SharedUndo.Owner).
  /// </summary>
  [HarmonyPatch]
  internal static partial class History
  {
    const int MaxSteps = 60;
    const float Settle = 0.2f, Late = 0.9f;

    sealed class Step
    {
      public ArmyPainterSchemeData Copy = null!;
      public EditWatch.Side Side = null!;
      // Content hash by section: "styles", "base", "types", "extras", "in/out", "pieces", "u:<unit>", "d:<unit>".
      public Dictionary<string, ulong> Hash = null!;
      public string What = "";
      // The game's copy leaves out decal places and the scheme colours' links: kept by value. The place objects stay the
      // same ones, so what the mod keeps by place still finds them.
      public Dictionary<string, List<Place>> Places = null!;
      public List<(string? Link, StructureMaterialLinkSource Source, bool On, Color Color)> Colours = null!;
      // It leaves out each unit's size too, which a gradient is laid over: without it a two-tone style is one colour
      // (found Jan 1 on a half blue, half white scheme).
      public Dictionary<string, (Vector3 Box, SerializedCorpseRegions? Corpse)> Boxes = null!;
      // A freehand stroke, stamp, text or fill: its number in Freehand's own list (the scheme is as in the step before).
      public long Paint;
      // An undo on single parts (StudioPartUndo): the step each of them went back to. Paints: what each part has here, read once.
      public Dictionary<(string Unit, Vector2Int Part), Step>? Backs;
      public Dictionary<string, Dictionary<Vector2Int, (string Style, int Source)>>? Paints;
    }

    sealed record Place(ArmyPainterSerializedDecalTarget T, string Target, string Style, string Stencil, Vector3 P, Vector3 S, Quaternion R, float BendX, float BendY,
      Vector2 Tiling, MaskFlag32 Material, MaskFlag32 Body, bool Inverted);

    static readonly List<Step> Steps = new();
    static int _at = -1;
    static IntPtr _working;
    static float _openAt = -1f, _checkAt = -1f, _lateAt = -1f, _rebaseAt = -1f;
    static bool _z, _y;
    static double _ms;

    static ArmyPainterSchemeData? Working => Painter is { InEditMode: true } p ? p._workingScheme : null;

    internal static bool On => Plugin.Cfg.SharedUndo.Value && Working != null;
    internal static int UndoCount => On ? Math.Max(0, _at) : 0;
    internal static int RedoCount => On ? Steps.Count - 1 - _at : 0;

    /// <summary>The game's own Ctrl+Z: ours takes its place while a scheme is being edited.</summary>
    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterInputManager), nameof(ArmyPainterInputManager.RevertChanges))]
    static bool Reverting(ref bool __result)
    {
      if (!On)
      {
        return true;
      }
      __result = true;
      return false;
    }

    /// <summary>A change of the mod's own: looked at on the next frames.</summary>
    internal static void Poke()
    {
      _checkAt = Time.unscaledTime + Settle;
      _lateAt = Time.unscaledTime + Late;
    }

    /// <summary>Every frame while the Painter is open.</summary>
    internal static void Tick(bool typing)
    {
      if (!On)
      {
        if (Steps.Count > 0)
        {
          Clear();
        }
        _working = IntPtr.Zero;
        return;
      }
      var now = Time.unscaledTime;
      var w = Working!;
      if (w.Pointer != _working)
      {
        Clear();
        _working = w.Pointer;
        // The game and the mods still fill the scheme in on its first frames.
        _openAt = now + 0.5f;
      }
      if (_openAt >= 0f)
      {
        if (now >= _openAt)
        {
          _openAt = -1f;
          Steps.Add(Take(w, HashOf(w), "opened"));
          _at = 0;
        }
        return;
      }
      if (_rebaseAt >= 0f && now >= _rebaseAt)
      {
        _rebaseAt = -1f;
        Steps[_at].Hash = HashOf(w);
      }
      Strokes();
      var focused = Native.GameFocused();
      var held = focused && (Native.KeyHeld(0x01) || Native.KeyHeld(0x02));
      var ctrl = Native.KeyHeld(0x11);
      if (focused && (held || !ctrl && AnyKey()))
      {
        Poke();
      }
      if (!held && (_checkAt >= 0f && now >= _checkAt || _lateAt >= 0f && now >= _lateAt))
      {
        if (now >= _checkAt)
        {
          _checkAt = -1f;
        }
        if (now >= _lateAt)
        {
          _lateAt = -1f;
        }
        Check();
      }
      bool z = Native.KeyHeld(0x5A), y = Native.KeyHeld(0x59);
      if (focused && !typing && !held && ctrl && !DecalShare.Freehand.BrushOn)
      {
        if (z && !_z)
        {
          PaletteSection.Flash(Pressed(Native.KeyHeld(0x10)));
        }
        else if (y && !_y)
        {
          PaletteSection.Flash(Redo());
        }
      }
      _z = z;
      _y = y;
    }

    static bool AnyKey()
    {
      for (var vk = 0x08; vk <= 0x7B; vk++)
      {
        if (Native.KeyHeld(vk))
        {
          return true;
        }
      }
      return false;
    }

    /// <summary>The Painter closed.</summary>
    internal static void Closed()
    {
      Clear();
      _working = IntPtr.Zero;
    }

    static void Clear()
    {
      Steps.Clear();
      _at = -1;
      _openAt = _checkAt = _lateAt = _rebaseAt = -1f;
      _paintSeen = -1;
    }

    static Step Take(ArmyPainterSchemeData w, Dictionary<string, ulong> hash, string what) =>
      new()
      {
        Copy = new ArmyPainterSchemeData(w), Side = EditWatch.TakeSide(w.Identifier), Hash = hash, What = what, Places = PlacesOf(w),
        Colours = ColoursOf(w).Select(c => ((string?)c.MaterialLink, c.Source, c.OverrideActive, c.OverrideColor)).ToList(), Boxes = BoxesOf(w),
      };

    static Dictionary<string, (Vector3 Box, SerializedCorpseRegions? Corpse)> BoxesOf(ArmyPainterSchemeData w)
    {
      var all = new Dictionary<string, (Vector3, SerializedCorpseRegions?)>();
      if (w.ArchetypeDataDictionary is { } units)
      {
        foreach (var kv in units)
        {
          if (kv.Value is { } u)
          {
            all[kv.Key] = (u.GradientBounds, u.CorpseData);
          }
        }
      }
      return all;
    }

    /// <summary>The units' sizes back into a scheme just copied: the ones it had a moment ago, else the step's.</summary>
    static void PutBoxes(ArmyPainterSchemeData w, Dictionary<string, (Vector3 Box, SerializedCorpseRegions? Corpse)> had, Step to)
    {
      if (w.ArchetypeDataDictionary is not { } units)
      {
        return;
      }
      foreach (var kv in units)
      {
        if (kv.Value is not { } u)
        {
          continue;
        }
        foreach (var from in new[] { had, to.Boxes })
        {
          if (!from.TryGetValue(kv.Key, out var b))
          {
            continue;
          }
          if (u.GradientBounds == Vector3.zero)
          {
            u.GradientBounds = b.Box;
          }
          if (u.CorpseData == null && b.Corpse != null)
          {
            u._CorpseData_k__BackingField = b.Corpse;
          }
        }
      }
    }

    static IEnumerable<StructureColorData> ColoursOf(ArmyPainterSchemeData w) =>
      w.BaseValues is { } b ? new[] { b.PrimaryColor, b.SecondaryColor, b.TertiaryColor }.Where(c => c != null) : Array.Empty<StructureColorData>();

    static Dictionary<string, List<Place>> PlacesOf(ArmyPainterSchemeData w)
    {
      var all = new Dictionary<string, List<Place>>();
      if (w.DecalValues?._archetypeDecalTargets is { } byUnit)
      {
        foreach (var kv in byUnit)
        {
          if (kv.Value?._decalTargets?.Writable is not { } list)
          {
            continue;
          }
          var places = new List<Place>();
          for (var i = 0; i < list.Count; i++)
          {
            var t = list[i];
            places.Add(new Place(t, t.TargetIdentifier, t.DecalStyleIdentifier, t.CustomStencilPattern ?? "", t.Position, t.Scale, t.Rotation, t.BendX, t.BendY,
              t.Tiling, t.MaterialTypeMask, t.BodyPartMask, t.UseInvertedColors));
          }
          all[kv.Key] = places;
        }
      }
      return all;
    }

    static void PutPlaces(ArmyPainterSchemeData w, Step to)
    {
      if (w.DecalValues is not { } values)
      {
        return;
      }
      foreach (var (unit, places) in to.Places)
      {
        if (Decals.EnsureData(values, unit) is not { } list)
        {
          continue;
        }
        list.Clear();
        foreach (var p in places)
        {
          var t = p.T;
          t.TargetIdentifier = p.Target;
          t.DecalStyleIdentifier = p.Style;
          t.CustomStencilPattern = p.Stencil;
          t.Position = p.P;
          t.Scale = p.S;
          t.Rotation = p.R;
          t.BendX = p.BendX;
          t.BendY = p.BendY;
          t.Tiling = p.Tiling;
          t.MaterialTypeMask = p.Material;
          t.BodyPartMask = p.Body;
          t.UseInvertedColors = p.Inverted;
          list.Add(t);
        }
      }
      var k = 0;
      foreach (var c in ColoursOf(w))
      {
        if (k < to.Colours.Count)
        {
          (c.MaterialLink, c.Source, c.OverrideActive, c.OverrideColor) = to.Colours[k++];
        }
      }
    }

    /// <summary>Freehand's new steps since the last look, each one step here too (after what changed before it).</summary>
    static void Strokes()
    {
      Brushes.Hook();
      var pushed = Brushes.Pushed;
      if (_paintSeen < 0 || pushed < _paintSeen)
      {
        _paintSeen = pushed;
      }
      if (pushed == _paintSeen || _at < 0)
      {
        return;
      }
      Check();
      for (var id = _paintSeen + 1; id <= pushed; id++)
      {
        var last = Steps[_at];
        Push(new Step { Copy = last.Copy, Side = last.Side, Hash = last.Hash, Places = last.Places, Colours = last.Colours, What = "freehand paint", Paint = id });
      }
      _paintSeen = pushed;
    }

    static long _paintSeen = -1;

    /// <summary>A step after the present one; what was undone can't come back.</summary>
    static void Push(Step step)
    {
      if (step.Paint == 0 && Steps.Skip(_at + 1).Any(s => s.Paint != 0))
      {
        Brushes.DropRedo();
      }
      Steps.RemoveRange(_at + 1, Steps.Count - _at - 1);
      Steps.Add(step);
      if (Steps.Count > MaxSteps)
      {
        Steps.RemoveAt(0);
      }
      _at = Steps.Count - 1;
    }

    /// <summary>Freehand's steps (DoW4Painter.Freehand.SharedUndo), by name: optional.</summary>
    static class Brushes
    {
      static bool _looked;
      static Func<long>? _pushed, _topUndo, _topRedo;
      static Func<bool, string>? _step;
      static Action? _dropRedo;

      internal static void Hook()
      {
        if (_looked)
        {
          return;
        }
        _looked = true;
        try
        {
          var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4Painter.Freehand.SharedUndo")).FirstOrDefault(t => t != null);
          if (type == null)
          {
            return;
          }
          Func<long>? Number(string name) => type.GetProperty(name)?.GetGetMethod()?.CreateDelegate<Func<long>>();
          _topUndo = Number("TopUndo");
          _topRedo = Number("TopRedo");
          _step = type.GetMethod("Step")?.CreateDelegate<Func<bool, string>>();
          _dropRedo = type.GetMethod("DropRedo")?.CreateDelegate<Action>();
          type.GetProperty("Owner")?.SetValue(null, new Func<bool, string?>(redo => On && _at >= 0 ? Pressed(redo) : null));
          _pushed = Number("Pushed");
          Plugin.Logger.LogInfo("Undo: freehand strokes are part of the scheme's history");
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning("Undo: Freehand keeps its own history: " + e.Message);
        }
      }

      internal static long Pushed => _pushed?.Invoke() ?? 0;
      internal static long TopUndo => _topUndo?.Invoke() ?? 0;
      internal static long TopRedo => _topRedo?.Invoke() ?? 0;
      internal static string Step(bool redo) => _step?.Invoke(redo) ?? "";
      internal static void DropRedo() => _dropRedo?.Invoke();
    }

    /// <summary>The scheme against the last step: a difference becomes a new one.</summary>
    static void Check()
    {
      if (Working is not { } w || _at < 0 || _rebaseAt >= 0f)
      {
        return;
      }
      var hash = HashOf(w);
      var last = Steps[_at].Hash;
      var changed = hash.Where(kv => last.TryGetValue(kv.Key, out var v) && v != kv.Value).Select(kv => kv.Key)
        .Concat(last.Keys.Where(k => !hash.ContainsKey(k))).ToList();
      if (changed.Count == 0)
      {
        if (hash.Count != last.Count)
        {
          // The game made the paint or decal data of a unit shown for the first time: no change of the player's.
          Steps[_at].Hash = hash;
        }
        return;
      }
      Push(Take(w, hash, Describe(changed)));
    }

    static string Describe(List<string> changed)
    {
      var units = changed.Where(k => k.Length > 2 && k[1] == ':').ToList();
      var what = new List<string>();
      if (units.Any(k => k[0] == 'u')) { what.Add("paint"); }
      else if (changed.Contains("styles")) { what.Add("style"); }
      if (changed.Contains("base")) { what.Add("scheme colours"); }
      if (changed.Contains("types") || changed.Contains("in/out") || units.Any(k => k[0] == 'd')) { what.Add("decals"); }
      if (changed.Contains("pieces")) { what.Add("Armoury"); }
      if (changed.Contains("extras")) { what.Add("mod colours"); }
      var other = units.Select(k => k[2..]).Distinct().Where(u => u != Scene?._archetype?.Identifier).ToList();
      return string.Join(", ", what) + (other.Count == 0 ? "" : other.Count == 1 ? $" on {other[0]}" : $" on {other.Count} units");
    }

    internal static string Undo()
    {
      if (!On || _at < 0)
      {
        return "Nothing to undo";
      }
      Strokes();
      Check();
      // Strokes Freehand no longer has (its memory limit, or paint made finer) are no steps any more.
      while (_at > 0 && Steps[_at].Paint != 0 && Brushes.TopUndo != Steps[_at].Paint)
      {
        Steps.RemoveAt(_at--);
      }
      if (_at <= 0)
      {
        return "Nothing to undo";
      }
      if (Steps[_at].Paint != 0)
      {
        Brushes.Step(false);
        // Not taken back (a stroke going on, the paint locked): the step stays.
        if (Brushes.TopRedo != Steps[_at].Paint)
        {
          return "Nothing undone: the freehand paint can't change right now";
        }
        _at--;
        return $"Undone: freehand paint ({UndoCount} more)";
      }
      var what = Steps[_at].What;
      return Go(_at - 1) ? $"Undone: {what} ({UndoCount} more)" : "Undo failed (see the log)";
    }

    internal static string Redo()
    {
      if (!On || _at < 0)
      {
        return "Nothing to redo";
      }
      Strokes();
      Check();
      while (_at < Steps.Count - 1 && Steps[_at + 1].Paint != 0 && Brushes.TopRedo != Steps[_at + 1].Paint)
      {
        Steps.RemoveAt(_at + 1);
      }
      if (_at >= Steps.Count - 1)
      {
        // The last thing done was an undo on single parts: taking that step back is its redo.
        if (_at > 0 && Steps[_at].Backs != null)
        {
          var what = Steps[_at].What;
          if (!Go(_at - 1))
          {
            return "Redo failed (see the log)";
          }
          Steps.RemoveRange(_at + 1, Steps.Count - _at - 1);
          return $"Redone: {(what.StartsWith("undo on ", StringComparison.Ordinal) ? what["undo on ".Length..] : what)}";
        }
        return "Nothing to redo";
      }
      if (Steps[_at + 1].Paint != 0)
      {
        Brushes.Step(true);
        if (Brushes.TopUndo != Steps[_at + 1].Paint)
        {
          return "Nothing redone: the freehand paint can't change right now";
        }
        _at++;
        return $"Redone: freehand paint ({RedoCount} more)";
      }
      return Go(_at + 1) ? $"Redone: {Steps[_at].What} ({RedoCount} more)" : "Redo failed (see the log)";
    }

    static bool Go(int to)
    {
      var p = Painter;
      if (p == null || Working is not { } w)
      {
        return false;
      }
      try
      {
        var step = Steps[to];
        // The name is no step: it stays as typed.
        var (title, id, shortId) = (w.Title, w.Identifier, w.ShortId);
        var boxes = BoxesOf(w);
        w.CopyScheme(new ArmyPainterSchemeData(step.Copy));
        // The game's own refresh after a revert, then the style tiles from the scheme as it is now.
        p.OnRevert(new ArmyPainterRevertedMessage(p, new ArmyPainterSchemeData(step.Copy)));
        w.CopyScheme(new ArmyPainterSchemeData(step.Copy));
        PutPlaces(w, step);
        PutBoxes(w, boxes, step);
        (w.Title, w.Identifier, w.ShortId) = (title, id, shortId);
        EditWatch.PutSide(id, step.Side);
        if (p.AdvancedModule?.SlotsModule is { } slots && slots._rootSchemeData is { } root)
        {
          slots.LoadScheme(w, root);
          slots.RefreshSlotsToArchetype();
          StyleTools.Redraw(slots);
        }
        SchemeAdjust.Restart();
        var from = Steps[_at].Hash;
        Decals.AfterHistory(w, from.Keys.Union(step.Hash.Keys).Where(k => k.StartsWith("d:") && from.GetValueOrDefault(k) != step.Hash.GetValueOrDefault(k)).Select(k => k[2..]));
        p.SetPreviewDirty();
        Scene?.SetBakerDirty();
        _at = to;
        // What the game fills in after a load is no change of the player's.
        _rebaseAt = Time.unscaledTime + 0.3f;
        _checkAt = _lateAt = -1f;
        return true;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Undo: " + e);
        return false;
      }
    }

    // --- content hash ---

    // Dev: every value that went into the hashes, to find what a copy leaves out.
    static List<string>? _trace;

    struct Fnv
    {
      ulong _h;
      public ulong Value => _h;
      public static Fnv New() => new() { _h = 14695981039346656037UL };
      public void Add(int v)
      {
        _h = (_h ^ (uint)v) * 1099511628211UL;
        _trace?.Add(v.ToString());
      }
      public void Add(float v) => Add(BitConverter.SingleToInt32Bits(v == 0f ? 0f : v));
      public void Add(string? s)
      {
        Add(s?.Length ?? -1);
        _trace?.Add("\"" + s + "\"");
        for (var i = 0; s != null && i < s.Length; i++)
        {
          _h = (_h ^ s[i]) * 1099511628211UL;
        }
      }
      public void Add(Color c) { Add(c.r); Add(c.g); Add(c.b); Add(c.a); }
      public void Add(Vector3 v) { Add(v.x); Add(v.y); Add(v.z); }
    }

    static Dictionary<string, ulong> HashOf(ArmyPainterSchemeData w)
    {
      var watch = Stopwatch.StartNew();
      var all = new Dictionary<string, ulong>();
      var h = Fnv.New();
      var styles = w.AdvancedStyles;
      for (var i = 0; styles != null && i < styles.Count; i++)
      {
        Style(ref h, styles[i]);
      }
      h.Add(w.BasedOnScheme);
      all["styles"] = h.Value;

      h = Fnv.New();
      if (w.BaseValues is { } b)
      {
        if (b._baseMaterialMapping is { } bases)
        {
          foreach (var kv in bases)
          {
            Style(ref h, kv.Value);
          }
        }
        foreach (var c in ColoursOf(w))
        {
          h.Add(c.MaterialLink ?? "");
          h.Add((int)c.Source);
          h.Add(c.OverrideActive ? 1 : 0);
          h.Add(c.OverrideColor);
        }
      }
      all["base"] = h.Value;

      if (w.ArchetypeDataDictionary is { } units)
      {
        foreach (var kv in units)
        {
          if (kv.Value is not { } u)
          {
            continue;
          }
          h = Fnv.New();
          var targets = u.AdvancedTargets;
          for (var i = 0; targets != null && i < targets.Count; i++)
          {
            var t = targets[i];
            // An emptied list and no list are the same paint.
            if (t?.TargetList is not { Count: > 0 } parts)
            {
              continue;
            }
            h.Add(t.MaterialIdentifier);
            h.Add((int)t.Source);
            for (var k = 0; k < parts.Count; k++)
            {
              h.Add(parts[k].x * 64 + parts[k].y);
            }
          }
          var layers = u.EffectLayers;
          for (var i = 0; layers != null && i < layers.Count; i++)
          {
            var l = layers[i];
            h.Add((int)l.MaterialTypeMask);
            h.Add((int)l.BodyPartMask);
            h.Add(l.Variant);
            h.Add(l.Amount);
            h.Add(l.Opacity);
            h.Add(l.Contrast);
            h.Add(l.Color);
          }
          all["u:" + kv.Key] = h.Value;
        }
      }

      if (w.DecalValues is { } d)
      {
        h = Fnv.New();
        if (d._definedDecals is { } types)
        {
          foreach (var kv in types)
          {
            var s = kv.Value;
            h.Add(kv.Key);
            if (s == null)
            {
              continue;
            }
            h.Add(s.PickableDecalId);
            h.Add(s.CustomDecalPattern);
            h.Add(s.AdvancedOverride ? 1 : 0);
            h.Add(s.ColorOverrideMask);
            h.Add(Decals.ColorsText(s.OverrideColors));
          }
        }
        all["types"] = h.Value;
        if (d._archetypeDecalTargets is { } byUnit)
        {
          foreach (var kv in byUnit)
          {
            if (kv.Value?._decalTargets?.Writable is not { } places)
            {
              continue;
            }
            h = Fnv.New();
            for (var i = 0; i < places.Count; i++)
            {
              var t = places[i];
              h.Add(t.TargetIdentifier);
              h.Add(t.DecalStyleIdentifier);
              h.Add(t.CustomStencilPattern ?? "");
              h.Add(t.Position);
              h.Add(t.Scale);
              var r = t.Rotation;
              h.Add(r.x);
              h.Add(r.y);
              h.Add(r.z);
              h.Add(r.w);
              h.Add(t.BendX);
              h.Add(t.BendY);
              h.Add(t.Tiling.x);
              h.Add(t.Tiling.y);
              h.Add((int)t.MaterialTypeMask);
              h.Add((int)t.BodyPartMask);
              h.Add(t.UseInvertedColors ? 1 : 0);
            }
            all["d:" + kv.Key] = h.Value;
          }
        }
      }

      var side = EditWatch.TakeSide(w.Identifier);
      h = Fnv.New();
      foreach (var kv in (side.Extras ?? new()).OrderBy(x => x.Key, StringComparer.Ordinal))
      {
        h.Add(kv.Key);
        h.Add(kv.Value);
      }
      all["extras"] = h.Value;
      h = Fnv.New();
      foreach (var kv in side.Sinks.OrderBy(x => x.Key, StringComparer.Ordinal))
      {
        h.Add(kv.Key);
        h.Add(kv.Value);
      }
      foreach (var m in side.Marks.Own.OrderBy(x => x, StringComparer.Ordinal).Append("|").Concat(side.Marks.Army.OrderBy(x => x, StringComparer.Ordinal)))
      {
        h.Add(m);
      }
      all["in/out"] = h.Value;
      h = Fnv.New();
      h.Add(side.Armoury);
      all["pieces"] = h.Value;
      _ms = watch.Elapsed.TotalMilliseconds;
      return all;
    }

    static void Style(ref Fnv h, ArmyPainterMaterial? m)
    {
      if (m == null)
      {
        h.Add(-1);
        return;
      }
      h.Add(m.Identifier);
      h.Add(m.DisplayName);
      h.Add(m.Color);
      h.Add(m.SmoothnessValue);
      h.Add(m.MetallicValue);
      h.Add(m.DetailTexture ?? "");
      h.Add(m.EmissionValue);
      h.Add((int)m.MaterialType);
      h.Add(m.HueValue);
      h.Add(m.SaturationValue);
      h.Add(m.LightnessValue);
      if (m.GradientData is { } g)
      {
        h.Add(g.RadialPositionOffset);
        h.Add((int)g.GradientType);
        h.Add(g.RotationX);
        h.Add(g.RotationY);
        h.Add(g.Width);
        h.Add(g.UsableWidth);
        h.Add(g.GradientCenterOffset);
        h.Add(g.GradientColor);
        h.Add(g.Metallic);
        h.Add(g.Smoothness);
        h.Add(g.Emission);
        h.Add(g.RadiusSize);
        h.Add(g.GradientSecondColor);
        h.Add(g.MetallicSecond);
        h.Add(g.SmoothnessSecond);
        h.Add(g.EmissionSecond);
        h.Add(g.ReflectWideness);
      }
      if (m.PatternData is { } t)
      {
        h.Add(t.Color);
        h.Add(t.Pattern ?? "");
        h.Add(t.Strength);
        h.Add(t.Metallic);
        h.Add(t.Smoothness);
        h.Add(t.Emission);
      }
      Layer(ref h, m.EffectVariant1);
      Layer(ref h, m.EffectVariant2);
      Layer(ref h, m.EffectVariant3);
      Layer(ref h, m.EffectVariant4);
    }

    static void Layer(ref Fnv h, ArmyPainterEffectLayerData? e)
    {
      if (e == null)
      {
        h.Add(-1);
        return;
      }
      h.Add(e.Color);
      h.Add(e.Opacity);
      h.Add(e.Contrast);
      h.Add(e.Amount);
      h.Add(e.Smoothness);
      h.Add(e.Metallic);
      h.Add(e.Emission);
    }

    /// <summary>Dev: the steps, the cost of a look, and whether the scheme and the step's copy match by content.</summary>
    internal static string State()
    {
      if (Working is not { } w || _at < 0)
      {
        return "no history (no scheme being edited)";
      }
      var now = HashOf(w);
      var ms = _ms;
      var copy = HashOf(Steps[_at].Copy);
      string Diff(Dictionary<string, ulong> a, Dictionary<string, ulong> b) => string.Join(" ", a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).Take(12));
      return $"step {_at} of {Steps.Count - 1}, a look {ms:0.0} ms, {w.BaseValues?._baseMaterialMapping?.Count} base styles; styles {w.AdvancedStyles?.Count}; scheme against the step [{Diff(now, Steps[_at].Hash)}]; step's copy [{Diff(copy, Steps[_at].Hash)}]\n"
        + string.Join("\n", Steps.Select((s, i) => $"  {(i == _at ? ">" : " ")} {i} {s.What}"));
    }

    /// <summary>Dev: the first values that differ between the scheme and a fresh copy of it.</summary>
    internal static string CopyDiff()
    {
      if (Working is not { } w)
      {
        return "no scheme being edited";
      }
      _trace = new();
      HashOf(w);
      var a = _trace;
      _trace = new();
      HashOf(new ArmyPainterSchemeData(w));
      var b = _trace;
      _trace = null;
      var lines = new List<string> { $"{a.Count} against {b.Count} values" };
      for (var i = 0; i < Math.Min(a.Count, b.Count) && lines.Count < 14; i++)
      {
        if (a[i] != b[i])
        {
          lines.Add($"  {i}: {a[i]} / {b[i]} after {string.Join(" ", a.Skip(Math.Max(0, i - 6)).Take(6))}");
        }
      }
      return string.Join("\n", lines);
    }

    /// <summary>Dev: a look now, as after a click.</summary>
    internal static string LookNow()
    {
      Check();
      return State();
    }
  }
}

/// <summary>The shared history for other mods, by name: the Armoury leaves Ctrl+Z to it while it is on.</summary>
public static class SharedHistory
{
  public const int ApiVersion = 1;
  public static bool On => Studio.History.On;
  public static string Undo() => Studio.History.Undo();
  public static string Redo() => Studio.History.Redo();
}
