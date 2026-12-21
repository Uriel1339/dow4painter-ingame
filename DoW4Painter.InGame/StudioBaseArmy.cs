using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Based on: the army base (chapter, dynasty, clan, forge world) a scheme of yours is built on (Dan, Dec 20; Andreas,
  /// Dec 21: top of the overnight batch). The game picks per-base things from the scheme's BasedOnScheme: the decal
  /// slots each unit gets (LoadArchetypeData), the decal types (ArmyPainterSchemeDecalValues.SetScheme /
  /// RefreshDecalTypes) and the decal picker's library (the advanced module's root). Switching sets BasedOnScheme on the
  /// scheme being edited and loads those again from the new base; the colours stay. Only the faction's official bases
  /// are offered (GetBuiltInSchemes), so other players see a scheme the game itself can make.
  /// Untested in game (written Dec 21 without game access): the steps log one line each ("Based on: ...").
  /// </summary>
  internal static class BaseArmy
  {
    // The base chosen in this edit (scheme being edited -> root id), checked at the save.
    static IntPtr _editing;
    static string _chosen = "";

    static ArmyPainterSchemeService? Service =>
      IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();

    /// <summary>The official army bases of the scheme's faction: root id and name, in the game's order.</summary>
    internal static List<(string Id, string Title)> Options(ArmyPainterSchemeData scheme)
    {
      var key = scheme.Faction.ToString();
      if (Known.TryGetValue(key, out var known))
      {
        return known;
      }
      var list = new List<(string Id, string Title, int Order)>();
      var svc = Service;
      if (svc == null)
      {
        return new();
      }
      var fill = new Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData>();
      svc.GetBuiltInSchemes(scheme.Faction, fill);
      for (var i = 0; i < fill.Count; i++)
      {
        var s = fill[i];
        var id = s == null ? "" : s.IsRoot ? s.Identifier ?? "" : s.BasedOnScheme ?? "";
        if (id == "" || list.Any(x => x.Id == id) || svc.GetRootSchemeConfig(id) == null)
        {
          continue;
        }
        var order = svc.TryGetRootSchemeDisplayOrder(id, out var o) ? o : 1000 + i;
        // A root's Title is its id ("darkangels"); the army's name reads better.
        var named = s!.IsRoot && !string.IsNullOrEmpty(s.Title) && !string.Equals(s.Title, id, StringComparison.OrdinalIgnoreCase);
        list.Add((id, named ? s.Title! : Decals.ArmyNameOf(id), order));
      }
      var sorted = list.OrderBy(x => x.Order).Select(x => (x.Id, x.Title)).ToList();
      if (sorted.Count > 0)
      {
        Known[key] = sorted;
      }
      return sorted;
    }

    // The bases per faction, once found (the official schemes don't change while the game runs).
    static readonly Dictionary<string, List<(string Id, string Title)>> Known = new();

    static ArmyPainterSchemeData? Working => Painter?._workingScheme;

    /// <summary>The panel's line.</summary>
    internal static string Text
    {
      get
      {
        var w = Working ?? Painter?.SelectedPreset?.SchemeData;
        if (w == null)
        {
          return "Based on: no scheme";
        }
        var id = w.IsRoot ? w.Identifier ?? "" : w.BasedOnScheme ?? "";
        var name = Options(w).FirstOrDefault(o => o.Id == id).Title ?? Decals.ArmyNameOf(id);
        return $"Based on: {name}";
      }
    }

    /// <summary>The panel's &lt; and &gt;: the next official base of the faction.</summary>
    internal static string Step(int dir)
    {
      var w = Working;
      if (Painter?._inEditMode != true || w == null)
      {
        return "Edit the scheme first (the pencil next to its name).";
      }
      if (w.IsRoot)
      {
        return "Official schemes keep their base; edit one of your own.";
      }
      var options = Options(w);
      if (options.Count < 2)
      {
        return "This army has one base only.";
      }
      var at = options.FindIndex(o => o.Id == w.BasedOnScheme);
      var next = options[((at < 0 ? 0 : at + dir) % options.Count + options.Count) % options.Count];
      return Switch(next.Id, next.Title);
    }

    /// <summary>Sets the scheme being edited on another base (bridge "basedon ID").</summary>
    internal static string Switch(string id, string? title = null)
    {
      var w = Working;
      var p = Painter;
      var svc = Service;
      if (p == null || svc == null || p._inEditMode != true || w == null)
      {
        return "Edit the scheme first (the pencil next to its name).";
      }
      var root = svc.GetRootSchemeConfig(id);
      if (root == null)
      {
        return $"No army base '{id}'.";
      }
      if (svc.GetRootSchemeFaction(id) != w.Faction)
      {
        return $"'{id}' belongs to another army.";
      }
      var was = w.BasedOnScheme ?? "";
      if (was == id)
      {
        return $"Already based on {title ?? id}.";
      }
      title ??= Options(w).FirstOrDefault(o => o.Id == id).Title ?? Decals.ArmyNameOf(id);
      var steps = new List<string>();
      void Run(string what, Action a)
      {
        try
        {
          a();
          steps.Add(what);
        }
        catch (Exception e)
        {
          steps.Add($"{what} failed ({e.Message})");
        }
      }
      Run("base", () => w.BasedOnScheme = id);
      Run("painter", () =>
      {
        p._currentRootConfig = root;
        // The property, not the field: it notifies the "Official Schemes:" button (Dec 21 test: the field alone left
        // the old base's name there).
        p.SelectedPresetRoot = id;
      });
      // "Official Schemes: <base>" above the scheme's name. The preset button below it holds the scheme's own name.
      Run("label", () => p.ParentSchemeName = title);
      Run("decal types", () =>
      {
        w.DecalValues?.SetScheme(root);
        w.DecalValues?.RefreshDecalTypes(root);
      });
      Run("unit data", () => w.LoadArchetypeData(root));
      Run("decal library", () => p.AdvancedModule?.LoadScheme(w, root));
      Run("preview", () => p.SetPreviewDirty());
      _editing = w.Pointer;
      _chosen = id;
      var line = $"Based on: '{w.Title}' ({w.Identifier}) from {was} to {id}: {string.Join(", ", steps)}";
      Plugin.Logger.LogInfo(line);
      return steps.Any(s => s.Contains("failed")) ? line : $"Based on {title} now: its decal places and decals (save the scheme to keep it)";
    }

    /// <summary>At the save (StudioEditWatch): logs whether the saved scheme kept the base chosen in this edit.</summary>
    internal static void Saved(string id)
    {
      if (_chosen == "")
      {
        return;
      }
      var saved = Painter?.ArmyPainterSchemeService?.GetCustomScheme(id);
      var line = $"Based on: saved '{saved?.Title}' ({id}) is based on {saved?.BasedOnScheme} (chosen {_chosen})";
      if (saved != null && saved.BasedOnScheme != _chosen)
      {
        Plugin.Logger.LogWarning(line + ": the save didn't keep it");
      }
      else
      {
        Plugin.Logger.LogInfo(line);
      }
      _chosen = "";
      _editing = IntPtr.Zero;
    }

    /// <summary>A discarded edit: nothing chosen any more.</summary>
    internal static void Dropped()
    {
      _chosen = "";
      _editing = IntPtr.Zero;
    }
  }
}
