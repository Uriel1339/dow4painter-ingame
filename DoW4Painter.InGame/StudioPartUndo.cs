using Assets.Code.ArmyPainter.Serialization;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Undo for the selected parts alone (Andreas, Dec 31: "I want a CTRL+Z only on the selected part"): Ctrl+Alt+Z, the
  /// panel's button, or plain Ctrl+Z with [Studio] UndoSelectedPart on. The parts get the style and the opacity they had
  /// before their last change; everything done to other parts since then stays. It is a step of its own in the history, so
  /// Ctrl+Z takes it back. A second press goes one change further back. Decals, freehand paint and edits to a style itself
  /// (every part with that style shows them) aren't a part's own: Ctrl+Z is for those.
  /// </summary>
  internal static partial class History
  {
    readonly record struct Look(string Style, int Source, int Opacity);

    /// <summary>Ctrl+Z and Ctrl+Y as pressed, also from Freehand while the brush is on.</summary>
    static string Pressed(bool redo) =>
      redo ? Redo() : Native.KeyHeld(0x12) || Plugin.Cfg.UndoSelectedPart.Value && Selected().Count > 0 ? UndoParts() : Undo();

    static List<Vector2Int> Selected()
    {
      var list = new List<Vector2Int>();
      var now = Scene?.GetSelectedBodyParts();
      for (var i = 0; now != null && i < now.Count; i++)
      {
        list.Add(now[i]);
      }
      return list;
    }

    internal static string UndoParts()
    {
      if (!On || _at < 0)
      {
        return "Nothing to undo: no scheme is being edited";
      }
      Strokes();
      Check();
      var unit = Scene?._archetype?.Identifier ?? "";
      var parts = Selected();
      if (parts.Count == 0 && Parts.LastPainted.Unit == unit)
      {
        // The selection clears after a paint: the parts it went on are meant.
        parts = Parts.LastPainted.Parts;
      }
      if (unit == "" || parts.Count == 0)
      {
        return "Click the part first, then undo on it";
      }
      var at = 0;
      var which = new List<Vector2Int>();
      foreach (var p in parts.Distinct())
      {
        var changed = LastChange(unit, p);
        if (changed > at)
        {
          at = changed;
          which.Clear();
        }
        if (changed == at && at > 0)
        {
          which.Add(p);
        }
      }
      if (at == 0)
      {
        var all = parts.Count == 1 ? Parts.PartName(parts[0]) : "these parts";
        return parts.Any(p => StyleEdited(unit, p))
          ? $"Nothing painted on {all} since you opened the scheme, only its style was changed: Ctrl+Z takes that back"
          : $"Nothing to undo on {all}";
      }
      var w = Working!;
      var from = Steps[at - 1];
      var name = which.Count == 1 ? Parts.PartName(which[0]) : $"{which.Count} parts";
      var step = Take(w, HashOf(w), $"undo on {name}");
      if (!PutParts(step, from, unit, which))
      {
        return "Nothing undone: this unit has no paint data yet";
      }
      step.Backs = which.ToDictionary(p => (unit, p), _ => from);
      Push(step);
      return Go(_at) ? $"Undone on {name}" : "Undo failed (see the log)";
    }

    /// <summary>The step that changed this part last (0: none), past what was undone on it already.</summary>
    static int LastChange(string unit, Vector2Int p)
    {
      for (var i = _at; i > 0;)
      {
        if (Steps[i].Backs is { } backs && backs.TryGetValue((unit, p), out var to))
        {
          var k = Steps.IndexOf(to);
          if (k < 0 || k >= i)
          {
            return 0;
          }
          i = k;
          continue;
        }
        if (LookOf(Steps[i], unit, p) != LookOf(Steps[i - 1], unit, p))
        {
          return i;
        }
        i--;
      }
      return 0;
    }

    static Look LookOf(Step s, string unit, Vector2Int p)
    {
      s.Paints ??= new();
      if (!s.Paints.TryGetValue(unit, out var paints))
      {
        s.Paints[unit] = paints = new();
        if (s.Copy.TryGetArchetypeData(unit, out var u) && u?.AdvancedTargets is { } targets)
        {
          for (var i = 0; i < targets.Count; i++)
          {
            var list = targets[i]?.TargetList;
            for (var k = 0; list != null && k < list.Count; k++)
            {
              paints[list[k]] = (targets[i].MaterialIdentifier ?? "", (int)targets[i].Source);
            }
          }
        }
      }
      var (style, source) = paints.TryGetValue(p, out var has) ? has : ("", 0);
      return new Look(style, source, SeeThrough.At(s.Side.Extras?.GetValueOrDefault(SeeThrough.Mod) ?? "", unit, p));
    }

    /// <summary>The parts' look of another step, in this one.</summary>
    static bool PutParts(Step step, Step from, string unit, List<Vector2Int> parts)
    {
      if (!step.Copy.TryGetArchetypeData(unit, out var u) || u?.AdvancedTargets is not { } targets)
      {
        return false;
      }
      // The game takes a part out of the base paint's list when a style goes on it (RemoveConflicts): it goes back in there too.
      var bases = u.BaseMaterialTargets;
      var basesThen = from.Copy.TryGetArchetypeData(unit, out var then) ? then?.BaseMaterialTargets : null;
      for (var i = 0; bases != null && basesThen != null && i < bases.Count && i < basesThen.Count; i++)
      {
        if (bases[i]?.MaterialTargets is not { } list || basesThen[i]?.MaterialTargets is not { } had || bases[i].AssignedMaterialIdentifier != basesThen[i].AssignedMaterialIdentifier)
        {
          continue;
        }
        foreach (var p in parts)
        {
          var (has, should) = (list.Contains(p), had.Contains(p));
          if (has && !should)
          {
            list.Remove(p);
          }
          else if (should && !has)
          {
            list.Add(p);
          }
        }
      }
      var opacity = new List<(Vector2Int, int)>();
      foreach (var p in parts)
      {
        var look = LookOf(from, unit, p);
        opacity.Add((p, look.Opacity));
        ArmyPainterAdvancedStyleTarget? home = null;
        for (var i = 0; i < targets.Count; i++)
        {
          var t = targets[i];
          for (var n = t?.TargetList?.Count ?? 0; n > 0 && t!.TargetList.Contains(p); n--)
          {
            t.TargetList.Remove(p);
          }
          if (t != null && look.Style != "" && t.MaterialIdentifier == look.Style && (int)t.Source == look.Source)
          {
            home = t;
          }
        }
        if (look.Style == "")
        {
          continue;
        }
        if (home == null)
        {
          home = new ArmyPainterAdvancedStyleTarget { MaterialIdentifier = look.Style, Source = (ArmyPainterAdvancedStyleTarget.StyleSource)look.Source };
          if (home.TargetList == null)
          {
            home._TargetList_k__BackingField = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
          }
          targets.Add(home);
        }
        home.TargetList!.Add(p);
        // The style itself can be gone by now (deleted since): it comes back with the part.
        if (GradientFit.ById(step.Copy, look.Style) == null && GradientFit.ById(from.Copy, look.Style) is { } style)
        {
          step.Copy.AdvancedStyles.Add(style);
        }
      }
      var texts = new Dictionary<string, string>(step.Side.Extras ?? new());
      var text = SeeThrough.With(texts.GetValueOrDefault(SeeThrough.Mod) ?? "", unit, opacity);
      if (text != (texts.GetValueOrDefault(SeeThrough.Mod) ?? ""))
      {
        if (text == "")
        {
          texts.Remove(SeeThrough.Mod);
        }
        else
        {
          texts[SeeThrough.Mod] = text;
        }
        step.Side = step.Side with { Extras = texts };
      }
      step.Paints = null;
      return true;
    }

    static bool StyleEdited(string unit, Vector2Int p)
    {
      var id = LookOf(Steps[_at], unit, p).Style;
      if (id == "")
      {
        return false;
      }
      ulong Print(Step s)
      {
        var h = Fnv.New();
        Style(ref h, GradientFit.ById(s.Copy, id));
        return h.Value;
      }
      return Print(Steps[_at]) != Print(Steps[0]);
    }
  }
}
