using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.Messages;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Select all (FentaRino on dow4painter.com/mod, Dec 9: "Add a select all button combination (Shift + A) so we can
  /// select all to reach the spare pixels on many models"): every body part of the unit on show, as if clicked one by one
  /// with Shift. The parts come from the model's region mask (ArmyPainterModelData.RegionMaskTexture: R and G are the
  /// part's two indices 0-31 in steps of 255/31, A is coverage), so tiny parts nobody can click are included. The
  /// selection goes the way of a click: the scene manager's selection and outline, then the Advanced module's
  /// OnPartsSelected (the only listener of BodyPartsSelectedMessage).
  /// </summary>
  [HarmonyPatch]
  internal static class Parts
  {
    // Parts per model data, read once per game.
    static readonly Dictionary<string, List<Vector2Int>> Cache = new();

    // The colour of the game's own selection outline, seen on the last click (a see-through gold fallback until then:
    // opaque, it looked like paint on Armoury pieces, Andreas Dec 20).
    static Color _selectColor = new(1f, 0.78f, 0.3f, 0.35f);

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.SelectBodyPart))]
    static void Clicked(Color color) => _selectColor = color;

    // The unit whose parts were all selected last, and with which key (the same key again clears the selection).
    static Transform? _allOn;
    static bool _allModel;

    /// <summary>Shift+A: every part of the unit, those of its other weapons, helmets and squad members included, and the
    /// stray pixels of the game's own masks that MaskClean hides here (players without the mod see them unpainted).
    /// Ctrl+A (onModel): the parts on the model on show. Dan, Dec 28: Shift+A left things out since it read the model
    /// only (Dec 10) and the masks were cleaned (Dec 20); DblArchangel, Dec 28, asked for Ctrl+A.</summary>
    internal static string SelectAll(bool onModel = false)
    {
      var scene = Scene;
      var painter = Painter;
      if (scene == null || painter == null || Model == null)
      {
        return "Open the Painter first.";
      }
      if (_allOn != null && _allOn == Model && _allModel == onModel)
      {
        _allOn = null;
        var none = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        scene.SetSelectedBodyParts(none);
        scene.ClearHighlight();
        scene.ClearAllOutlines();
        painter.AdvancedModule?.OnPartsSelected(new BodyPartsSelectedMessage(painter, none, false));
        return "Selection cleared";
      }
      var keys = OnModel();
      if (!onModel)
      {
        foreach (var md in ModelDatas())
        {
          keys.UnionWith(Of(md));
          if (MaskClean.Own(md) is { } own)
          {
            keys.UnionWith(OfMask(md.name + ":own:" + own.Pointer, own, null));
          }
        }
      }
      if (keys.Count == 0)
      {
        return "No parts found on this unit.";
      }
      var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      foreach (var k in keys)
      {
        list.Add(k);
      }
      scene.SetSelectedBodyParts(list);
      scene.HighlightBodyParts(list, _selectColor, false);
      painter.AdvancedModule?.OnPartsSelected(new BodyPartsSelectedMessage(painter, list, false));
      _allOn = Model;
      _allModel = onModel;
      return onModel ? $"Selected the {keys.Count} parts of this model (Ctrl+A again clears it)"
        : $"Selected all {keys.Count} parts of the unit, its other weapons included (Shift+A again clears it)";
    }

    // The unit's parts in order (body part, then material), stepped through one by one (Magos SpongeBob, Dec 10: "a
    // spreadsheet of sort of all the parts of a unit to paint, because some pieces require surgical precision to
    // select").
    static List<Vector2Int> _list = new();
    static Transform? _listFor;
    static int _at = -1;

    /// <summary>The unit's parts changed (auto parts made again): the list is read afresh.</summary>
    internal static void ResetList() => _list.Clear();

    static List<Vector2Int> List()
    {
      if (_listFor != Model || _list.Count == 0)
      {
        _list = DrawnDetails.With(OnModel()).OrderBy(p => p.x).ThenBy(p => p.y).ToList();
        _listFor = Model;
        _at = -1;
        _bodyPick = -1;
        _kindPick = -1;
        Kept.Clear();
      }
      return _list;
    }

    // Parts added with "Add this part" (or a box's), kept while stepping on: each step selects them plus the part stepped
    // to (Andreas, Dec 11: "add this part doesn't actually save the part to the collection of currently selected
    // things"; a step replaced the whole selection).
    static readonly HashSet<Vector2Int> Kept = new();

    /// <summary>The kept parts let go; the part stepped to stays selected.</summary>
    internal static string ClearKept()
    {
      Kept.Clear();
      if (Scene == null || Painter == null || Model == null)
      {
        return "Open the Painter first.";
      }
      Select(new Il2CppSystem.Collections.Generic.List<Vector2Int>());
      return "Selection cleared";
    }

    /// <summary>Clicks on the model add parts to the selection, as with Shift held (Andreas, Dec 11: hand-pick parts
    /// "without having to hold shift down"). A click on a selected part takes it out again.</summary>
    internal static bool ClickAdds;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.SelectBodyPart))]
    static void Clicking(ref bool addToSelection)
    {
      if (ClickAdds && !_selecting)
      {
        addToSelection = true;
      }
    }

    internal static void ToggleClickAdds()
    {
      ClickAdds = !ClickAdds;
      StudioPanel.Say(ClickAdds ? "Clicks on the model add parts to the selection (click one again to take it out)" : "Clicks select one part again");
    }

    // Quick select (Andreas, Dec 11: "a pre-select table ... for popular parts or combining them based on material, e.g.
    // 'select all leather', 'select all metal'"): a body part (or all) and a kind of material (or all); Select takes every
    // part of the unit that matches both.
    static int _bodyPick = -1, _kindPick = -1;

    /// <summary>A material type's kind: its library name without the number ("painted_metal_2" -> "painted metal").</summary>
    static string KindOf(int material)
    {
      var bakers = Scene?._bakers;
      var names = bakers != null && bakers.Count > 0 ? bakers[0]?.Library?._materialTypeMapping : null;
      var n = names != null && material < names.Length && !string.IsNullOrEmpty(names[material]) ? names[material] : "material " + material;
      n = System.Text.RegularExpressions.Regex.Replace(n, "_[0-9]+$", "");
      return n.Replace('_', ' ').Trim();
    }

    static string BodyOf(int body)
    {
      var bodies = Scene?._archetype?.BodyPartMapping;
      var b = bodies != null && body < bodies.Length && !string.IsNullOrEmpty(bodies[body]) && bodies[body] != "_none" ? bodies[body] : "part " + body;
      return b.Replace('_', ' ');
    }

    static List<int> Bodies() => List().Select(p => p.x).Distinct().OrderBy(x => x).ToList();

    static List<string> Kinds() => List().Select(p => KindOf(p.y)).Distinct().OrderBy(k => k).ToList();

    static List<Vector2Int> Matching()
    {
      var bodies = Bodies();
      var kinds = Kinds();
      int? body = _bodyPick >= 0 && _bodyPick < bodies.Count ? bodies[_bodyPick] : null;
      var kind = _kindPick >= 0 && _kindPick < kinds.Count ? kinds[_kindPick] : null;
      var bare = _kindPick == kinds.Count ? Styled() : null;
      // A drawn detail (the squig's crosshair) only when its own kind is picked: a style on the whole squig would wipe it.
      return List().Where(p => (body == null || p.x == body) && (kind == null ? DrawnDetails.NameOf(p) == null : KindOf(p.y) == kind) && (bare == null || !bare.Contains(p))).ToList();
    }

    /// <summary>
    /// Dec 25 (Dan: a way to see "which parts have no style"): the parts of the unit on show that the scheme being edited
    /// gives a style, base (BaseMaterialTargets) or Advanced (AdvancedTargets), in its data for this unit type. The
    /// kind cycler's last choice, "Unpainted", is every other part (Armoury pieces' parts included, and a Titan's parts
    /// its donor lacks). Empty when the scheme has no data for the unit (then every part counts as unpainted).
    /// </summary>
    static HashSet<Vector2Int> Styled()
    {
      var set = new HashSet<Vector2Int>();
      // The Advanced painter's own part-to-style map when it's open (what the style label reads): parts the scheme's
      // base mapping paints count as styled there too. Dec 25 in game: the data lists alone called 51 of the stock
      // Ultramarines Intercessor's 114 parts unpainted.
      var module = Palette.Module;
      if (module != null && module.IsActive && module._targetToSlot is { } map)
      {
        foreach (var kv in map)
        {
          if (kv.Value?.TryCast<Assets.Code.UI.com.kingart.dow.ui.ViewModels.AbstractStyleSlotViewModel>()?.ArmyPainterMaterial != null)
          {
            set.Add(kv.Key);
          }
        }
        return set;
      }
      var arch = Scene?._archetype?.Identifier ?? "";
      var dict = Palette.Scheme?.ArchetypeDataDictionary;
      if (arch == "" || dict == null || !dict.ContainsKey(arch) || dict[arch] is not { } data)
      {
        return set;
      }
      var bases = data.BaseMaterialTargets;
      for (var i = 0; bases != null && i < bases.Count; i++)
      {
        if (bases[i]?.MaterialTargets is { } l && !string.IsNullOrEmpty(bases[i].AssignedMaterialIdentifier))
        {
          for (var j = 0; j < l.Count; j++)
          {
            set.Add(l[j]);
          }
        }
      }
      var advanced = data.AdvancedTargets;
      for (var i = 0; advanced != null && i < advanced.Count; i++)
      {
        if (advanced[i]?.TargetList is { } l && !string.IsNullOrEmpty(advanced[i].MaterialIdentifier))
        {
          for (var j = 0; j < l.Count; j++)
          {
            set.Add(l[j]);
          }
        }
      }
      return set;
    }

    internal static void PickBody(int by)
    {
      var n = Bodies().Count;
      _bodyPick = n == 0 ? -1 : ((_bodyPick + 1 + by) % (n + 1) + n + 1) % (n + 1) - 1;
      Preview();
    }

    internal static void PickKind(int by)
    {
      // All materials (-1), each kind, then Unpainted (n, Dec 25)
      var n = Kinds().Count;
      _kindPick = n == 0 ? -1 : ((_kindPick + 1 + by) % (n + 2) + n + 2) % (n + 2) - 1;
      Preview();
    }

    /// <summary>
    /// The parts a quick-select pick would take, shown with the Painter's white hover outline (the one its "current
    /// model styles" show); Select these / Add these then give them the orange selection (Andreas, Dec 13: "you don't
    /// know what it will select until you click").
    /// </summary>
    static void Preview()
    {
      try
      {
        var scene = Scene;
        if (scene == null)
        {
          return;
        }
        scene.ClearSlotHoverOutline();
        if (_bodyPick < 0 && _kindPick < 0)
        {
          return;
        }
        var regions = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        foreach (var p in Matching())
        {
          regions.Add(p);
        }
        if (regions.Count > 0)
        {
          scene.AddSlotHoverOutline(regions);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Quick select preview: " + e.Message);
      }
    }

    /// <summary>The preview outline away (a selection was made).</summary>
    static void EndPreview()
    {
      try
      {
        Scene?.ClearSlotHoverOutline();
      }
      catch (Exception)
      {
      }
    }

    // The unit's parts are read when first needed (a button), not by the labels: reading them takes seconds on a huge
    // model (God Machines' Titan, Dec 11) and the labels refresh twice a second from the moment a unit loads.
    static bool Listed => Model != null && _listFor == Model && _list.Count > 0;

    internal static string BodyText
    {
      get
      {
        if (!Listed)
        {
          return "Body: all";
        }
        var bodies = Bodies();
        return _bodyPick >= 0 && _bodyPick < bodies.Count ? "Body: " + BodyOf(bodies[_bodyPick]) : "Body: all";
      }
    }

    internal static string KindText
    {
      get
      {
        if (!Listed)
        {
          return "All materials";
        }
        var kinds = Kinds();
        var kind = _kindPick >= 0 && _kindPick < kinds.Count ? "All " + kinds[_kindPick] : _kindPick == kinds.Count ? "Unpainted" : "All materials";
        return $"{kind} ({Matching().Count})";
      }
    }

    /// <summary>The parts matching the body part and kind picked, as the selection (add: added to it).</summary>
    internal static string SelectMatching(bool add)
    {
      if (Scene == null || Painter == null || Model == null)
      {
        return "Open the Painter first.";
      }
      var parts = Matching();
      if (parts.Count == 0)
      {
        return "No parts match";
      }
      if (!add)
      {
        Kept.Clear();
      }
      foreach (var p in parts)
      {
        Kept.Add(p);
      }
      if (add && Scene.GetSelectedBodyParts() is { } current)
      {
        for (var i = 0; i < current.Count; i++)
        {
          Kept.Add(current[i]);
        }
      }
      var selection = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      foreach (var k in Kept)
      {
        selection.Add(k);
      }
      EndPreview();
      Select(selection);
      return $"{(add ? "Added" : "Selected")} {BodyText.Replace("Body: ", "")}, {KindText}: {selection.Count} part{(selection.Count == 1 ? "" : "s")} selected";
    }

    /// <summary>For the dev bridge: every part of the unit on show, by name, with its share of the textures.</summary>
    internal static string DescribeList()
    {
      var list = List();
      return $"{list.Count} parts: " + string.Join("; ", list.Select(p => $"{p.x}/{p.y} {PartName(p)}"));
    }

    /// <summary>The part list's line: the part picked last, or how many there are.</summary>
    internal static string ListText => Model == null ? "Parts one by one"
      : _listFor != Model || _at < 0 || _at >= _list.Count ? "Parts one by one (< >)"
      : $"{_at + 1}/{_list.Count} {PartName(_list[_at])}{(Kept.Count > 0 ? $" +{Kept.Count}" : "")}";

    /// <summary>A part as words: its body part and material type ("shoulder left, painted metal 1").</summary>
    internal static string PartName(Vector2Int p)
    {
      var bodies = Scene?._archetype?.BodyPartMapping;
      var named = bodies != null && p.x < bodies.Length && !string.IsNullOrEmpty(bodies[p.x]) && bodies[p.x] != "_none";
      // An Armoury piece's part by the piece's name ("Wax seal A, wax"), unless the unit's own masks have that part too.
      if (ArmouryPieces.NameOf(p) is { Length: > 0 } piece && (!named || !NativeHas(p)))
      {
        return piece;
      }
      if (DrawnDetails.NameOf(p) is { } detail)
      {
        return detail;
      }
      var body = named ? bodies![p.x] : "part " + p.x;
      var bakers = Scene?._bakers;
      var names = bakers != null && bakers.Count > 0 ? bakers[0]?.Library?._materialTypeMapping : null;
      var material = names != null && p.y < names.Length && !string.IsNullOrEmpty(names[p.y]) ? names[p.y] : "material " + p.y;
      return $"{body.Replace('_', ' ')}, {material.Replace('_', ' ')}";
    }

    /// <summary>The next (or previous) part of the list selected on its own; by 0 with add: the current part added to the
    /// selection.</summary>
    internal static string Step(int by, bool add)
    {
      var scene = Scene;
      var painter = Painter;
      if (scene == null || painter == null || Model == null)
      {
        return "Open the Painter first.";
      }
      var list = List();
      if (list.Count == 0)
      {
        return "No parts found on this unit.";
      }
      _at = _at < 0 ? (by < 0 ? list.Count - 1 : 0) : ((_at + by) % list.Count + list.Count) % list.Count;
      var part = list[_at];
      if (add)
      {
        Kept.Add(part);
      }
      var selection = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      foreach (var k in Kept)
      {
        selection.Add(k);
      }
      if (!Kept.Contains(part))
      {
        selection.Add(part);
      }
      Select(selection);
      return add ? $"Added {PartName(part)}: {Kept.Count} kept, step on to add more"
        : Kept.Count > 0 ? $"{PartName(part)} and the {Kept.Count} kept" : $"Selected {PartName(part)}";
    }

    // A selection the mod makes itself (not a click), for Picked below.
    static bool _selecting;
    // The frame to clear the selection on after a style painted it, and the kept parts plus the clicked one to show.
    static int _deselectAt = -1;
    static float _watchUntil;

    /// <summary>The selection layer still marks parts while none is selected.</summary>
    static bool HighlightLeft()
    {
      // Right after a paint the Painter selects the painted parts again (Dec 11 test); a click of the player's own ends
      // the watch (Picked), so anything selected or highlighted in it goes.
      var mods = Scene?._selectionModifiers;
      if (mods == null)
      {
        return false;
      }
      if ((Scene!._selectedBodyParts?.Count ?? 0) > 0)
      {
        return true;
      }
      for (var i = 0; i < mods.Count; i++)
      {
        if (mods[i]?.TryCast<ArmyPainterBrushLayer>() is { } layer && layer._regions is { Count: > 0 })
        {
          return true;
        }
      }
      return false;
    }
    static Vector2Int? _clicked;

    /// <summary>A part clicked on the model: the part list moves to it, and with parts kept, the click shows them and it
    /// (Andreas, Dec 11: "when selecting a piece, I'd imagine the slider to automatically move to that one so i can
    /// quickly manually handpick items without having to hold shift down").</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterAdvancedModule), nameof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterAdvancedModule.OnPartsSelected))]
    static void Picked(BodyPartsSelectedMessage obj)
    {
      try
      {
        // One part: a click (Select all and Shift sends many).
        if (_selecting || obj?.SelectedParts is not { Count: 1 } parts || Model == null)
        {
          return;
        }
        var part = parts[parts.Count - 1];
        _watchUntil = 0;
        var list = List();
        var i = list.IndexOf(part);
        if (i >= 0)
        {
          _at = i;
        }
        if (Kept.Count > 0 && !obj.AddToSelection)
        {
          _clicked = part;
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Parts: " + e.Message);
      }
    }

    /// <summary>The parts the last style went onto, and their unit: "Fit gradient" means these when nothing is selected
    /// (the selection clears after a paint).</summary>
    internal static (string Unit, List<Vector2Int> Parts) LastPainted = ("", new());

    [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterAdvancedSlotModule), nameof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterAdvancedSlotModule.ApplySelectedMaterial))]
    static void Painting()
    {
      var now = Scene?.GetSelectedBodyParts();
      if (now == null || now.Count == 0)
      {
        return;
      }
      var list = new List<Vector2Int>();
      for (var i = 0; i < now.Count; i++)
      {
        list.Add(now[i]);
      }
      LastPainted = (Scene?._archetype?.Identifier ?? "", list);
    }

    /// <summary>A style painted the selected parts: the selection clears on the next frame so the paint shows (Andreas,
    /// Dec 11: "after applying a paint, the selection should unselect"). Setting: Studio DeselectAfterPaint.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterAdvancedSlotModule), nameof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterAdvancedSlotModule.ApplySelectedMaterial))]
    static void Painted()
    {
      // Always: by the time this runs the selection may be empty already while its highlight layer still covers the
      // parts (Dec 11 test: 0 parts selected, the layer still on 9/4).
      AfterPaint();
    }

    /// <summary>A style painted the selected parts (the Painter's click, or the mod's palettes): the selection clears a
    /// few frames on, and for two seconds a highlight left on no selected parts is cleared again (a new style rebuilds
    /// the Painter's lists, which drew the highlight back after the clear; Dec 11).</summary>
    internal static void AfterPaint()
    {
      if (Plugin.Cfg.DeselectAfterPaint.Value)
      {
        _deselectAt = Time.frameCount + 5;
        _watchUntil = Time.unscaledTime + 4f;
      }
    }

    /// <summary>Every frame: a pending clear after paint, or the kept parts shown with a clicked one.</summary>
    static void Pending()
    {
      if (_deselectAt < 0 && Time.unscaledTime < _watchUntil && Time.frameCount % 5 == 0 && HighlightLeft())
      {
        Plugin.Logger.LogInfo("Parts: the selection's highlight came back after the paint; cleared again");
        _deselectAt = Time.frameCount;
      }
      if (_deselectAt >= 0 && Time.frameCount >= _deselectAt)
      {
        _deselectAt = -1;
        _clicked = null;
        if (Scene != null && Painter != null)
        {
          Kept.Clear();
          // The style stays selected: its edit pen sits in the selection frame, and clearing the parts deselected it
          // (Andreas, Dec 13: the pen "pops up for one split second when you click on a style ... then disappears").
          var styles = SelectedStyles();
          Select(new Il2CppSystem.Collections.Generic.List<Vector2Int>());
          foreach (var s in styles)
          {
            if (!s.WasCollected)
            {
              s.IsSelected = true;
            }
          }
          // The highlight stays drawn until the Painter bakes again (Dec 11 test).
          Painter.SetPreviewDirty();
        }
      }
      if (_clicked is { } clicked && Scene != null && Painter != null)
      {
        _clicked = null;
        var selection = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        foreach (var k in Kept)
        {
          selection.Add(k);
        }
        if (!Kept.Contains(clicked))
        {
          selection.Add(clicked);
        }
        Select(selection);
      }
    }

    /// <summary>The style swatches selected in the Painter's sections (game sections only; the mod's palettes have no
    /// selection).</summary>
    static List<KingArt.UI.ViewModels.BaseInteractableViewModel> SelectedStyles()
    {
      var found = new List<KingArt.UI.ViewModels.BaseInteractableViewModel>();
      var module = Palette.Module;
      if (module == null)
      {
        return found;
      }
      try
      {
        void From<T>(Assets.Code.UI.com.kingart.dow.ui.ViewModels.HeaderAndSlot<T>? section) where T : KingArt.UI.ViewModels.BaseInteractableViewModel
        {
          var slots = section?.Slots;
          for (var i = 0; slots != null && i < slots.Count; i++)
          {
            if (slots[i] is { } s && s.IsSelected)
            {
              found.Add(s);
            }
          }
        }
        From(module.AdvancedSlots);
        From(module.RootSlots);
        From(module.BaseSlots);
        From(module.StructureSlots);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Parts: selected styles: " + e.Message);
      }
      return found;
    }

    /// <summary>The parts on the unit on show (its mesh's UVs on the part masks).</summary>
    internal static HashSet<Vector2Int> OnModelParts() => OnModel();

    /// <summary>One part selected as a click on it would (MarkVII): alone, or added to the selection (Shift, Click adds;
    /// a selected part comes out again).</summary>
    internal static void SelectOne(Vector2Int part, bool add)
    {
      if (Scene == null || Painter == null)
      {
        return;
      }
      // A click of the player's own, as in Picked: the clear after a paint is over (Dec 21, Andreas: selection on the
      // SM2 pauldron "still unreliable"; an Armoury piece clicked within 4 s of a paint was cleared again by the watch).
      _watchUntil = 0;
      _deselectAt = -1;
      var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      var had = false;
      if (add && Scene.GetSelectedBodyParts() is { } current)
      {
        for (var i = 0; i < current.Count; i++)
        {
          if (current[i] == part)
          {
            had = true;
          }
          else
          {
            list.Add(current[i]);
          }
        }
      }
      if (!had)
      {
        list.Add(part);
      }
      Select(list);
    }

    /// <summary>The Painter selects exactly these parts, as clicks would.</summary>
    internal static void Select(Il2CppSystem.Collections.Generic.List<Vector2Int> list)
    {
      _selecting = true;
      try
      {
        SelectNow(list);
      }
      finally
      {
        _selecting = false;
      }
    }

    static void SelectNow(Il2CppSystem.Collections.Generic.List<Vector2Int> list)
    {
      // Cleared first: clearing after the new selection wiped it (Dec 10 test). The scene's selection layer (the yellow
      // fill) goes too: an empty selection left it drawn until the next click (Andreas, Dec 11: the highlight "didn't even
      // go away with 'clear'"; test: 0 parts selected, 1 selection modifier).
      Scene!.ClearHighlight();
      Scene.ClearAllOutlines();
      Scene._selectionModifiers?.Clear();
      Scene.SetSelectedBodyParts(list);
      // An empty list too: highlighting is what rebuilds the selection layer (only the next part's highlight cleared it).
      Scene.HighlightBodyParts(list, _selectColor, false);
      Painter!.AdvancedModule?.OnPartsSelected(new BodyPartsSelectedMessage(Painter, list, false));
      Scene.SetBakerDirty();
      Painter.SetPreviewDirty();
      _allOn = null;
    }

    // Box select (Discord, Dec 10: "left click hold to click and drag a selection rectangle that then selects all pieces
    // within the rectangle, similar to unit select"): armed from the panel, the next left drag over the scene draws a
    // rectangle (a clear layer keeps the Painter from turning the model); on release every part facing the camera inside
    // it is selected, with Shift added to the selection. The right button cancels.
    internal static bool BoxArmed { get; private set; }
    static Vector2? _boxFrom;
    static bool _boxDown;

    internal static void ToggleBox()
    {
      BoxArmed = !BoxArmed;
      _boxFrom = null;
      StudioPanel.ShowBlocker(BoxArmed);
      StudioPanel.HideBox();
      StudioPanel.Say(BoxArmed ? "Drag a box over the model (Shift adds to the selection, right-click cancels)" : "Box select off");
    }

    /// <summary>Every frame while the Painter is open.</summary>
    internal static void Pointer(bool left, bool right, Vector2 at)
    {
      Pending();
      if (!BoxArmed)
      {
        _boxDown = left;
        return;
      }
      if (right)
      {
        BoxArmed = false;
        _boxFrom = null;
        StudioPanel.ShowBlocker(false);
        StudioPanel.HideBox();
        StudioPanel.Say("Box select cancelled");
        return;
      }
      if (left && !_boxDown && !StudioPanel.Over(at))
      {
        _boxFrom = at;
      }
      if (left && _boxFrom is { } from)
      {
        StudioPanel.ShowBox(from, at);
      }
      if (!left && _boxDown && _boxFrom is { } start)
      {
        _boxFrom = null;
        BoxArmed = false;
        StudioPanel.ShowBlocker(false);
        StudioPanel.HideBox();
        var r = Rect.MinMaxRect(Mathf.Min(start.x, at.x), Mathf.Min(start.y, at.y), Mathf.Max(start.x, at.x), Mathf.Max(start.y, at.y));
        StudioPanel.Say(r.width < 4 || r.height < 4 ? "The box was too small: press Box select and drag again" : SelectIn(r, Native.KeyHeld(0x10)));
      }
      _boxDown = left;
    }

    /// <summary>The parts mostly inside the screen rectangle, as seen: the unit is drawn into a small depth buffer over the
    /// whole view (a cell per 4 pixels or so), each cell keeping the part nearest the camera; a part is picked when at
    /// least 40 % of its visible cells are inside the box (Andreas, Dec 11: a box over the bolter also took the chest, the
    /// aquila behind it and the arm next to the barrel; every camera-facing triangle in the box counted, hidden or not).
    /// </summary>
    /// <summary>How much of a part's visible area must be inside the box (the dev bridge's boxshare).</summary>
    internal static float BoxShare = 0.4f;

    internal static string SelectIn(Rect r, bool add)
    {
      var cam = Cam;
      var model = Model;
      var scene = Scene;
      if (cam == null || model == null || scene == null || Painter == null)
      {
        return "Open the Painter first.";
      }
      var vp = cam.projectionMatrix * cam.worldToCameraMatrix;
      var m = new System.Numerics.Matrix4x4(vp.m00, vp.m10, vp.m20, vp.m30, vp.m01, vp.m11, vp.m21, vp.m31, vp.m02, vp.m12, vp.m22, vp.m32, vp.m03, vp.m13, vp.m23, vp.m33);
      // Screen pixels, as the box is given: the Painter's camera renders smaller than the screen (pixelWidth under
      // Screen.width), and its own pixels put the parts off the box (Dec 11 test).
      float w = Screen.width, h = Screen.height;
      var cell = Mathf.Max(2f, w / 640f);
      int gw = (int)(w / cell) + 1, gh = (int)(h / cell) + 1;
      var depth = new float[gw * gh];
      Array.Fill(depth, float.MaxValue);
      var owner = new int[gw * gh];
      Array.Fill(owner, -1);
      var eye = cam.transform.position;
      var camPos = new System.Numerics.Vector3(eye.x, eye.y, eye.z);
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        // Each mesh's parts from its own mask (God Machines' Titans: nine meshes, nine masks).
        var partOf = PartLookupFor(smr);
        var posed = new Mesh();
        try
        {
          smr.BakeMesh(posed, false);
          var tr = smr.transform;
          var q = tr.rotation;
          var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
          var p0 = tr.position;
          var origin = new System.Numerics.Vector3(p0.x, p0.y, p0.z);
          var src = posed.vertices;
          var nsrc = posed.normals;
          var usrc = posed.uv;
          var n = src.Length;
          if (nsrc == null || nsrc.Length != n || usrc == null || usrc.Length != n)
          {
            continue;
          }
          // Each vertex on screen (x, y in pixels) and its distance from the camera (w).
          var sv = new System.Numerics.Vector3[n];
          var nn = new System.Numerics.Vector3[n];
          var wv = new System.Numerics.Vector3[n];
          var uv = new Vector2[n];
          for (var i = 0; i < n; i++)
          {
            var a = src[i];
            var b = nsrc[i];
            var world = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(a.x, a.y, a.z), rot) + origin;
            wv[i] = world;
            nn[i] = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(b.x, b.y, b.z), rot);
            var clip = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(world, 1f), m);
            sv[i] = clip.W > 1e-5f
              ? new System.Numerics.Vector3((clip.X / clip.W * 0.5f + 0.5f) * w, (clip.Y / clip.W * 0.5f + 0.5f) * h, clip.W)
              : new System.Numerics.Vector3(float.NaN, float.NaN, -1f);
            uv[i] = usrc[i];
          }
          var tris = posed.triangles;
          for (var i = 0; i + 2 < tris.Length; i += 3)
          {
            int ia = tris[i], ib = tris[i + 1], ic = tris[i + 2];
            System.Numerics.Vector3 a = sv[ia], b = sv[ib], d = sv[ic];
            if (a.Z <= 0 || b.Z <= 0 || d.Z <= 0)
            {
              continue;
            }
            var centre = (wv[ia] + wv[ib] + wv[ic]) / 3f;
            if (System.Numerics.Vector3.Dot(nn[ia] + nn[ib] + nn[ic], camPos - centre) <= 0)
            {
              continue;
            }
            var area = (b.X - a.X) * (d.Y - a.Y) - (b.Y - a.Y) * (d.X - a.X);
            if (MathF.Abs(area) < 1e-6f)
            {
              continue;
            }
            // Parts the masks don't know still hide what's behind them.
            var id = partOf((uv[ia] + uv[ib] + uv[ic]) / 3f) is { } part ? part.x * 32 + part.y : -2;
            int x0 = Math.Max(0, (int)(MathF.Min(a.X, MathF.Min(b.X, d.X)) / cell)), x1 = Math.Min(gw - 1, (int)(MathF.Max(a.X, MathF.Max(b.X, d.X)) / cell));
            int y0 = Math.Max(0, (int)(MathF.Min(a.Y, MathF.Min(b.Y, d.Y)) / cell)), y1 = Math.Min(gh - 1, (int)(MathF.Max(a.Y, MathF.Max(b.Y, d.Y)) / cell));
            for (var y = y0; y <= y1; y++)
            {
              for (var x = x0; x <= x1; x++)
              {
                float px = (x + 0.5f) * cell, py = (y + 0.5f) * cell;
                var l1 = ((px - a.X) * (d.Y - a.Y) - (py - a.Y) * (d.X - a.X)) / area;
                var l2 = ((b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X)) / area;
                var l0 = 1f - l1 - l2;
                if (l0 < 0 || l1 < 0 || l2 < 0)
                {
                  continue;
                }
                var z = l0 * a.Z + l1 * b.Z + l2 * d.Z;
                var k = y * gw + x;
                if (z < depth[k])
                {
                  depth[k] = z;
                  owner[k] = id;
                }
              }
            }
          }
        }
        finally
        {
          UnityEngine.Object.Destroy(posed);
        }
      }
      var seen = new Dictionary<int, int>();
      var inBox = new Dictionary<int, int>();
      for (var y = 0; y < gh; y++)
      {
        for (var x = 0; x < gw; x++)
        {
          var id = owner[y * gw + x];
          if (id < 0)
          {
            continue;
          }
          seen[id] = seen.GetValueOrDefault(id) + 1;
          float px = (x + 0.5f) * cell, py = (y + 0.5f) * cell;
          if (px >= r.xMin && px <= r.xMax && py >= r.yMin && py <= r.yMax)
          {
            inBox[id] = inBox.GetValueOrDefault(id) + 1;
          }
        }
      }
      var found = new HashSet<Vector2Int>();
      foreach (var (id, count) in inBox)
      {
        if (count >= BoxShare * seen[id])
        {
          found.Add(new Vector2Int(id / 32, id % 32));
        }
      }
      Plugin.Logger.LogInfo("Box select: " + string.Join(", ", inBox.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key / 32}/{kv.Key % 32} {kv.Value}/{seen[kv.Key]}")));
      if (found.Count == 0)
      {
        return "No parts mostly inside the box";
      }
      var selection = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      if (add && scene.GetSelectedBodyParts() is { } current)
      {
        for (var i = 0; i < current.Count; i++)
        {
          found.Add(current[i]);
        }
      }
      foreach (var k in found)
      {
        selection.Add(k);
      }
      Select(selection);
      Kept.Clear();
      foreach (var k in found)
      {
        Kept.Add(k);
      }
      return $"Selected {selection.Count} part{(selection.Count == 1 ? "" : "s")} in the box";
    }

    // The parts of the unit's own masks (every part of each mask texture), per unit on show.
    static Transform? _nativeFor;
    static HashSet<Vector2Int> _native = new();

    static bool NativeHas(Vector2Int p)
    {
      if (Model == null)
      {
        return false;
      }
      if (_nativeFor != Model)
      {
        _nativeFor = Model;
        _native = new HashSet<Vector2Int>(ModelDatas().SelectMany(Of));
      }
      return _native.Contains(p);
    }

    /// <summary>The parts the meshes on show use: the mask under each whole triangle (its corners and centre alone missed
    /// small parts inside large faces, Dec 28); and the Armoury's pieces on the unit (their own parts).</summary>
    static HashSet<Vector2Int> OnModel()
    {
      var pieces = ArmouryPieces.OnModel();
      var keys = new HashSet<Vector2Int>();
      // The masks looked up once per mesh (PartAt looked them up for every corner: on the Knight Castellan that hung the
      // game, Dec 11), each mesh on its own mask.
      foreach (var c in Model!.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        var masks = MasksOf(ModelDatasOf(smr.sharedMesh.name.Replace(" Instance", "")));
        var seen = new bool[32 * 32];
        var mesh = new Mesh();
        try
        {
          smr.BakeMesh(mesh, false);
          var uv = mesh.uv;
          var tris = mesh.triangles;
          if (uv == null || tris == null || uv.Length == 0)
          {
            continue;
          }
          var u = new Vector2[uv.Length];
          for (var i = 0; i < u.Length; i++)
          {
            u[i] = uv[i];
          }
          for (var t = 0; t + 2 < tris.Length; t += 3)
          {
            Vector2 a = u[tris[t]], b = u[tris[t + 1]], d = u[tris[t + 2]];
            Under(masks, a, b, d, seen);
          }
          for (var i = 0; i < seen.Length; i++)
          {
            if (seen[i])
            {
              keys.Add(new Vector2Int(i / 32, i % 32));
            }
          }
        }
        finally
        {
          UnityEngine.Object.Destroy(mesh);
        }
      }
      foreach (var p in pieces)
      {
        keys.Add(p);
      }
      return keys;
    }

    /// <summary>Marks the parts (body * 32 + material) under a UV triangle: every texel whose centre is inside, and the
    /// ones at its corners and centre (a triangle thinner than a texel has no centre inside).</summary>
    static void Under(List<(byte[] Raw, int W, int H)> masks, Vector2 a, Vector2 b, Vector2 c, bool[] seen)
    {
      if (masks.Count == 0)
      {
        return;
      }
      void At(float u, float v)
      {
        foreach (var m in masks)
        {
          var x = Mathf.Clamp((int)((u - Mathf.Floor(u)) * m.W), 0, m.W - 1);
          var y = Mathf.Clamp((int)((v - Mathf.Floor(v)) * m.H), 0, m.H - 1);
          var o = (y * m.W + x) * 4;
          if (o + 3 < m.Raw.Length && m.Raw[o + 3] >= 128)
          {
            seen[(m.Raw[o] * 31 + 127) / 255 * 32 + (m.Raw[o + 1] * 31 + 127) / 255] = true;
            return;
          }
        }
      }
      At(a.x, a.y);
      At(b.x, b.y);
      At(c.x, c.y);
      At((a.x + b.x + c.x) / 3f, (a.y + b.y + c.y) / 3f);
      int w = masks[0].W, h = masks[0].H;
      float ax = a.x * w, ay = a.y * h, bx = b.x * w, by = b.y * h, cx = c.x * w, cy = c.y * h;
      var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
      int x0 = (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))), x1 = (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx)));
      int y0 = (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))), y1 = (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy)));
      // Broken UVs (over several textures at once) keep the four points above.
      if (area == 0f || x1 - x0 > w || y1 - y0 > h)
      {
        return;
      }
      var s = area > 0f ? 1f : -1f;
      for (var y = y0; y < y1; y++)
      {
        for (var x = x0; x < x1; x++)
        {
          float px = x + 0.5f, py = y + 0.5f;
          if (s * ((bx - ax) * (py - ay) - (by - ay) * (px - ax)) >= 0f && s * ((cx - bx) * (py - by) - (cy - by) * (px - bx)) >= 0f
            && s * ((ax - cx) * (py - cy) - (ay - cy) * (px - cx)) >= 0f)
          {
            At(px / w, py / h);
          }
        }
      }
    }

    /// <summary>A baker's model data belongs to the model on show.</summary>
    internal static bool OnShow(ArmyPainterModelData? md) => md != null && !md.WasCollected && ModelDatas().Any(m => m.Pointer == md.Pointer);

    /// <summary>The LOD0 model data of the unit on show: the Painter's bakers whose mesh a renderer of the model uses.</summary>
    static IEnumerable<ArmyPainterModelData> ModelDatas()
    {
      var meshes = new HashSet<string>();
      foreach (var c in Model!.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
      {
        var r = c.Cast<Renderer>();
        var mesh = r.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? r.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh != null)
        {
          meshes.Add(mesh.name.Replace(" Instance", ""));
        }
      }
      var list = Scene?._bakers;
      var found = new List<ArmyPainterModelData>();
      var lod0 = new List<ArmyPainterModelData>();
      var all = new List<ArmyPainterModelData>();
      for (var i = 0; list != null && i < list.Count; i++)
      {
        var md = list[i]?._modelData;
        if (md == null || md.WasCollected)
        {
          continue;
        }
        all.Add(md);
        // Mod models name their data their own way (God Machines' Titan: forge_apdata, forge_apdata_1 ..., Dec 10).
        if (md.name?.EndsWith("_LOD0") == true)
        {
          lod0.Add(md);
        }
        if (md.SourceMesh is { } m && meshes.Contains(m.name))
        {
          found.Add(md);
        }
      }
      // Meshes named differently from their model data: the LOD0 bakers of the unit's archetype, else every baker of
      // the Painter's unit on show.
      if (found.Count == 0)
      {
        var archetype = Scene?._archetype?.Identifier ?? "";
        found.AddRange(lod0.Where(md => archetype != "" && md.name.StartsWith(archetype + "_")));
      }
      if (found.Count == 0)
      {
        found.AddRange(all);
      }
      return found.Distinct().ToList();
    }

    // Region masks as read (RGBA32 bytes and width, height), for PartAt.
    static readonly Dictionary<string, (byte[] Raw, int W, int H)> Masks = new();

    /// <summary>The body part bits and material type bits of every part the unit's LOD0 model has.</summary>
    internal static (int Bodies, int Materials) PresentBits()
    {
      int bodies = 0, materials = 0;
      foreach (var md in ModelDatas())
      {
        foreach (var k in Of(md))
        {
          bodies |= 1 << k.x;
          materials |= 1 << k.y;
        }
      }
      return (bodies, materials);
    }

    /// <summary>For the dev bridge: how clean each part mask of the unit on show is (ids, single-texel specks, texels of
    /// no part), to compare mod models with the game's.</summary>
    internal static string DescribeMasks()
    {
      var lines = new List<string>();
      foreach (var md in ModelDatas())
      {
        Of(md);
        if (!Masks.TryGetValue(md.name, out var m))
        {
          lines.Add($"{md.name}: no mask");
          continue;
        }
        int Id(int x, int y)
        {
          var o = (y * m.W + x) * 4;
          return m.Raw[o + 3] < 128 ? -1 : ((m.Raw[o] * 31 + 127) / 255) * 32 + (m.Raw[o + 1] * 31 + 127) / 255;
        }
        long covered = 0, specks = 0, changes = 0, none = 0;
        var ids = new HashSet<int>();
        for (var y = 1; y < m.H - 1; y++)
        {
          for (var x = 1; x < m.W - 1; x++)
          {
            var c = Id(x, y);
            if (c < 0)
            {
              continue;
            }
            covered++;
            ids.Add(c);
            if (c == 0)
            {
              none++;
            }
            var r = Id(x + 1, y);
            if (r >= 0 && r != c)
            {
              changes++;
            }
            if (c != Id(x - 1, y) && c != r && c != Id(x, y - 1) && c != Id(x, y + 1))
            {
              specks++;
            }
          }
        }
        var tex = md.RegionMaskTexture;
        lines.Add($"{md.name} ({md.GetInstanceID()}, mask {tex?.name}): {m.W}x{m.H} {tex?.graphicsFormat} {tex?.filterMode}, covered {100.0 * covered / Math.Max(1, (long)m.W * m.H):0.0}%, {ids.Count} ids, "
          + $"id changes per 1000 texels {1000.0 * changes / Math.Max(1, covered):0.0}, single-texel specks {specks}, part 0/0 {100.0 * none / Math.Max(1, covered):0.0}%");
      }
      return lines.Count == 0 ? "no part masks" : string.Join("\n", lines);
    }

    /// <summary>The part (the region mask's two indices) at a UV of the unit's LOD0 model.</summary>
    /// <summary>PartAt for many points at once: the unit's masks are looked up a single time.</summary>
    /// <summary>Dev: each renderer of the unit on show, its mesh and the model data (mask) its parts are read from.</summary>
    internal static string DescribeMeshMasks()
    {
      if (Model == null)
      {
        return "Open the Painter first.";
      }
      var lines = new List<string>();
      var all = ModelDatas().ToList();
      lines.Add($"{all.Count} model data: " + string.Join(", ", all.Select(md => $"{md.name} (mesh {md.SourceMesh?.name}, mask {md.RegionMaskTexture?.name})")));
      foreach (var c in Model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
      {
        var r = c.Cast<Renderer>();
        var mesh = (r.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? r.GetComponent<MeshFilter>()?.sharedMesh)?.name?.Replace(" Instance", "");
        if (mesh == null)
        {
          continue;
        }
        var own = ModelDatasOf(mesh);
        lines.Add($"  {r.name} ({r.GetIl2CppType().Name}, enabled {r.enabled}): mesh {mesh} -> {(own.Count == all.Count && all.Count > 1 ? "all (no match)" : string.Join(", ", own.Select(md => md.name)))}");
      }
      return string.Join("\n", lines);
    }

    /// <summary>PartLookup for one renderer's mesh.</summary>
    internal static Func<Vector2, Vector2Int?> PartLookupFor(Renderer r) =>
      PartLookup((r.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? r.GetComponent<MeshFilter>()?.sharedMesh)?.name?.Replace(" Instance", ""));

    internal static Func<Vector2, Vector2Int?> PartLookup(string? mesh = null) => PartLookupIn(ModelDatasOf(mesh));

    internal static Func<Vector2, Vector2Int?> PartLookupOf(ArmyPainterModelData md) => PartLookupIn(new[] { md });

    static List<(byte[] Raw, int W, int H)> MasksOf(IEnumerable<ArmyPainterModelData> datas)
    {
      var masks = new List<(byte[] Raw, int W, int H)>();
      foreach (var md in datas)
      {
        Of(md);
        if (Masks.TryGetValue(md.name, out var m))
        {
          masks.Add(m);
        }
      }
      return masks;
    }

    static Func<Vector2, Vector2Int?> PartLookupIn(IEnumerable<ArmyPainterModelData> datas)
    {
      var masks = MasksOf(datas);
      return uv =>
      {
        foreach (var m in masks)
        {
          var x = Mathf.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * m.W), 0, m.W - 1);
          var y = Mathf.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * m.H), 0, m.H - 1);
          var o = (y * m.W + x) * 4;
          if (o + 3 < m.Raw.Length && m.Raw[o + 3] >= 128)
          {
            return new Vector2Int((m.Raw[o] * 31 + 127) / 255, (m.Raw[o + 1] * 31 + 127) / 255);
          }
        }
        return null;
      };
    }

    /// <summary>The model data of one mesh (a hit's), when a baker has it: a unit of several meshes with masks of their
    /// own (God Machines' Titans: nine) has other parts at the same UV in the other masks, and the first mask with a part
    /// there gave the wrong one (a new decal kept to that part didn't show, Dec 16 test). Else every model data.</summary>
    static List<ArmyPainterModelData> ModelDatasOf(string? mesh)
    {
      var all = ModelDatas().ToList();
      if (!string.IsNullOrEmpty(mesh))
      {
        var own = all.Where(md => md.SourceMesh is { } m && m.name.Replace(" Instance", "") == mesh).ToList();
        if (own.Count > 0)
        {
          return own;
        }
      }
      return all;
    }

    internal static Vector2Int? PartAt(Vector2 uv, string? mesh = null)
    {
      foreach (var md in ModelDatasOf(mesh))
      {
        Of(md);
        if (Masks.TryGetValue(md.name, out var m))
        {
          var x = Mathf.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * m.W), 0, m.W - 1);
          var y = Mathf.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * m.H), 0, m.H - 1);
          var o = (y * m.W + x) * 4;
          if (o + 3 < m.Raw.Length && m.Raw[o + 3] >= 128)
          {
            return new Vector2Int((m.Raw[o] * 31 + 127) / 255, (m.Raw[o + 1] * 31 + 127) / 255);
          }
        }
      }
      return null;
    }

    static List<Vector2Int> Of(ArmyPainterModelData md)
    {
      var tex = md.RegionMaskTexture;
      if (tex == null)
      {
        return new List<Vector2Int>();
      }
      // By mask, not by model: cleaned or split masks replace the game's (MaskClean, AutoParts).
      return OfMask(md.name + ":" + tex.Pointer, tex, md.name);
    }

    /// <summary>The parts in a mask, read once; with a name, its texels are kept for PartAt under it.</summary>
    static List<Vector2Int> OfMask(string key, Texture2D tex, string? name)
    {
      if (Cache.TryGetValue(key, out var parts))
      {
        return parts;
      }
      parts = new List<Vector2Int>();
      // The mask may not be readable: through a render target of its own size (linear, the indices are data).
      var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      try
      {
        Graphics.Blit(tex, rt);
        RenderTexture.active = rt;
        var read = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, true);
        read.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0, false);
        read.Apply(false);
        var copy = MaskClean.Bytes(read.GetRawTextureData());
        var raw = copy;
        if (name != null)
        {
          Masks[name] = (copy, tex.width, tex.height);
        }
        var seen = new bool[32 * 32];
        for (var o = 0; o + 3 < raw.Length; o += 4)
        {
          if (raw[o + 3] < 128)
          {
            continue;
          }
          var x = (raw[o] * 31 + 127) / 255;
          var y = (raw[o + 1] * 31 + 127) / 255;
          seen[x * 32 + y] = true;
        }
        UnityEngine.Object.Destroy(read);
        for (var i = 0; i < seen.Length; i++)
        {
          if (seen[i])
          {
            parts.Add(new Vector2Int(i / 32, i % 32));
          }
        }
      }
      finally
      {
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
      }
      Cache[key] = parts;
      Plugin.Logger.LogInfo($"Select all: {parts.Count} parts in {key} ({tex.width}x{tex.height})");
      return parts;
    }
  }
}
