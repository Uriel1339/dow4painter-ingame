using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Moving, resizing, turning and hiding the decals the game already puts on a unit (Andreas, Dec 8: "resizing and
  /// re-positioning decals as well as turning them on/off... not about adding new decals"). The scheme keeps each unit
  /// type's decal places (ArmyPainterSchemeData.DecalValues -> ArmyPainterArchetypeDecalData._decalTargets: position,
  /// scale, rotation, bend) next to the game's defaults (BaseDecalValues); the Painter's UI only picks the decal and its
  /// colours. Changes go into the scheme on show, so they're saved with it like any other edit.
  /// </summary>
  internal static class Decals
  {
    /// <summary>The scheme on show's decal places for the unit on show (empty when there are none).</summary>
    /// <summary>The scheme being edited (the Painter renders from it; the selected preset is the saved original, Dec 9 test).</summary>
    static ArmyPainterSchemeData? Working => Painter?._workingScheme;

    static (ArmyPainterArchetypeDecalData? Data, Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget>? Targets) Current()
    {
      var values = Working?.DecalValues;
      var archetype = Scene?._archetype?.Identifier;
      if (values == null || string.IsNullOrEmpty(archetype) || !values.TryGetArchetypeDecalData(archetype, out var data) || data == null)
      {
        return (null, null);
      }
      return (data, data._decalTargets?.Writable);
    }

    internal static Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget>? Places() => Current().Targets;

    /// <summary>
    /// A unit type's decal places in the scheme, an empty list made when the scheme has none for it (Dan [RC], Dec 15: "is
    /// there a way you can make chaplains and librarians accept decals?"). The armies' configs give some units no decal
    /// places (the Chaplain and the Librarian), so the scheme keeps no list for them and the Studio couldn't add one.
    /// </summary>
    internal static Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget>? EnsureData(ArmyPainterSchemeDecalValues values, string archetype)
    {
      if (values.TryGetArchetypeDecalData(archetype, out var have) && have?._decalTargets?.Writable is { } list)
      {
        return list;
      }
      if (values._archetypeDecalTargets is not { } byUnit || string.IsNullOrEmpty(archetype))
      {
        return null;
      }
      var data = have ?? new ArmyPainterArchetypeDecalData();
      if (data._decalTargets?.Writable == null)
      {
        data.SetupData(new Il2CppSystem.Collections.Generic.List<ArmyPainterDecalTarget>());
      }
      byUnit[archetype] = data;
      Plugin.Logger.LogInfo($"Decals: {archetype} had no decal places in this scheme; it has a list of its own now");
      return data._decalTargets?.Writable;
    }

    /// <summary>Size and turn steps of the panel's buttons (Shift: bigger; Ctrl: a turn of 1 degree, Andreas, Dec 12:
    /// "-1 and +1 rotation ... for fine adjustments").</summary>
    internal static float SizeStep => Native.KeyHeld(0x10) ? 1.25f : 1.05f;
    internal static float TurnStep => Native.KeyHeld(0x11) ? 1f : Native.KeyHeld(0x10) ? 15f : 5f;

    /// <summary>The section's two lines of help, or why it can't be used.</summary>
    internal static string Hint => AddBlocked is { Length: > 0 } why ? why
      : "Pick a decal with < > or in the Painter's decal slots (a gold ring marks it). Drag the ring over the model to move it, "
        + "the wheel on it resizes (Ring: off hides it). Shift: bigger steps, Ctrl: turns of 1°. In/Out if it looks cut off. Save the scheme to keep changes.";

    // The game's symbols the scheme's army can pick (icons and images), for Symbol.
    static List<ArmyPainterPickableDecalDefinition>? _symbols;
    static string _symbolsArmy = "";

    // Whose symbols the Studio lists: null = the scheme's own army (Dan [RC], Dec 15: decals of the other factions;
    // Andreas: "some sort of sub-filter by faction or else that decal list is going to be very looooooong"). Another
    // army's symbol goes on a type of the decal's own (DoW4PSym_), which the mod leaves out of what other players get.
    internal static KingArt.BattleLib.Config.Faction? SymbolArmy;

    static readonly KingArt.BattleLib.Config.Faction[] SymbolArmies =
    {
      KingArt.BattleLib.Config.Faction.SpaceMarine,
      KingArt.BattleLib.Config.Faction.Ork,
      KingArt.BattleLib.Config.Faction.Necron,
      KingArt.BattleLib.Config.Faction.AdeptusMechanicus,
      KingArt.BattleLib.Config.Faction.ImperialGuard,
    };

    static KingArt.BattleLib.Config.Faction? _symbolArmyOf;

    /// <summary>The army whose symbols are listed; back to the scheme's own when a scheme of another army is opened.</summary>
    internal static KingArt.BattleLib.Config.Faction ShownArmy
    {
      get
      {
        var own = Working?.Faction ?? KingArt.BattleLib.Config.Faction.SpaceMarine;
        if (_symbolArmyOf != own)
        {
          _symbolArmyOf = own;
          SymbolArmy = null;
        }
        return SymbolArmy ?? own;
      }
    }

    static string ArmyWord(KingArt.BattleLib.Config.Faction f) => f switch
    {
      KingArt.BattleLib.Config.Faction.SpaceMarine => "Space Marines",
      KingArt.BattleLib.Config.Faction.Ork => "Orks",
      KingArt.BattleLib.Config.Faction.Necron => "Necrons",
      KingArt.BattleLib.Config.Faction.AdeptusMechanicus => "Adeptus Mechanicus",
      KingArt.BattleLib.Config.Faction.ImperialGuard => "Imperial Guard",
      _ => f.ToString(),
    };

    /// <summary>The panel's faction filter line.</summary>
    internal static string SymbolArmyText => Working is not { } w ? "" : ShownArmy == w.Faction
      ? $"Symbols of: {ArmyWord(w.Faction)} (this army)" : $"Symbols of: {ArmyWord(ShownArmy)} ({Symbols().Count})";

    /// <summary>The next or previous army with symbols in the filter (the scheme's own army first).</summary>
    internal static string SymbolArmyBy(int by)
    {
      if (Working is not { } w)
      {
        return "Open the Painter first.";
      }
      var order = new List<KingArt.BattleLib.Config.Faction> { w.Faction };
      order.AddRange(SymbolArmies.Where(f => f != w.Faction));
      var at = order.IndexOf(ShownArmy);
      for (var step = 0; step < order.Count; step++)
      {
        at = ((at + by) % order.Count + order.Count) % order.Count;
        SymbolArmy = order[at] == w.Faction ? null : order[at];
        if (Symbols().Count > 0)
        {
          break;
        }
      }
      return SymbolArmyText;
    }

    /// <summary>The first army a pickable decal is for, as a word ("" for none).</summary>
    static string ArmyOfFlags(KingArt.BattleLib.Config.FactionFlags flags)
    {
      foreach (var f in SymbolArmies)
      {
        if ((flags & FlagOf(f)) != 0)
        {
          return ArmyWord(f);
        }
      }
      return "";
    }

    static KingArt.BattleLib.Config.FactionFlags FlagOf(KingArt.BattleLib.Config.Faction f) => f switch
    {
      KingArt.BattleLib.Config.Faction.SpaceMarine => KingArt.BattleLib.Config.FactionFlags.SpaceMarine,
      KingArt.BattleLib.Config.Faction.Ork => KingArt.BattleLib.Config.FactionFlags.Ork,
      KingArt.BattleLib.Config.Faction.Necron => KingArt.BattleLib.Config.FactionFlags.Necron,
      KingArt.BattleLib.Config.Faction.AdeptusMechanicus => KingArt.BattleLib.Config.FactionFlags.AdeptusMechanicus,
      KingArt.BattleLib.Config.Faction.ImperialGuard => KingArt.BattleLib.Config.FactionFlags.ImperialGuard,
      _ => (KingArt.BattleLib.Config.FactionFlags)0,
    };

    /// <summary>The picked decal's cell in the symbol grid: its index, -1 for the army's own, -2 for a symbol of another
    /// army's list than the one shown (no cell lit).</summary>
    internal static int PickedGridCell =>
      At(Picked) is not { } t ? -1 : OwnSymbol(t) is not { } own ? -1 : Symbols().FindIndex(d => d.Identifier == own) is var i && i >= 0 ? i : -2;

    internal static List<ArmyPainterPickableDecalDefinition> Symbols()
    {
      var w = Working;
      var svc = Painter?.ArmyPainterSchemeService;
      if (w == null || svc == null)
      {
        return new();
      }
      var faction = ShownArmy;
      var key = faction.ToString();
      if (_symbols != null && _symbolsArmy == key)
      {
        return _symbols;
      }
      var result = new List<ArmyPainterPickableDecalDefinition>();
      var seen = new HashSet<string>();
      foreach (var type in new[] { DecalIconType.Icons, DecalIconType.Images, DecalIconType.Tilable })
      {
        var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterPickableDecalDefinition>();
        svc.GetPreDefinedDecals(faction, type, list);
        for (var i = 0; i < list.Count; i++)
        {
          var d = list[i];
          if (d != null && !string.IsNullOrEmpty(d.TexturePattern) && seen.Add(d.TexturePattern))
          {
            result.Add(d);
          }
        }
      }
      // The faction's decals the game keeps out of its lists (Dan [RC], Dec 10: a chapter's shield heraldry "and the dark
      // angels variant should also appear somewhere"): every pickable decal its faction may use, hidden ones too.
      var flag = FlagOf(faction);
      var hidden = 0;
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterPickableDecalDefinition>()))
      {
        var d = o.Cast<ArmyPainterPickableDecalDefinition>();
        if (flag != 0 && (d.AllowedFactions & flag) != 0 && !string.IsNullOrEmpty(d.TexturePattern) && seen.Add(d.TexturePattern))
        {
          result.Add(d);
          hidden++;
        }
      }
      if (hidden > 0)
      {
        Plugin.Logger.LogInfo($"Decals: {hidden} more symbols the Painter doesn't list for {key}");
      }
      _symbols = result;
      _symbolsArmy = key;
      Plugin.Logger.LogInfo($"Decals: {result.Count} symbols for {key}");
      return result;
    }

    /// <summary>The stencil a place shows when no symbol is set on it: the game's own for that place ("" = its type's
    /// army-wide symbol).</summary>
    static string OriginalStencil(ArmyPainterSerializedDecalTarget t)
    {
      if (Before.TryGetValue(t.Pointer, out var b))
      {
        return b.Stencil;
      }
      if (t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
      {
        return "";
      }
      foreach (var (_, c) in ConfigTargets(Scene?._archetype?.Identifier ?? ""))
      {
        if (c.TargetIdentifier == t.TargetIdentifier)
        {
          return c.CustomDecalPattern ?? "";
        }
      }
      return t.CustomStencilPattern ?? "";
    }

    static string OriginalStencilUnsaved(ArmyPainterSerializedDecalTarget t)
    {
      if (t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
      {
        return "";
      }
      foreach (var (_, c) in ConfigTargets(Scene?._archetype?.Identifier ?? ""))
      {
        if (c.TargetIdentifier == t.TargetIdentifier)
        {
          return c.CustomDecalPattern ?? "";
        }
      }
      return t.CustomStencilPattern ?? "";
    }

    /// <summary>The next or previous symbol for a decal; before the first comes the army's own (its type's symbol).</summary>
    internal static void SymbolBy(int index, int by)
    {
      if (At(index) is not { } t)
      {
        return;
      }
      var n = Symbols().Count + 1;
      SetSymbol(index, ((PickedSymbol(t) + 1 + by) % n + n) % n - 1);
    }

    /// <summary>The picked decal's symbol as an index into Symbols() (-1: the army's own).</summary>
    internal static int PickedSymbol() => At(Picked) is { } t ? PickedSymbol(t) : -1;

    static int PickedSymbol(ArmyPainterSerializedDecalTarget t) =>
      OwnSymbol(t) is { } own ? Symbols().FindIndex(d => d.Identifier == own) : -1;

    /// <summary>A decal shows Symbols()[symbol], or its army's own for -1 (the symbol grid, Symbol < >).</summary>
    internal static void SetSymbol(int index, int symbol)
    {
      if (Blocked != "" || Changing(index) is not { } t)
      {
        return;
      }
      var list = Symbols();
      var next = symbol >= 0 && symbol < list.Count ? symbol : -1;
      if (next < 0)
      {
        var own = t.DecalStyleIdentifier;
        t.DecalStyleIdentifier = OriginalStyle(t);
        t.CustomStencilPattern = OriginalStencil(t);
        if (own.StartsWith(SymbolPrefix) && Working?.DecalValues is { } v && v._definedDecals is { } defined && UseCount(v, own) == 0)
        {
          defined.Remove(own);
        }
      }
      else if (Working?.DecalValues is { } values && OwnTypeFor(values, t, Scene?._archetype?.Identifier ?? "", list[next].Identifier) is { } style)
      {
        // Army-wide types draw their pickable decal and ignore a place's stencil; battle role types take the place's
        // stencil but their colours per slot (a new place stayed invisible). So the decal gets its own copy of the
        // scheme's army-wide type with that pickable decal (Dec 9 tests), which the Painter lists as a slot of the
        // current model, with its symbol grid and colours (Dec 10).
        t.DecalStyleIdentifier = style;
        t.CustomStencilPattern = "";
        // Another army's symbol: its picture lives in that army's library (red squares, Dec 16).
        SymbolLibrary.Share(false);
      }
      Rebake();
      DecalStore.RefreshSlots();
    }

    /// <summary>The picked decal gets colours of its own (Dan [RC], Dec 10: "any way we can make the colors not army-wide?
    /// so i can paint the pod decal white"): it keeps the symbol it shows but on a type of its own, which the Painter
    /// lists as its own slot (Army-wide decals tab, Current model decal slots) with colour pickers.</summary>
    internal static string OwnColours()
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      if (Working?.DecalValues is not { } values || values._definedDecals is not { } defined)
      {
        return "Edit or create an advanced user scheme first";
      }
      if (t.DecalStyleIdentifier.StartsWith(SymbolPrefix))
      {
        // A type shared with other decals (the link Dan [RC] saw, Dec 15) is copied for this one first.
        var was = t.DecalStyleIdentifier;
        if (Unshared(values, t, Scene?._archetype?.Identifier ?? "", out var others) is { } mine && others > 0)
        {
          DecalStore.MarkOwnColours(Working?.Identifier, mine);
          Rebake();
          DecalStore.RefreshSlots();
          return $"Unlinked: this decal shared its symbol and colours with {others} other decal(s); now it has its own (set them in its slot in the Painter)";
        }
        // Its own type, set to follow the army decal's colours (pasted from an army decal, or "Back to the army decal's
        // colours"): it keeps its own colours from now on (Dan [RC], Dec 22: the button said "already" and the save put
        // the army decal's colours back).
        if (was == t.DecalStyleIdentifier && others == 0 && defined.TryGetValue(was, out var mine2) && mine2 != null
          && !DecalStore.OwnColoursOf(Working?.Identifier, was, mine2.PickableDecalId))
        {
          DecalStore.MarkOwnColours(Working?.Identifier, was);
          if (Working is { } w && Scene?._archetype?.Identifier is { Length: > 0 } archetype)
          {
            DecalStore.Touch(w, archetype);
          }
          DecalStore.RefreshSlots();
          Plugin.Logger.LogInfo($"Decals: {t.TargetIdentifier} ({was}) keeps colours of its own now (it followed the army decal's)");
          return "This decal keeps its own colours now: set them in its slot in the Painter's Army-wide decals tab";
        }
        return was == t.DecalStyleIdentifier && others == 0
          ? "This decal has its own colours already: set them in its slot in the Painter's Army-wide decals tab"
          : "This decal's type can't take colours of its own";
      }
      defined.TryGetValue(t.DecalStyleIdentifier, out var style);
      var pickable = style?.PickableDecalId;
      var pattern = !string.IsNullOrEmpty(t.CustomStencilPattern) ? t.CustomStencilPattern : style?.CustomDecalPattern;
      if (string.IsNullOrEmpty(pickable) && !string.IsNullOrEmpty(pattern))
      {
        pickable = PickableOf(pattern!)?.Identifier;
      }
      if (string.IsNullOrEmpty(pickable) || OwnStyle(values, UniqueKey(values, t.TargetIdentifier, t), pickable) is not { } key)
      {
        return "This decal's type can't take colours of its own";
      }
      if (style != null && defined.TryGetValue(key, out var own) && own != null)
      {
        // Its colours so far as the start.
        own.ColorOverrideMask = style.ColorOverrideMask;
        own.OverrideColors = style.OverrideColors;
        own.AdvancedOverride = style.AdvancedOverride;
        own.AllowEdit = true;
      }
      t.DecalStyleIdentifier = key;
      t.CustomStencilPattern = "";
      DecalStore.MarkOwnColours(Working?.Identifier, key);
      Rebake();
      DecalStore.RefreshSlots();
      return "This decal has its own colours now: pick its slot in the Painter's Army-wide decals tab and set them there";
    }

    /// <summary>A place of the scheme still uses the type (any unit: a type used on another unit was removed while that
    /// unit's decal still named it).</summary>
    static bool UsedElsewhere(string style) => Working?.DecalValues is not { } v || UseCount(v, style) > 0;

    /// <summary>Places of the scheme (every unit type) using a decal type, <paramref name="except"/> left out.</summary>
    internal static int UseCount(ArmyPainterSchemeDecalValues values, string style, ArmyPainterSerializedDecalTarget? except = null)
    {
      var n = 0;
      if (values._archetypeDecalTargets is not { } byUnit)
      {
        return 0;
      }
      foreach (var kv in byUnit)
      {
        var list = kv.Value?._decalTargets?.Writable;
        for (var i = 0; list != null && i < list.Count; i++)
        {
          var t = list[i];
          if (t != null && t.DecalStyleIdentifier == style && (except == null || t.Pointer != except.Pointer))
          {
            n++;
          }
        }
      }
      return n;
    }

    /// <summary>
    /// An id for a place's own type that no other place of the scheme uses (Dan [RC], Dec 15: "somehow some decals linked
    /// together"). Own types were named after the place alone ("DoW4PSym_FreeSlot1"), so the first free decal of every
    /// unit, the game's chapter icon place on every unit, a mirrored copy and the copies on other units shared one type:
    /// one symbol and one set of colours, and as the scheme loaded each unit's record overwrote the others' colours. Now
    /// the place's name, else that name with _2, _3 ... while another place, the scheme or its record has it.
    /// </summary>
    internal static string UniqueKey(ArmyPainterSchemeDecalValues values, string target, ArmyPainterSerializedDecalTarget? t = null)
    {
      var root = StyleKey(target);
      if (root.Length > 58)
      {
        root = root[..58];
      }
      var schemeId = DecalStore.SchemeIdOf(values) ?? Working?.Identifier;
      var defined = values._definedDecals;
      for (var n = 1; n < 10000; n++)
      {
        var key = n == 1 ? root : root + "_" + n;
        if (t != null && t.DecalStyleIdentifier == key)
        {
          if (UseCount(values, key, t) == 0)
          {
            return key;
          }
          continue;
        }
        if ((defined == null || !defined.ContainsKey(key)) && UseCount(values, key) == 0 && !DecalStore.Recorded(schemeId, key))
        {
          return key;
        }
      }
      return root;
    }

    /// <summary>A copy of an own type under a new id for a place: its symbol, colours and own or army colour mark.</summary>
    internal static string? CopyOwnType(ArmyPainterSchemeDecalValues values, string from, string target, ArmyPainterSerializedDecalTarget? t = null)
    {
      if (!from.StartsWith(SymbolPrefix) || values._definedDecals is not { } defined || !defined.TryGetValue(from, out var source) || source == null)
      {
        return null;
      }
      var key = UniqueKey(values, target, t);
      var style = new SerializedBaseDecalStyle();
      style.CopyOther(source);
      style.Identifier = key;
      style.PickableDecalId = source.PickableDecalId;
      style.ColorOverrideMask = source.ColorOverrideMask;
      style.OverrideColors = source.OverrideColors;
      style.AdvancedOverride = source.AdvancedOverride;
      style.AllowEdit = true;
      defined[key] = style;
      DecalStore.CopyColourMark(DecalStore.SchemeIdOf(values) ?? Working?.Identifier, from, key, source.PickableDecalId);
      return key;
    }

    /// <summary>The place's own type, its own alone: a type it shares with other places is copied for it first (unlinked).
    /// <paramref name="others"/>: how many other places shared it. Null when the place has no type of its own.</summary>
    internal static string? Unshared(ArmyPainterSchemeDecalValues values, ArmyPainterSerializedDecalTarget t, string archetype, out int others)
    {
      var from = t.DecalStyleIdentifier;
      others = 0;
      if (from?.StartsWith(SymbolPrefix) != true)
      {
        return null;
      }
      others = UseCount(values, from, t);
      if (others == 0)
      {
        return from;
      }
      if (CopyOwnType(values, from, t.TargetIdentifier, t) is not { } key)
      {
        return null;
      }
      t.DecalStyleIdentifier = key;
      DecalStore.Restyled(Working, archetype, t.TargetIdentifier, from, key);
      Plugin.Logger.LogInfo($"Decals: {archetype} {t.TargetIdentifier} unlinked from {others} other decal(s) of {from}: its own type is {key}");
      return key;
    }

    /// <summary>The type a place shows a symbol with: its own type with that symbol (a linked type for every decal linked
    /// to it: Dan [RC], Dec 18, linked decals "count as the same"; Unlink separates one first), else a new own type.</summary>
    static string? OwnTypeFor(ArmyPainterSchemeDecalValues values, ArmyPainterSerializedDecalTarget t, string archetype, string pickableId)
    {
      if (MineOrNull(t) is { } mine && values._definedDecals is { } defined && defined.TryGetValue(mine, out var style) && style != null)
      {
        style.Identifier = mine;
        style.PickableDecalId = pickableId;
        return mine;
      }
      return OwnStyle(values, UniqueKey(values, t.TargetIdentifier, t), pickableId);
    }

    /// <summary>The place's own type (shared or not), null for a game type.</summary>
    static string? MineOrNull(ArmyPainterSerializedDecalTarget t) => t.DecalStyleIdentifier?.StartsWith(SymbolPrefix) == true ? t.DecalStyleIdentifier : null;

    /// <summary>How many other places of the scheme share the picked decal's own type (0: none, or the army's type);
    /// counted at most twice a second (the panel asks every frame).</summary>
    internal static int LinkedCount
    {
      get
      {
        if (Time.unscaledTime - _linkedAt < 0.5f)
        {
          return _linked;
        }
        _linkedAt = Time.unscaledTime;
        _linked = AddBlocked == "" && At(Picked) is { } t && t.DecalStyleIdentifier.StartsWith(SymbolPrefix) && Working?.DecalValues is { } v
          ? UseCount(v, t.DecalStyleIdentifier, t) : 0;
        return _linked;
      }
    }

    static float _linkedAt = -100;
    static int _linked;

    /// <summary>The picked decal off a shared own type (Dan [RC], Dec 15: "also unlink, since somehow some decals linked
    /// together"): it keeps its symbol and colours, and a change to them no longer reaches the others.</summary>
    internal static string Unlink()
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      if (Working?.DecalValues is not { } values)
      {
        return "Edit or create an advanced user scheme first";
      }
      if (!t.DecalStyleIdentifier.StartsWith(SymbolPrefix))
      {
        return "This decal uses the army decal (its colours are the army's): \"Give this decal its own colours\" separates it";
      }
      if (UseCount(values, t.DecalStyleIdentifier, t) == 0)
      {
        return "This decal isn't linked to another one";
      }
      Snapshot();
      if (Unshared(values, t, Scene?._archetype?.Identifier ?? "", out var others) == null || others == 0)
      {
        return "This decal isn't linked to another one";
      }
      Rebake();
      DecalStore.RefreshSlots();
      return $"Unlinked from {others} other decal(s): it keeps its symbol and colours, changes to it stay on it";
    }

    /// <summary>Every decal of the scheme (all units) with a type of its own that others share gets its own copy.</summary>
    internal static string UnlinkAll()
    {
      if (AddBlocked != "" || Working is not { } w || w.DecalValues is not { } values || values._archetypeDecalTargets is not { } byUnit)
      {
        return AddBlocked != "" ? AddBlocked : "Edit or create an advanced user scheme first";
      }
      Snapshot(true);
      var seen = new HashSet<string>();
      var n = 0;
      var units = new HashSet<string>();
      var keys = new List<string>();
      foreach (var kv in byUnit)
      {
        keys.Add(kv.Key);
      }
      foreach (var archetype in keys)
      {
        if (!byUnit.TryGetValue(archetype, out var data) || data?._decalTargets?.Writable is not { } list)
        {
          continue;
        }
        for (var i = 0; i < list.Count; i++)
        {
          var t = list[i];
          var style = t?.DecalStyleIdentifier;
          // The first place of each shared type keeps it; the others get copies.
          if (t == null || style?.StartsWith(SymbolPrefix) != true || seen.Add(style))
          {
            continue;
          }
          if (Unshared(values, t, archetype, out var others) != null && others > 0)
          {
            n++;
            units.Add(archetype);
          }
        }
      }
      if (n == 0)
      {
        return "No linked decals in this scheme";
      }
      Rebake();
      DecalStore.RefreshSlots();
      return $"Unlinked {n} decal(s) on {units.Count} unit(s) ({UnitNames(units)}); save the scheme to keep it";
    }

    // Copy and paste (Dan [RC], Dec 15: seven cross pattée decals, each with colours of its own to set one by one;
    // Andreas: "allow to copy-paste, because chances are you still will need individual colors"): the copied decal's
    // symbol and colours, pasted on the picked decal or on every decal of the scheme that shows the same symbol.
    // Style and Scheme: the copied decal's type and scheme, for Link.
    sealed record Copied(string Pickable, string Name, int Mask, ArmyPainterDecalColors Colors, bool Override, bool Own, string Style, string? Scheme);
    static Copied? _copied;

    /// <summary>Paste puts the copied symbol on too (else the colours only).</summary>
    internal static bool PasteSymbol = true;

    internal static string PasteModeText => PasteSymbol ? "Paste: symbol and colours" : "Paste: colours only";

    /// <summary>The panel's line under Copy / Paste: what's copied, and whether the picked decal is linked to others.</summary>
    internal static string CopyText
    {
      get
      {
        var linked = LinkedCount;
        var copied = _copied == null ? "Nothing copied yet" : $"Copied: {_copied.Name}{(_copied.Own ? "" : " (army colours)")}";
        return linked > 0 ? $"Linked to {linked} other decal(s): Unlink separates it. {copied}" : copied;
      }
    }

    /// <summary>The symbol a place shows (a pickable decal id): its own type's, else its type's or its stencil's.</summary>
    static string? ShownPickable(ArmyPainterSchemeDecalValues values, ArmyPainterSerializedDecalTarget t)
    {
      if (OwnSymbol(t) is { Length: > 0 } own)
      {
        return own;
      }
      SerializedBaseDecalStyle? style = null;
      values._definedDecals?.TryGetValue(t.DecalStyleIdentifier, out style);
      var pickable = style?.PickableDecalId;
      var pattern = !string.IsNullOrEmpty(t.CustomStencilPattern) ? t.CustomStencilPattern : style?.CustomDecalPattern;
      if (string.IsNullOrEmpty(pickable) && !string.IsNullOrEmpty(pattern))
      {
        pickable = PickableOf(pattern)?.Identifier;
      }
      return string.IsNullOrEmpty(pickable) ? null : pickable;
    }

    // Every pickable decal of the game, by id and by stencil (any army's: a symbol of another army keeps its name).
    static Dictionary<string, ArmyPainterPickableDecalDefinition>? _pickables;
    static Dictionary<string, ArmyPainterPickableDecalDefinition>? _byPattern;

    static void LoadPickables()
    {
      if (_pickables != null && _pickables.Count > 0)
      {
        return;
      }
      _pickables = new();
      _byPattern = new();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterPickableDecalDefinition>()))
      {
        var d = o.Cast<ArmyPainterPickableDecalDefinition>();
        if (!string.IsNullOrEmpty(d.Identifier))
        {
          _pickables.TryAdd(d.Identifier, d);
        }
        if (!string.IsNullOrEmpty(d.TexturePattern))
        {
          _byPattern.TryAdd(d.TexturePattern, d);
        }
      }
    }

    internal static ArmyPainterPickableDecalDefinition? Pickable(string? id)
    {
      if (string.IsNullOrEmpty(id))
      {
        return null;
      }
      LoadPickables();
      return _pickables!.TryGetValue(id, out var d) ? d : null;
    }

    static ArmyPainterPickableDecalDefinition? PickableOf(string pattern)
    {
      // The scheme's own army first (two armies can share a stencil).
      if (Symbols().FirstOrDefault(d => d.TexturePattern == pattern) is { } mine)
      {
        return mine;
      }
      LoadPickables();
      return _byPattern!.TryGetValue(pattern, out var d) ? d : null;
    }

    static string PickableName(string id) => Pickable(id) is { } d
      ? DecalNames.NameOfId(id) ?? DecalNames.Name(d.TexturePattern ?? id) ?? SymbolWords(d.TexturePattern ?? id, true) : DecalNames.Name(id) ?? SymbolWords(id, true);

    /// <summary>Copy: the picked decal's symbol and colours.</summary>
    internal static string Copy()
    {
      if (AddBlocked != "" || At(Picked) is not { } t)
      {
        return AddBlocked != "" ? AddBlocked : "Pick a decal first";
      }
      if (Working?.DecalValues is not { } values || values._definedDecals is not { } defined
        || !defined.TryGetValue(t.DecalStyleIdentifier, out var style) || style == null)
      {
        return "This decal's type isn't in the scheme";
      }
      if (ShownPickable(values, t) is not { } pickable)
      {
        return "This decal's symbol can't be copied (the game sets it per squad)";
      }
      // An own type that follows the army's colours, or the army-wide type itself: pasted decals follow the army decal's
      // colours too. Other types (battle role) have colours of their slot: pasted as colours of their own.
      var own = t.DecalStyleIdentifier.StartsWith(SymbolPrefix)
        ? DecalStore.OwnColoursOf(Working?.Identifier, t.DecalStyleIdentifier, style.PickableDecalId)
        : style.DecalType != ArmyPainterDecalType.Changeable;
      _copied = new Copied(pickable, PickableName(pickable), style.ColorOverrideMask, style.OverrideColors, style.AdvancedOverride, own,
        t.DecalStyleIdentifier, Working?.Identifier);
      return $"Copied {_copied.Name}{(own ? " with its colours" : " (army decal colours)")}: pick another decal and Paste or Link";
    }

    internal static string TogglePasteMode()
    {
      PasteSymbol = !PasteSymbol;
      return PasteModeText;
    }

    /// <summary>The copied symbol and colours on a place, on a type of its own (made, or unlinked first).</summary>
    static string? PasteOn(ArmyPainterSchemeDecalValues values, ArmyPainterSerializedDecalTarget t, string archetype)
    {
      var c = _copied!;
      var pickable = PasteSymbol ? c.Pickable : ShownPickable(values, t);
      if (string.IsNullOrEmpty(pickable))
      {
        return null;
      }
      // A linked decal's type takes the paste for every decal linked to it (Dec 18).
      var key = MineOrNull(t) is { } own && values._definedDecals?.ContainsKey(own) == true ? own : null;
      if (key == null)
      {
        key = OwnStyle(values, UniqueKey(values, t.TargetIdentifier, t), pickable);
        if (key == null)
        {
          return null;
        }
        t.DecalStyleIdentifier = key;
        t.CustomStencilPattern = "";
      }
      if (values._definedDecals is not { } defined || !defined.TryGetValue(key, out var style) || style == null)
      {
        return null;
      }
      style.Identifier = key;
      style.PickableDecalId = pickable;
      style.ColorOverrideMask = c.Mask;
      style.OverrideColors = c.Colors;
      style.AdvancedOverride = c.Override;
      style.AllowEdit = true;
      var schemeId = Working?.Identifier;
      if (c.Own)
      {
        DecalStore.MarkOwnColours(schemeId, key);
      }
      else
      {
        DecalStore.MarkArmyColours(schemeId, key);
        FollowArmyColours(values, style);
      }
      if (Working is { } w)
      {
        DecalStore.Touch(w, archetype);
      }
      return key;
    }

    /// <summary>Paste on the picked decal.</summary>
    internal static string Paste()
    {
      if (_copied == null)
      {
        return "Copy a decal first";
      }
      if (Blocked != "" || Changing(Picked) is not { } t || Working?.DecalValues is not { } values)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      if (PasteOn(values, t, Scene?._archetype?.Identifier ?? "") == null)
      {
        return "This decal can't take the copied one";
      }
      Rebake();
      DecalStore.RefreshSlots();
      return PasteSymbol ? $"Pasted {_copied.Name} with its colours" : $"Pasted the colours of {_copied.Name}";
    }

    /// <summary>
    /// Link (Dan [RC], Dec 18: "how do you link decals ... so they count as the same when painting, and so i can add them
    /// on other models and they count as the same"): the picked decal takes the copied decal's type, on any unit of the
    /// scheme. Linked decals show one symbol with one set of colours: a change to one reaches all of them until Unlink.
    /// </summary>
    internal static string Link()
    {
      if (_copied == null)
      {
        return "Copy the decal to link to first";
      }
      if (Blocked != "" || At(Picked) is not { } t || Working is not { } w || w.DecalValues is not { } values)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      var to = _copied.Style;
      if (_copied.Scheme != w.Identifier || values._definedDecals is not { } defined || !defined.TryGetValue(to, out var style) || style == null)
      {
        return "The copied decal is in another scheme: copy a decal of this scheme";
      }
      // Own types and the army decal's type; a slot's game type (battle role) sets its symbol per squad.
      if (!to.StartsWith(SymbolPrefix) && style.DecalType != ArmyPainterDecalType.Changeable)
      {
        return "The copied decal has its slot's own game type: give it its own colours, Copy it again, then Link";
      }
      var from = t.DecalStyleIdentifier;
      if (from == to)
      {
        return $"Already linked to the copied decal ({UseCount(values, to, t)} other decal(s))";
      }
      Changing(Picked);
      var archetype = Scene?._archetype?.Identifier ?? "";
      t.DecalStyleIdentifier = to;
      t.CustomStencilPattern = "";
      DecalStore.Restyled(w, archetype, t.TargetIdentifier, from, to);
      // The picked decal's own type, if nothing uses it now (Undo puts it back).
      if (from.StartsWith(SymbolPrefix) && !UsedElsewhere(from))
      {
        defined.Remove(from);
      }
      Plugin.Logger.LogInfo($"Decals: {archetype} {t.TargetIdentifier} linked from {from} to {to}");
      Rebake();
      DecalStore.RefreshSlots();
      return $"Linked to {UseCount(values, to, t)} other decal(s) showing {_copied.Name}: a symbol or colour change reaches all of them (Unlink separates one)";
    }

    /// <summary>Paste on every decal of the scheme (all units) that shows the same symbol as the picked one.</summary>
    internal static string PasteOnAllLikeIt()
    {
      if (_copied == null)
      {
        return "Copy a decal first";
      }
      if (Blocked != "" || At(Picked) is not { } picked || Working?.DecalValues is not { } values || values._archetypeDecalTargets is not { } byUnit)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      if (ShownPickable(values, picked) is not { } look)
      {
        return "This decal's symbol is set by the game per squad: paste on it alone";
      }
      Snapshot(true);
      var keys = new List<string>();
      foreach (var kv in byUnit)
      {
        keys.Add(kv.Key);
      }
      var n = 0;
      var units = new HashSet<string>();
      foreach (var archetype in keys)
      {
        if (!byUnit.TryGetValue(archetype, out var data) || data?._decalTargets?.Writable is not { } list)
        {
          continue;
        }
        // Read first: a paste changes what a place shows.
        var like = new List<ArmyPainterSerializedDecalTarget>();
        for (var i = 0; i < list.Count; i++)
        {
          if (list[i] is { } t && ShownPickable(values, t) == look)
          {
            like.Add(t);
          }
        }
        foreach (var t in like)
        {
          if (PasteOn(values, t, archetype) != null)
          {
            n++;
            units.Add(archetype);
          }
        }
      }
      Rebake();
      DecalStore.RefreshSlots();
      var name = PickableName(look);
      return n == 0 ? $"No decal shows {name}"
        : $"Pasted on {n} decal(s) showing {name} on {units.Count} unit(s) ({UnitNames(units)}); save the scheme to keep it";
    }

    /// <summary>The army-wide type the decals' own types are copied from (the chapter icon): the first changeable one.</summary>
    internal static SerializedBaseDecalStyle? ArmyWideType(ArmyPainterSchemeDecalValues values)
    {
      if (values._definedDecals is not { } defined)
      {
        return null;
      }
      foreach (var kv in defined)
      {
        if (kv.Value?.DecalType == ArmyPainterDecalType.Changeable && !kv.Key.StartsWith(SymbolPrefix))
        {
          return kv.Value;
        }
      }
      return null;
    }

    /// <summary>Decals' own types that show another symbol but keep the army's colours take the army-wide type's colours
    /// (one type, or every such type of the scheme when <paramref name="only"/> is null). Returns the types changed.</summary>
    internal static int FollowArmyColours(ArmyPainterSchemeDecalValues values, SerializedBaseDecalStyle? only)
    {
      if (ArmyWideType(values) is not { } army || values._definedDecals is not { } defined)
      {
        return 0;
      }
      var n = 0;
      var schemeId = DecalStore.SchemeIdOf(values) ?? Working?.Identifier;
      foreach (var kv in defined)
      {
        var style = kv.Value;
        if (style == null || !kv.Key.StartsWith(SymbolPrefix) || (only != null && style.Pointer != only.Pointer))
        {
          continue;
        }
        if (only == null && DecalStore.OwnColoursOf(schemeId, kv.Key, style.PickableDecalId))
        {
          continue;
        }
        style.ColorOverrideMask = army.ColorOverrideMask;
        if (army.OverrideColors is { } c)
        {
          var copy = new ArmyPainterDecalColors();
          copy.ColorR = c.ColorR;
          copy.ColorG = c.ColorG;
          copy.ColorB = c.ColorB;
          copy.ColorA = c.ColorA;
          style.OverrideColors = copy;
        }
        style.AdvancedOverride = army.AdvancedOverride;
        n++;
      }
      return n;
    }

    /// <summary>The type id of a decal's own symbol: one per place ("DoW4PSym_FreeSlot1").</summary>
    internal static string StyleKey(string target) =>
      SymbolPrefix + new string(target.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());

    /// <summary>A place's own type: a copy of the scheme's army-wide type (the chapter icon) with its identifier and the
    /// pickable decal it shows, made when missing.</summary>
    internal static string? OwnStyle(ArmyPainterSchemeDecalValues values, string key, string pickableId)
    {
      var defined = values._definedDecals;
      if (defined == null || string.IsNullOrEmpty(pickableId) || key.Length > 64)
      {
        return null;
      }
      if (!defined.TryGetValue(key, out var style))
      {
        SerializedBaseDecalStyle? army = null;
        foreach (var kv in defined)
        {
          if (kv.Value?.DecalType == ArmyPainterDecalType.Changeable && !kv.Key.StartsWith(SymbolPrefix))
          {
            army = kv.Value;
            break;
          }
        }
        if (army == null)
        {
          return null;
        }
        style = new SerializedBaseDecalStyle();
        style.CopyOther(army);
        defined[key] = style;
      }
      style.Identifier = key;
      style.PickableDecalId = pickableId;
      return key;
    }

    /// <summary>A place's own type's colours as the record keeps them: the four colours as RRGGBBAA, comma separated.</summary>
    internal static string ColorsText(ArmyPainterDecalColors c) =>
      string.Join(",", new[] { c.ColorR, c.ColorG, c.ColorB, c.ColorA }.Select(ColorUtility.ToHtmlStringRGBA));

    internal static ArmyPainterDecalColors? ColorsOf(string? text)
    {
      var parts = text?.Split(',');
      if (parts is not { Length: 4 })
      {
        return null;
      }
      var cs = new Color[4];
      for (var i = 0; i < 4; i++)
      {
        if (!ColorUtility.TryParseHtmlString("#" + parts[i], out cs[i]))
        {
          return null;
        }
      }
      return new ArmyPainterDecalColors { ColorR = cs[0], ColorG = cs[1], ColorB = cs[2], ColorA = cs[3] };
    }

    internal const string SymbolPrefix = "DoW4PSym_";

    // Undo for decal changes (Andreas, Dec 10): the unit's decal places as they were before each change, with the
    // decals' own types. A step belongs to one place list; another unit or scheme has its own steps.
    sealed class Step
    {
      public Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> Targets = null!;
      public readonly List<(ArmyPainterSerializedDecalTarget T, Vector3 P, Vector3 S, Quaternion R, float BendX, float BendY, string Style, string Stencil, MaskFlag32 Body, MaskFlag32 Material, Vector2 Tiling)> Places = new();
      public readonly List<(string Key, SerializedBaseDecalStyle Style, string Pickable, int Mask, ArmyPainterDecalColors Colors, bool Override)> Own = new();
      // The other units' places, for a change made on every unit (copies, paste on all, unlink all).
      public readonly List<(string Archetype, Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> List, List<(ArmyPainterSerializedDecalTarget T, string Style, string Stencil)> Places)> Others = new();
      public int Picked;
      // An army decal type the change added to the scheme (undone on every unit).
      public string? ArmyStyle;
    }

    static readonly List<Step> Undos = new();
    static bool _holding;

    /// <summary>The unit's decals as they are now, as an undo step (skipped inside a drag, which is one step); with
    /// <paramref name="everyUnit"/>, the other units' places too.</summary>
    static void Snapshot(bool everyUnit = false)
    {
      if (_holding || Current().Targets is not { } list)
      {
        return;
      }
      var step = new Step { Targets = list, Picked = Picked };
      for (var i = 0; i < list.Count; i++)
      {
        var t = list[i];
        step.Places.Add((t, t.Position, t.Scale, t.Rotation, t.BendX, t.BendY, t.DecalStyleIdentifier, t.CustomStencilPattern ?? "", t.BodyPartMask, t.MaterialTypeMask, t.Tiling));
      }
      if (Working?.DecalValues?._definedDecals is { } defined)
      {
        foreach (var kv in defined)
        {
          if (kv.Key.StartsWith(SymbolPrefix) && kv.Value != null)
          {
            step.Own.Add((kv.Key, kv.Value, kv.Value.PickableDecalId ?? "", kv.Value.ColorOverrideMask, kv.Value.OverrideColors, kv.Value.AdvancedOverride));
          }
        }
      }
      if (everyUnit && Working?.DecalValues?._archetypeDecalTargets is { } byUnit)
      {
        foreach (var kv in byUnit)
        {
          if (kv.Value?._decalTargets?.Writable is not { } other || other.Pointer == list.Pointer)
          {
            continue;
          }
          var places = new List<(ArmyPainterSerializedDecalTarget, string, string)>();
          for (var i = 0; i < other.Count; i++)
          {
            places.Add((other[i], other[i].DecalStyleIdentifier, other[i].CustomStencilPattern ?? ""));
          }
          step.Others.Add((kv.Key, other, places));
        }
      }
      Undos.Add(step);
      if (Undos.Count > 60)
      {
        Undos.RemoveAt(0);
      }
    }

    /// <summary>A drag: one undo step for all its moves.</summary>
    internal static void BeginHold()
    {
      _holding = false;
      Snapshot();
      _holding = true;
    }

    internal static void EndHold() => _holding = false;

    internal static int UndoCount => Current().Targets is { } list ? Undos.Count(s => s.Targets.Pointer == list.Pointer) : 0;

    /// <summary>The unit's decals back to how they were before the last change.</summary>
    internal static string Undo()
    {
      if (Blocked != "" && AddBlocked != "" || Current().Targets is not { } list)
      {
        return "Nothing to undo";
      }
      var at = Undos.FindLastIndex(s => s.Targets.Pointer == list.Pointer);
      if (at < 0)
      {
        return "Nothing to undo";
      }
      var step = Undos[at];
      Undos.RemoveAt(at);
      if (step.ArmyStyle != null && Working is { } added)
      {
        DecalStore.RemoveArmyType(added, step.ArmyStyle);
      }
      list.Clear();
      foreach (var p in step.Places)
      {
        var t = p.T;
        t.Position = p.P;
        t.Scale = p.S;
        t.Rotation = p.R;
        t.BendX = p.BendX;
        t.BendY = p.BendY;
        t.DecalStyleIdentifier = p.Style;
        t.CustomStencilPattern = p.Stencil;
        t.BodyPartMask = p.Body;
        t.MaterialTypeMask = p.Material;
        t.Tiling = p.Tiling;
        list.Add(t);
      }
      if (Working?.DecalValues?._definedDecals is { } defined)
      {
        foreach (var (key, style, pickable, mask, colors, over) in step.Own)
        {
          style.PickableDecalId = pickable;
          style.ColorOverrideMask = mask;
          style.OverrideColors = colors;
          style.AdvancedOverride = over;
          defined[key] = style;
        }
      }
      foreach (var (otherUnit, other, places) in step.Others)
      {
        other.Clear();
        foreach (var (t, style, stencil) in places)
        {
          t.DecalStyleIdentifier = style;
          t.CustomStencilPattern = stencil;
          other.Add(t);
        }
        if (Working is { } ow)
        {
          DecalStore.Touch(ow, otherUnit);
        }
      }
      Picked = Math.Clamp(step.Picked, 0, Math.Max(0, list.Count - 1));
      if (Working is { } w && Scene?._archetype?.Identifier is { Length: > 0 } archetype)
      {
        DecalStore.Touch(w, archetype);
      }
      Rebake();
      DecalStore.RefreshSlots();
      return $"Undone ({UndoCount} more)";
    }

    /// <summary>The scheme's decals were put back by the shared history: this list's own steps hold places that are no
    /// longer in it, and every unit with places counts as changed for the record written at the save.</summary>
    internal static void AfterHistory(ArmyPainterSchemeData w, IEnumerable<string> units)
    {
      Undos.Clear();
      _holding = false;
      Picked = Math.Clamp(Picked, 0, Math.Max(0, (Current().Targets?.Count ?? 1) - 1));
      foreach (var unit in units)
      {
        DecalStore.Touch(w, unit);
      }
      DecalStore.RefreshSlots();
    }

    /// <summary>The pickable decal id of a decal's own symbol, null when it shows its type's (army-wide) symbol.</summary>
    static string? OwnSymbol(ArmyPainterSerializedDecalTarget t)
    {
      var id = t.DecalStyleIdentifier;
      if (id?.StartsWith(SymbolPrefix) != true)
      {
        return null;
      }
      // Its own type says (the Painter's symbol grid may have changed it); 0.7.1's types were named after the symbol.
      return Working?.DecalValues?._definedDecals is { } d && d.TryGetValue(id, out var s) && !string.IsNullOrEmpty(s.PickableDecalId)
        ? s.PickableDecalId : id[SymbolPrefix.Length..];
    }

    /// <summary>The scheme's type for a symbol of its own: a copy of its army-wide type (the chapter icon) showing that
    /// pickable decal, made once per scheme and symbol.</summary>
    internal static string? SymbolStyle(ArmyPainterSchemeDecalValues values, string pickableId)
    {
      var defined = values._definedDecals;
      if (defined == null || string.IsNullOrEmpty(pickableId))
      {
        return null;
      }
      var clean = new string(pickableId.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '&').ToArray());
      var key = SymbolPrefix + clean;
      if (key.Length > 64 || clean != pickableId)
      {
        return null;
      }
      if (defined.TryGetValue(key, out var have))
      {
        // 0.7.1's copies kept the army-wide type's identifier, and the game read "ChapterIcon" twice from the saved
        // scheme (Dec 10).
        have.Identifier = key;
        return key;
      }
      SerializedBaseDecalStyle? army = null;
      foreach (var kv in defined)
      {
        if (kv.Value?.DecalType == ArmyPainterDecalType.Changeable && !kv.Key.StartsWith(SymbolPrefix))
        {
          army = kv.Value;
          break;
        }
      }
      if (army == null)
      {
        return null;
      }
      var style = new SerializedBaseDecalStyle();
      style.CopyOther(army);
      style.Identifier = key;
      style.PickableDecalId = pickableId;
      defined[key] = style;
      return key;
    }

    /// <summary>The type a place had before a symbol of its own: the game's config for its places, the scheme's first
    /// army-wide type (the chapter icon) for yours.</summary>
    static string OriginalStyle(ArmyPainterSerializedDecalTarget t)
    {
      if (!t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
      {
        foreach (var (_, c) in ConfigTargets(Scene?._archetype?.Identifier ?? ""))
        {
          if (c.TargetIdentifier == t.TargetIdentifier)
          {
            return c.DecalStyle;
          }
        }
      }
      if (Working?.DecalValues?._definedDecals is { } defined)
      {
        foreach (var kv in defined)
        {
          if (kv.Value?.DecalType == ArmyPainterDecalType.Changeable)
          {
            return kv.Key;
          }
        }
      }
      return t.DecalStyleIdentifier;
    }

    internal static string SymbolName
    {
      get
      {
        if (AddBlocked != "" || At(Picked) is not { } t)
        {
          return "";
        }
        var at = PickedSymbol(t);
        if (at < 0 && OwnSymbol(t) is { Length: > 0 } own)
        {
          // A symbol from another army's list than the one shown.
          var army = Pickable(own) is { } d ? ArmyOfFlags(d.AllowedFactions) : "";
          return "Symbol: " + PickableName(own) + (army != "" ? $" ({army})" : "");
        }
        return at < 0 ? "Symbol: army's own" : "Symbol: " + SymbolLabel(at);
      }
    }

    // Each symbol's name, numbered where names repeat ("Font comp. 1", "Font comp. 2"; Andreas, Dec 10).
    static List<string>? _labels;
    static List<ArmyPainterPickableDecalDefinition>? _labelsFor;

    internal static string SymbolLabel(int index)
    {
      var list = Symbols();
      if (_labels == null || _labelsFor != list)
      {
        var plain = list.Select(d => SymbolWords(d.TexturePattern ?? d.Identifier, false)).ToList();
        // The decal guide's names first (DecalNames), else the file name's words.
        _labels = list.Select((d, i) => DecalNames.NameOfId(d.Identifier) ?? DecalNames.Name(d.TexturePattern ?? d.Identifier)
          ?? (plain.Count(p => p == plain[i]) > 1 ? SymbolWords(d.TexturePattern ?? d.Identifier, true) : plain[i])).ToList();
        _labelsFor = list;
      }
      return index >= 0 && index < _labels.Count ? _labels[index] : "";
    }

    /// <summary>"Blood Angels grail" from "spm_bloodangels_symbol_grail01_rgb": the texture name without army prefixes and
    /// channel suffixes; with <paramref name="numbered"/>, its number too ("Font comp. 2").</summary>
    internal static string SymbolWords(string stencil, bool numbered = true)
    {
      var words = stencil.ToLowerInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries).ToList();
      var drop = new HashSet<string> { "pd", "spm", "ork", "orks", "adm", "nec", "shared", "common", "symbol", "icon", "decal", "rgb", "rg", "r", "a", "tex" };
      var kept = new List<string>();
      var number = "";
      foreach (var w in words)
      {
        var t = w.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (w.Length > t.Length)
        {
          number = w[t.Length..].TrimStart('0') is { Length: > 0 } n ? n : "0";
        }
        if (t.Length == 0 || drop.Contains(t))
        {
          continue;
        }
        if (Roman(t) is { } split)
        {
          kept.Add(Short.TryGetValue(split.Word, out var sw) ? sw : split.Word);
          kept.Add(split.Numeral);
          continue;
        }
        kept.Add(Armies.TryGetValue(t, out var army) ? army : Short.TryGetValue(t, out var s) ? s : t);
      }
      if (kept.Count == 0)
      {
        return stencil;
      }
      if (numbered && number != "")
      {
        kept.Add(number);
      }
      var text = string.Join(" ", kept);
      return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>"companyiii" -> ("company", "III"): a word the game's symbols number in Roman numerals.</summary>
    static (string Word, string Numeral)? Roman(string w)
    {
      foreach (var b in new[] { "company", "cross", "main" })
      {
        if (w.Length > b.Length && w.StartsWith(b) && w[b.Length..].All(c => c is 'i' or 'v' or 'x'))
        {
          return (b, w[b.Length..].ToUpperInvariant());
        }
      }
      return null;
    }

    // Long words shortened in symbol names.
    static readonly Dictionary<string, string> Short = new() { ["company"] = "comp.", ["tactical"] = "tact.", ["veteran"] = "vet." };

    static readonly Dictionary<string, Sprite?> Sprites = new();
    static List<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>? _libraries;
    static float _librariesAt = -100;

    /// <summary>The picked decal's symbol as a picture.</summary>
    internal static Sprite? SymbolSprite
    {
      get
      {
        if (AddBlocked != "" || At(Picked) is not { } t)
        {
          return null;
        }
        var at = PickedSymbol(t);
        if (at >= 0)
        {
          return ThumbFor(Symbols()[at]);
        }
        if (Working?.DecalValues?._definedDecals is { } defined && defined.TryGetValue(t.DecalStyleIdentifier, out var style)
          && Painter?.ArmyPainterSchemeService is { } svc && svc.TryGetPickableDecal(style.PickableDecalId ?? "", out var pick) && pick != null)
        {
          return ThumbFor(pick);
        }
        return SpriteFor(t.CustomStencilPattern ?? "");
      }
    }

    /// <summary>A symbol's picture: the Painter library's own sprite of the stencil (as its decal grid shows), else a
    /// sprite cut from the library's texture of it. TryFindPatternData hands its struct out through an out parameter,
    /// which closed the game (Dec 9), so the tables are read directly.</summary>
    internal static Sprite? SpriteFor(string stencil)
    {
      if (stencil == "")
      {
        return null;
      }
      if (Sprites.TryGetValue(stencil, out var cached) && (cached == null || !cached.WasCollected))
      {
        return cached;
      }
      if (_libraries == null || Time.unscaledTime - _librariesAt > 10)
      {
        _libraries = new();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>()))
        {
          _libraries.Add(o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>());
        }
        _librariesAt = Time.unscaledTime;
      }
      Sprite? sprite = null;
      foreach (var lib in _libraries)
      {
        if (lib == null || lib.WasCollected)
        {
          continue;
        }
        if (lib._spriteLookupTable is { } names && lib._sprites is { } sprites && names.ContainsKey(stencil))
        {
          var i = names[stencil];
          sprite = i >= 0 && i < sprites.Length ? sprites[i] : null;
        }
        if (sprite == null && lib._textureLookupTable is { } lookup && lib._textures is { } textures && lookup.ContainsKey(stencil))
        {
          var i = lookup[stencil];
          if (i >= 0 && i < textures.Length && textures[i].texture is { } tex)
          {
            var p = textures[i];
            var s = p.scale.x > 0 && p.scale.y > 0 ? p.scale : Vector2.one;
            sprite = Sprite.Create(tex, new Rect(p.offset.x * tex.width, p.offset.y * tex.height, s.x * tex.width, s.y * tex.height), new Vector2(0.5f, 0.5f));
          }
        }
        if (sprite != null)
        {
          break;
        }
      }
      Sprites[stencil] = sprite;
      return sprite;
    }

    static readonly Dictionary<string, Sprite?> Thumbs = new();

    /// <summary>A symbol in its own colours, as the Painter's decal grid shows it: the library's sprite holds the symbol's
    /// colour zones in its red, green and blue channels, so a small copy is read back and each zone painted with the
    /// symbol's default colour (Dec 10: the plain sprites showed red, green and blue shapes).</summary>
    internal static Sprite? ThumbFor(ArmyPainterPickableDecalDefinition? d)
    {
      var stencil = d?.TexturePattern ?? "";
      if (d == null || stencil == "")
      {
        return null;
      }
      if (Thumbs.TryGetValue(stencil, out var cached) && (cached == null || !cached.WasCollected))
      {
        return cached;
      }
      Sprite? result = null;
      try
      {
        result = Tint(SpriteFor(stencil), d.DefaultColors);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Decals: picture of {stencil}: {e.Message}");
      }
      Thumbs[stencil] = result;
      return result;
    }

    static Sprite? Tint(Sprite? src, ArmyPainterDecalColors colors)
    {
      if (src == null || src.texture == null)
      {
        return null;
      }
      const int n = 64;
      var tex = src.texture;
      var r = src.textureRect;
      var rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      Texture2D read;
      try
      {
        Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
        RenderTexture.active = rt;
        read = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "DoW4Painter_symbol", hideFlags = HideFlags.DontUnloadUnusedAsset };
        read.ReadPixels(new Rect(0, 0, n, n), 0, 0);
      }
      finally
      {
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
      }
      var px = read.GetPixels();
      var (cr, cg, cb) = (colors.ColorR, colors.ColorG, colors.ColorB);
      for (var i = 0; i < px.Length; i++)
      {
        var c = px[i];
        var sum = c.r + c.g + c.b;
        var cover = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) * c.a;
        if (cover < 0.02f || sum <= 0)
        {
          px[i] = new Color(0, 0, 0, 0);
          continue;
        }
        var mix = (cr * c.r + cg * c.g + cb * c.b) * (1f / sum);
        px[i] = new Color(mix.r, mix.g, mix.b, cover);
      }
      read.SetPixels(px);
      read.Apply(false, true);
      var s = Sprite.Create(read, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
      s.hideFlags = HideFlags.DontUnloadUnusedAsset;
      return s;
    }

    /// <summary>For the dev bridge: where a stencil's picture comes from.</summary>
    internal static string DescribeSprite(string stencil)
    {
      var lines = new List<string>();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>()))
      {
        var lib = o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>();
        var sn = lib._spriteLookupTable;
        var tn = lib._textureLookupTable;
        var line = $"{lib.name}: sprites {lib._sprites?.Length ?? -1} (table {sn?.Count ?? -1}), textures {lib._textures?.Length ?? -1} (table {tn?.Count ?? -1})";
        if (sn != null && sn.ContainsKey(stencil))
        {
          var i = sn[stencil];
          line += $"; sprite #{i} {(i < (lib._sprites?.Length ?? 0) ? lib._sprites![i]?.name : "out of range")}";
        }
        if (tn != null && tn.ContainsKey(stencil))
        {
          var i = tn[stencil];
          var p = lib._textures![i];
          line += $"; texture #{i} {p.texture?.name} {p.texture?.width}x{p.texture?.height} scale {p.scale} offset {p.offset}";
        }
        var some = new List<string>();
        if (sn != null)
        {
          foreach (var kv in sn)
          {
            if (some.Count < 6)
            {
              some.Add(kv.Key);
            }
          }
        }
        lines.Add(line + "; e.g. " + string.Join(", ", some));
      }
      return lines.Count == 0 ? "no libraries" : string.Join("\n", lines);
    }

    /// <summary>Every pickable decal's picture as a PNG, all armies (dev bridge "decalexport"; the site's reference
    /// icons, Dec 17): each sprite's part of its atlas, read once per atlas through a render target, plus index.tsv
    /// (picture, identifier, icon type, factions, file).</summary>
    internal static string ExportIcons(string dir)
    {
      Directory.CreateDirectory(dir);
      var defs = new List<ArmyPainterPickableDecalDefinition>();
      var seen = new HashSet<string>();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterPickableDecalDefinition>()))
      {
        var d = o.Cast<ArmyPainterPickableDecalDefinition>();
        if (!string.IsNullOrEmpty(d.TexturePattern) && seen.Add(d.TexturePattern))
        {
          defs.Add(d);
        }
      }
      var groups = new Dictionary<IntPtr, (Texture tex, List<(ArmyPainterPickableDecalDefinition d, Sprite s)> list)>();
      var lines = new List<string> { "picture\tidentifier\ttype\tfactions\tfile" };
      var missing = 0;
      foreach (var d in defs)
      {
        var s = SpriteFor(d.TexturePattern);
        if (s == null || s.texture == null)
        {
          missing++;
          lines.Add($"{d.TexturePattern}\t{d.Identifier}\t{d.IconType}\t{d.AllowedFactions}\t");
          continue;
        }
        if (!groups.TryGetValue(s.texture.Pointer, out var g))
        {
          g = (s.texture, new());
          groups[s.texture.Pointer] = g;
        }
        g.list.Add((d, s));
      }
      var written = 0;
      foreach (var (tex, list) in groups.Values)
      {
        var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var before = RenderTexture.active;
        try
        {
          Graphics.Blit(tex, rt);
          RenderTexture.active = rt;
          foreach (var (d, s) in list)
          {
            var r = s.textureRect;
            int w = Math.Max(1, (int)r.width), h = Math.Max(1, (int)r.height);
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            read.ReadPixels(new Rect((int)r.x, (int)r.y, w, h), 0, 0, false);
            read.Apply(false);
            var file = d.TexturePattern + ".png";
            File.WriteAllBytes(Path.Combine(dir, file), ImageConversion.EncodeToPNG(read).ToArray());
            UnityEngine.Object.Destroy(read);
            lines.Add($"{d.TexturePattern}\t{d.Identifier}\t{d.IconType}\t{d.AllowedFactions}\t{file}");
            written++;
          }
        }
        finally
        {
          RenderTexture.active = before;
          RenderTexture.ReleaseTemporary(rt);
        }
      }
      File.WriteAllLines(Path.Combine(dir, "index.tsv"), lines);
      return $"{written} pictures from {groups.Count} textures in {dir}; {missing} without a sprite";
    }

    internal static int Count => Current().Targets?.Count ?? 0;

    /// <summary>The decal place picked in the panel.</summary>
    internal static int Picked;

    /// <summary>Why decals can't be changed now ("" when they can): official schemes stay as the game ships them.</summary>
    internal static string Blocked =>
      BuildingColours.BuildingOnShow ? OnBuilding
      : Working is not { } s ? "Open the Painter first."
      : s.IsRoot || Painter?.InEditMode != true ? "Edit or create an advanced user scheme to move decals."
      : Count == 0 ? "This unit has no decals." : "";

    internal static string PickedName => AddBlocked != "" ? "" : Count == 0 ? "No decals yet: + New decal"
      : $"{Picked + 1}/{Count} · {Name(Picked)}{(Hidden(Picked) ? " (hidden)" : "")}";

    internal static void Pick(int by)
    {
      var n = Count;
      Picked = n == 0 ? 0 : ((Picked + by) % n + n) % n;
    }

    /// <summary>One step in the decal's own up/right directions: a quarter of its size, so small and big decals move alike.</summary>
    internal static void Nudge(Vector2 dir)
    {
      if (Blocked == "" && At(Picked) is { } t)
      {
        // A twentieth of the decal's size per click for centring (Andreas, Dec 9: "not very precise"); Shift: a quarter.
        var step = (Native.KeyHeld(0x10) ? 0.25f : 0.05f) * Mathf.Max(Mathf.Abs(t.Scale.x), Mathf.Abs(t.Scale.y));
        Move(Picked, t.Rotation * new Vector3(dir.x, dir.y, 0) * step);
      }
    }

    internal static void Act(Action<int> action)
    {
      if (Blocked == "")
      {
        action(Picked);
      }
    }

    internal static ArmyPainterSerializedDecalTarget? At(int index)
    {
      var list = Current().Targets;
      return list == null || index < 0 || index >= list.Count ? null : list[index];
    }

    /// <summary>The game's own place for a decal (to reset to), matched by its target id.</summary>
    internal static ArmyPainterSerializedDecalTarget? Default(ArmyPainterSerializedDecalTarget t)
    {
      var b = Current().Data?.BaseDecalValues;
      for (var i = 0; b != null && i < b.Count; i++)
      {
        if (b[i]?.TargetIdentifier == t.TargetIdentifier)
        {
          return b[i];
        }
      }
      return null;
    }

    /// <summary>A short name for a decal place ("shoulder_left" from the game's target id).</summary>
    internal static string Name(int index)
    {
      var t = At(index);
      if (t == null)
      {
        return "";
      }
      // Yours by number; the game's by type ("Chapter icon (game)").
      if (t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
      {
        return "Your decal " + t.TargetIdentifier[DecalPlace.FreePrefix.Length..];
      }
      return Words(OriginalStyle(t)) + " (game)";
    }

    internal static bool Hidden(int index) => At(index) is { } t && t.Scale.sqrMagnitude < 1e-8f;

    /// <summary>The Painter bakes the scheme again (its own call after an edit).</summary>
    static void Rebake() => Painter?.SetPreviewDirty();

    // Each decal as it was before its first change this session, for Reset: in a draft, BaseDecalValues already hold the
    // changed values (Dec 9 test).
    static readonly Dictionary<IntPtr, (Vector3 Position, Vector3 Scale, Quaternion Rotation, float BendX, float BendY, string Stencil)> Before = new();

    static ArmyPainterSerializedDecalTarget? Changing(int index)
    {
      if (At(index) is not { } t)
      {
        return null;
      }
      Snapshot();
      if (!Before.ContainsKey(t.Pointer))
      {
        Before[t.Pointer] = (t.Position, t.Scale, t.Rotation, t.BendX, t.BendY, OriginalStencilUnsaved(t));
      }
      if (Working is { } w && Scene?._archetype?.Identifier is { Length: > 0 } archetype)
      {
        DecalStore.Touch(w, archetype);
      }
      return t;
    }

    internal static void Move(int index, Vector3 by)
    {
      if (Changing(index) is { } t)
      {
        t.Position += by;
        DecalPlace.FitDepth(t);
        Rebake();
      }
    }

    /// <summary>The arrows (DecalGizmo): the picked decal across (x) and up (y) its own plane, in metres. Over the edge of the part its
    /// masks keep it goes on with the part under it, as a drag over the model does; a decal fitted to a selection keeps that.</summary>
    internal static void Slide(float x, float y)
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return;
      }
      t.Position += t.Rotation * new Vector3(x, y, 0);
      DecalPlace.FitDepth(t);
      if (!KeepsMasks(t) && DecalPlace.PartUnder(t) is { } part && ((int)t.BodyPartMask & 1 << part.x) != 0)
      {
        t.BodyPartMask = (MaskFlag32)~(1 << part.x);
        t.MaterialTypeMask = (MaskFlag32)LightsMask();
        DecalPlace.FitDepth(t);
      }
      Rebake();
    }

    /// <summary>The arrows' tips: width and height by a factor.</summary>
    internal static void Stretch(float x, float y)
    {
      if (Blocked != "" || Hidden(Picked) || Changing(Picked) is not { } t)
      {
        return;
      }
      static float To(float now, float by) => Mathf.Sign(now) * Mathf.Clamp(Mathf.Abs(now) * by, 0.01f, 20f);
      t.Scale = new Vector3(To(t.Scale.x, x), To(t.Scale.y, y), t.Scale.z);
      DecalPlace.FitDepth(t);
      Rebake();
    }

    /// <summary>The arrows' bars and the ring's dot: turned round one of the decal's own axes, about the point of the surface under it.</summary>
    internal static void TiltBy(Vector3 axis, float degrees)
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return;
      }
      var arm = new Vector3(0, 0, DecalPlace.SpotDepth);
      var spot = t.Position + t.Rotation * arm;
      t.Rotation = t.Rotation * Quaternion.AngleAxis(degrees, axis);
      t.Position = spot - t.Rotation * arm;
      DecalPlace.FitDepth(t);
      Rebake();
    }

    internal static void Resize(int index, float factor)
    {
      if (!Hidden(index) && Changing(index) is { } t)
      {
        // Width and height only: the projection's depth stays, or a smaller decal lost its reach into the surface and
        // faded or vanished on curved plates (Andreas, Dec 10: "smaller... seems to move the decal backwards").
        var s = t.Scale;
        t.Scale = new Vector3(s.x * factor, s.y * factor, s.z);
        DecalPlace.FitDepth(t);
        Rebake();
      }
    }

    /// <summary>Width or height alone (Dan [RC], Dec 10: "add resize X and resize Y ... we need to make the squares a long
    /// stripe"): the decal stretched along its own across (x) or down (y) axis by a step (Shift: bigger steps).</summary>
    internal static string StretchBy(int dx, int dy)
    {
      if (Blocked != "" || Hidden(Picked) || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      var step = SizeStep;
      var s = t.Scale;
      t.Scale = new Vector3(dx > 0 ? s.x * step : dx < 0 ? s.x / step : s.x, dy > 0 ? s.y * step : dy < 0 ? s.y / step : s.y, s.z);
      DecalPlace.FitDepth(t);
      Rebake();
      return SizeText;
    }

    /// <summary>The picked decal mirrored where it is, across (x: left and right swap) or up and down (y) (Andreas, Dec 18:
    /// "flips right where it is ... a single button instead of having to click a ton of the rotation"). The game projects
    /// the symbol through the place's box, so a negative width or height draws it mirrored; the box stays put.</summary>
    internal static string Flip(bool across)
    {
      if (Blocked != "" || Hidden(Picked) || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : Hidden(Picked) ? "Show the decal first" : "Pick a decal first";
      }
      var s = t.Scale;
      t.Scale = across ? new Vector3(-s.x, s.y, s.z) : new Vector3(s.x, -s.y, s.z);
      Rebake();
      return FlipText;
    }

    internal static string FlipText => PickedPlace is { } p && !Hidden(Picked)
      ? (p.Scale.x < 0, p.Scale.y < 0) switch
      {
        (true, true) => "Flipped left-right and upside down",
        (true, false) => "Flipped left-right",
        (false, true) => "Flipped upside down",
        _ => "Not flipped",
      }
      : "";

    internal static string SizeText => PickedPlace is { } p && !Hidden(Picked)
      ? $"{Mathf.Abs(p.Scale.x) * 100:0} cm wide, {Mathf.Abs(p.Scale.y) * 100:0} cm tall"
      : "Size";

    /// <summary>One more or one fewer copy of the symbol across (x) or down (y) the picked decal (Andreas, Dec 10: "a
    /// shoulder pauldron fill by making it small and then either only tile on x axis, y axis or x+y axis"). The game's
    /// Tiling repeats the symbol that many times inside the place; 0 is a single copy, so the steps go 0, 2, 3 ... 12.</summary>
    internal static string TileBy(int dx, int dy)
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      static float Step(float now, int by)
      {
        if (by == 0)
        {
          return now;
        }
        var n = Mathf.RoundToInt(now);
        n = n <= 1 ? (by > 0 ? 2 : 0) : n + by;
        return n < 2 ? 0 : Mathf.Min(n, 12);
      }
      t.Tiling = new Vector2(Step(t.Tiling.x, dx), Step(t.Tiling.y, dy));
      Rebake();
      return TilingText;
    }

    internal static string TilingText => PickedPlace is { } p
      ? $"{(p.Tiling.x > 0 ? Mathf.RoundToInt(p.Tiling.x) : 1)} across, {(p.Tiling.y > 0 ? Mathf.RoundToInt(p.Tiling.y) : 1)} down"
      : "Tiles";

    /// <summary>The picked decal's tiling (the game's Tiling: 0 = once along that axis).</summary>
    internal static string SetTiling(Vector2 tiling)
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return "no decal picked";
      }
      t.Tiling = tiling;
      Rebake();
      return $"tiling {t.Tiling}";
    }

    /// <summary>The picked decal leaves out a part (body part x, material type y, as the region mask has them): when the
    /// decal already keeps to that body part alone (as a decal placed by a click does), it leaves out the part's material
    /// (the eyes on a helmet); otherwise the body part.</summary>
    internal static string SkipPart(Vector2Int part)
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      var body = (int)t.BodyPartMask;
      var only = body != 0 && ~body != 0 && (~body & (~body - 1)) == 0;
      string what;
      if (only && (~body & (1 << part.x)) != 0)
      {
        t.MaterialTypeMask = (MaskFlag32)((int)t.MaterialTypeMask | (1 << part.y));
        what = $"material {part.y} of part {part.x}";
      }
      else
      {
        t.BodyPartMask = (MaskFlag32)(body | (1 << part.x));
        what = $"part {part.x}";
      }
      Rebake();
      return $"The decal now leaves out {what}; Undo brings it back";
    }

    /// <summary>The picked decal shows only on the part clicked: its body part and its material (Andreas, Dec 13: a
    /// Terminator's knee decal always reached the leg, whatever In / Out; Terminators have no knee part, the pad is a
    /// material of the leg).</summary>
    internal static string OnlyPart(Vector2Int part)
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      t.BodyPartMask = (MaskFlag32)~(1 << part.x);
      t.MaterialTypeMask = (MaskFlag32)~(1 << part.y);
      Fitted[FitKey(t)] = (int)t.BodyPartMask;
      Rebake();
      return $"The decal now shows only on {Parts.PartName(part)}; Undo brings the rest back";
    }

    /// <summary>Takes "Only on the part I click" and "Leave out a part" back (Dan [RC], Dec 31: "add a button 'on all
    /// parts' to undo that"): every part the decal reaches shows it, lenses and lights stay left out as on a new one.</summary>
    internal static string AllParts()
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      var lights = LightsMask();
      if ((int)t.BodyPartMask == 0 && (int)t.MaterialTypeMask == lights)
      {
        return "The decal shows on all parts already";
      }
      t.BodyPartMask = (MaskFlag32)0;
      t.MaterialTypeMask = (MaskFlag32)lights;
      Fitted[FitKey(t)] = 0; // (moves keep it, KeepsMasks)
      Rebake();
      return "The decal shows on all parts again";
    }

    /// <summary>In and Out: the decal moves along its own facing, into or off the surface (Shift: bigger steps). The offset is
    /// kept per place, and moving, turning or resizing (which centre the projection on the surface again) adds it back
    /// (Dan [RC], Dec 13: "the in and out thing resets when moving").</summary>
    internal static void Sink(int direction) => SinkBy((Native.KeyHeld(0x10) ? 0.05f : 0.01f) * direction);

    internal static void SinkBy(float step)
    {
      if (Blocked == "" && Changing(Picked) is { } t)
      {
        t.Position += t.Rotation * Vector3.forward * step;
        var (scheme, archetype) = (Working?.Identifier, Scene?._archetype?.Identifier ?? "");
        SetSink(scheme, archetype, t.TargetIdentifier, t.DecalStyleIdentifier, SinkOf(scheme, archetype, t.TargetIdentifier, t.DecalStyleIdentifier) + step);
        Rebake();
      }
    }

    // In and Out per place: "<scheme id>|<unit type>|<place>|<decal type>" -> metres along the decal's facing.
    static readonly Dictionary<string, float> Sunk = new();

    internal static float SinkOf(string? scheme, string archetype, string target, string style) =>
      Sunk.TryGetValue(scheme + "|" + archetype + "|" + target + "|" + style, out var s) ? s : 0f;

    internal static void SetSink(string? scheme, string archetype, string target, string style, float sink)
    {
      var key = scheme + "|" + archetype + "|" + target + "|" + style;
      if (Mathf.Abs(sink) < 1e-5f)
      {
        Sunk.Remove(key);
      }
      else
      {
        Sunk[key] = sink;
      }
    }

    /// <summary>A scheme's In and Out values, as a copy (EditWatch keeps them when an edit opens).</summary>
    internal static Dictionary<string, float> SinksOf(string scheme) =>
      Sunk.Where(kv => kv.Key.StartsWith(scheme + "|", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value);

    /// <summary>A discarded edit: the scheme's In and Out values as they were when it opened.</summary>
    internal static void PutSinksBack(string scheme, Dictionary<string, float> kept)
    {
      foreach (var key in Sunk.Keys.Where(k => k.StartsWith(scheme + "|", StringComparison.Ordinal)).ToList())
      {
        Sunk.Remove(key);
      }
      foreach (var (key, value) in kept)
      {
        Sunk[key] = value;
      }
    }

    /// <summary>The places fitted to a selection so far (one edit at a time, so all of them): EditWatch keeps a copy
    /// when an edit opens and puts it back at a Discard, so a fit made on the discarded copy doesn't stay.</summary>
    internal static Dictionary<string, int> FittedCopy() => new(Fitted);

    internal static void PutFittedBack(Dictionary<string, int> kept)
    {
      Fitted.Clear();
      foreach (var (key, value) in kept)
      {
        Fitted[key] = value;
      }
    }

    /// <summary>The picked unit's In and Out of a place, for FitDepth.</summary>
    internal static float SinkFor(ArmyPainterSerializedDecalTarget t) =>
      SinkOf(Working?.Identifier, Scene?._archetype?.Identifier ?? "", t.TargetIdentifier, t.DecalStyleIdentifier);

    /// <summary>A decal with colours of its own takes the army decal's colours again (Dan [RC], Dec 13: "how do you reset a
    /// decal to the default color"). It keeps its own symbol.</summary>
    internal static string ArmyColours()
    {
      if (Blocked != "" || Changing(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      if (!t.DecalStyleIdentifier.StartsWith(SymbolPrefix))
      {
        return "This decal uses the army decal's colours already";
      }
      if (Working?.DecalValues is not { } values || values._definedDecals is not { } defined
        || !defined.TryGetValue(t.DecalStyleIdentifier, out var style) || style == null)
      {
        return "Edit or create an advanced user scheme first";
      }
      DecalStore.MarkArmyColours(Working?.Identifier, t.DecalStyleIdentifier);
      if (FollowArmyColours(values, style) == 0)
      {
        return "This scheme has no army decal to take the colours from";
      }
      Plugin.Logger.LogInfo($"Decals: {t.TargetIdentifier} ({t.DecalStyleIdentifier}) takes the army decal's colours again");
      Rebake();
      DecalStore.RefreshSlots();
      return "This decal has the army decal's colours again";
    }

    internal static void Turn(int index, float degrees)
    {
      if (Changing(index) is { } t)
      {
        t.Rotation = t.Rotation * Quaternion.Euler(0, 0, degrees);
        DecalPlace.FitDepth(t);
        Rebake();
      }
    }

    // Sizes of hidden decals, to show them again at the same size (a hidden decal has scale 0 in the scheme).
    static readonly Dictionary<string, Vector3> HiddenSizes = new();

    internal static void Toggle(int index)
    {
      if (Changing(index) is not { } t)
      {
        return;
      }
      var key = t.TargetIdentifier + "|" + t.DecalStyleIdentifier;
      if (Hidden(index))
      {
        t.Scale = HiddenSizes.TryGetValue(key, out var s) ? s : Default(t)?.Scale ?? Vector3.one;
      }
      else
      {
        HiddenSizes[key] = t.Scale;
        t.Scale = Vector3.zero;
      }
      Rebake();
    }

    /// <summary>Back to how the decal was before this session's changes (the game's place for a new draft); a free place
    /// has nothing to go back to and is removed.</summary>
    internal static void Reset(int index)
    {
      if (At(index) is not { } t)
      {
        return;
      }
      Snapshot();
      SetSink(Working?.Identifier, Scene?._archetype?.Identifier ?? "", t.TargetIdentifier, t.DecalStyleIdentifier, 0);
      if (t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix) && Current().Targets is { } list && Working is { } w)
      {
        list.RemoveAt(index);
        Picked = Math.Max(0, Math.Min(Picked, list.Count - 1));
        if (t.DecalStyleIdentifier.StartsWith(SymbolPrefix) && w.DecalValues?._definedDecals is { } defined && !UsedElsewhere(t.DecalStyleIdentifier))
        {
          defined.Remove(t.DecalStyleIdentifier);
        }
        DecalStore.Touch(w, Scene?._archetype?.Identifier ?? "");
        Rebake();
        DecalStore.RefreshSlots();
        return;
      }
      if (Before.TryGetValue(t.Pointer, out var b))
      {
        (t.Position, t.Scale, t.Rotation, t.BendX, t.BendY, var stencil) = b;
        t.CustomStencilPattern = stencil;
      }
      else if (Default(t) is { } d)
      {
        t.Position = d.Position;
        t.Scale = d.Scale;
        t.Rotation = d.Rotation;
        t.BendX = d.BendX;
        t.BendY = d.BendY;
      }
      Rebake();
    }

    /// <summary>
    /// Places the unit's config defines that the scheme lacks (FentaRino, Dec 9: "add (existing decals, of the different
    /// groups)"): each place belongs to a decal style, and a scheme only gets the places of the styles its army base has
    /// (Andreas, Dec 8: Dark Angels give two decal places, Blood Ravens one).
    /// </summary>
    static List<(string Army, ArmyPainterDecalTarget Target)> Missing()
    {
      var result = new List<(string, ArmyPainterDecalTarget)>();
      var (_, have) = Current();
      var archetype = Scene?._archetype?.Identifier;
      if (have == null || string.IsNullOrEmpty(archetype))
      {
        return result;
      }
      var ids = new HashSet<string>();
      for (var i = 0; i < have.Count; i++)
      {
        ids.Add(have[i].TargetIdentifier + "|" + have[i].DecalStyleIdentifier);
      }
      // Every army base's setup of this unit (ArmyPainterRootSchemeData.Configs -> BasicModeSetup.DecalTargets).
      foreach (var (army, t) in ConfigTargets(archetype))
      {
        if (ids.Add(t.TargetIdentifier + "|" + t.DecalStyle))
        {
          result.Add((army, t));
        }
      }
      return result;
    }

    // The game's decal places per unit type, kept: the look through every loaded object took 50 ms, and the Studio panel
    // asked twice a second for the picked decal's name (Dan [RC]'s report, Dec 18: 69 ms twice a second in the Painter).
    // An empty answer (the data not loaded yet) is asked again after 10 s.
    static readonly Dictionary<string, (List<(string Army, ArmyPainterDecalTarget Target)> List, float At)> ConfigCache = new();

    static List<(string Army, ArmyPainterDecalTarget Target)> ConfigTargets(string archetype)
    {
      if (ConfigCache.TryGetValue(archetype, out var hit) && (hit.List.Count > 0 || Time.unscaledTime - hit.At < 10f)
        && hit.List.All(x => !x.Target.WasCollected))
      {
        return hit.List;
      }
      var list = ConfigTargetsNow(archetype).ToList();
      ConfigCache[archetype] = (list, Time.unscaledTime);
      return list;
    }

    static IEnumerable<(string Army, ArmyPainterDecalTarget Target)> ConfigTargetsNow(string archetype)
    {
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var root = o.Cast<ArmyPainterRootSchemeData>();
        var configs = root.Configs;
        for (var i = 0; configs != null && i < configs.Count; i++)
        {
          var c = configs[i];
          if (c?.Archetype?.Identifier != archetype)
          {
            continue;
          }
          var targets = c.BasicModeSetup?.DecalTargets;
          for (var j = 0; targets != null && j < targets.Count; j++)
          {
            if (targets[j] != null)
            {
              yield return (root.name, targets[j]);
            }
          }
        }
      }
    }

    /// <summary>The place picked to add.</summary>
    internal static int AddPick;

    static (string Army, ArmyPainterDecalTarget Target)? Adding()
    {
      var m = Missing();
      return m.Count == 0 ? null : m[(AddPick % m.Count + m.Count) % m.Count];
    }

    /// <summary>"Dark Angels" from "spm_darkangels" (BaseArmy).</summary>
    internal static string ArmyNameOf(string root) => ArmyName(root);

    /// <summary>"Dark Angels" from "spm_darkangels".</summary>
    static string ArmyName(string root)
    {
      var id = root.Contains('_') ? root[(root.IndexOf('_') + 1)..] : root;
      if (Armies.TryGetValue(id, out var name))
      {
        return name;
      }
      if (id.EndsWith("dynasty"))
      {
        id = id[..^"dynasty".Length];
        return char.ToUpperInvariant(id[0]) + id[1..] + " Dynasty";
      }
      return id.Length == 0 ? root : char.ToUpperInvariant(id[0]) + id[1..];
    }

    // Army bases whose ids run words together ("spm_darkangels").
    static readonly Dictionary<string, string> Armies = new()
    {
      ["darkangels"] = "Dark Angels", ["blacktemplars"] = "Black Templars", ["bloodravens"] = "Blood Ravens",
      ["bloodangels"] = "Blood Angels", ["whitescars"] = "White Scars", ["imperialfists"] = "Imperial Fists",
      ["ravenguard"] = "Raven Guard", ["spacewolves"] = "Space Wolves", ["evilsunz"] = "Evil Sunz",
      ["badmoons"] = "Bad Moons", ["bloodaxes"] = "Blood Axes", ["stygies8"] = "Stygies VIII",
      ["darkangel"] = "Dark Angels", ["bloodraven"] = "Blood Ravens", ["ironhands"] = "Iron Hands",
      ["honourmarking"] = "honour marking", ["clanemblem"] = "clan emblem", ["tyrannicwarveteran"] = "Tyrannic War veteran",
    };

    /// <summary>"Outrider raven wing icon" from "OutriderRavenWingIcon", "Chapter icon slot 1" from "ChapterIconSlot1".</summary>
    internal static string Words(string id)
    {
      var sb = new System.Text.StringBuilder();
      for (var i = 0; i < id.Length; i++)
      {
        var c = id[i];
        if (c == '_')
        {
          sb.Append(' ');
          continue;
        }
        var prev = i > 0 ? id[i - 1] : ' ';
        var starts = i > 0 && prev != '_' && (char.IsUpper(c) && !char.IsUpper(prev) || char.IsDigit(c) && !char.IsDigit(prev));
        if (starts)
        {
          sb.Append(' ');
        }
        sb.Append(sb.Length == 0 ? c : char.IsUpper(c) && (i + 1 >= id.Length || !char.IsUpper(id[i + 1])) ? char.ToLowerInvariant(c) : c);
      }
      return sb.ToString();
    }

    /// <summary>Buildings (round 2, Dec 20): the game bakes decals into a unit's own textures, and a building has no
    /// such bake (simple paint: three flat colours), so a decal has nothing to land in.</summary>
    internal const string OnBuilding = "Decals go on units only: buildings have no decal bake in the game (yet).";

    static string AddBlocked =>
      BuildingColours.BuildingOnShow ? OnBuilding
      : Working is not { } s ? "Open the Painter first."
      : s.IsRoot || Painter?.InEditMode != true ? "Edit or create an advanced user scheme to add decals."
      : "";

    internal static string AddBlockedText => AddBlocked;

    internal static bool HasPicked => At(Picked) != null;

    internal static ArmyPainterSerializedDecalTarget? PickedPlace => At(Picked);

    internal static bool PickedIsFree => At(Picked)?.TargetIdentifier?.StartsWith(DecalPlace.FreePrefix) == true;

    /// <summary>The picked place moved to a point and facing of the model (DecalPlace: Move to click).</summary>
    internal static string MovePicked(Vector3 position, Quaternion rotation)
    {
      if (Changing(Picked) is not { } t)
      {
        return "Pick a decal first";
      }
      t.Position = position;
      t.Rotation = rotation;
      // A place kept to the Painter's selection keeps it (Andreas, Dec 10: "the moment you move the decal again, its all
      // over the place once more"). Otherwise it covers the clicked part, as the game's places cover only their own (a
      // shoulder pad), and leaves out lights, lenses and eyes (a move used to clear that, so dragged decals covered eye
      // lenses again).
      if (!KeepsMasks(t))
      {
        t.BodyPartMask = DecalPlace.OnlyClickedPart();
        t.MaterialTypeMask = (MaskFlag32)LightsMask();
      }
      DecalPlace.FitDepth(t, true);
      Rebake();
      return $"Moved {Name(Picked)}";
    }

    // Places fitted to the Painter's selection (unit and place id -> the body mask the fit gave).
    static readonly Dictionary<string, int> Fitted = new();

    static string FitKey(ArmyPainterSerializedDecalTarget t) => (Scene?._archetype?.Identifier ?? "") + "|" + t.TargetIdentifier;

    /// <summary>The place's masks were set by the player (Only on the selected parts): moves keep them. A place of
    /// yours that keeps fewer than half the material types was fitted (as saved and loaded again).</summary>
    internal static bool KeepsMasks(ArmyPainterSerializedDecalTarget t)
    {
      if (Fitted.TryGetValue(FitKey(t), out var body) && body == (int)t.BodyPartMask)
      {
        return true;
      }
      var kept = 0;
      for (var keeps = ~(int)t.MaterialTypeMask; keeps != 0; keeps &= keeps - 1)
      {
        kept++;
      }
      return t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix) && kept < 16;
    }

    /// <summary>A new place of a style where the player clicked (DecalPlace: Place). It copies one of the unit's places
    /// (colours, stencil, battle role settings) and covers every part, so it lands on whatever it's projected on.</summary>
    /// <summary>A decal placed on a body part the game already has a decal place on (shoulder pad, knee) takes that
    /// place's direction, as long as it faces the same way as the click (Dan [RC], Dec 10: an added decal deforms where
    /// the game's own doesn't, "maybe the way they are applied is from a focal point"). Otherwise the click's own.</summary>
    internal static Quaternion AlignToGamePlace(Quaternion rotation)
    {
      if (DecalPlace.LastPart is not { } part || Current().Targets is not { } list)
      {
        return rotation;
      }
      var forward = rotation * Vector3.forward;
      Quaternion? best = null;
      var bestDot = 0.5f;
      void Consider(Quaternion r, int keeps)
      {
        // Either way along the facing: the projection reaches both sides (the Terminator's chapter icon looks out of
        // its pad, the Intercessor's into it).
        var dot = Mathf.Abs(Vector3.Dot(r * Vector3.forward, forward));
        if (keeps == 1 << part.x && dot > bestDot)
        {
          bestDot = dot;
          best = r;
        }
      }
      // The unit's places on that body part alone (the mask skips every body part but this one), hidden ones too: a
      // decal placed over a hidden original takes its direction (Andreas, Dec 10: the custom emblem on a pauldron
      // "still is skewed unlike the original one").
      for (var i = 0; i < list.Count; i++)
      {
        var t = list[i];
        if (t != null && !t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
        {
          Consider(t.Rotation, ~(int)t.BodyPartMask);
        }
      }
      // The places the army bases give the unit (a base that doesn't define the style shows none of them).
      if (best == null)
      {
        foreach (var (_, t) in ConfigTargets(Scene?._archetype?.Identifier ?? ""))
        {
          var flags = t.Mask?.SelectedBodyPartFlags;
          var keeps = 0;
          for (var b = 0; flags != null && b < flags.Count && b < 32; b++)
          {
            keeps |= flags[b] ? 1 << b : 0;
          }
          Consider(t.Rotation, keeps);
        }
      }
      return best ?? rotation;
    }

    /// <summary>A decal type of the scheme has a symbol the game can draw.</summary>
    internal static bool HasSymbol(ArmyPainterSchemeDecalValues values, string style) =>
      values._definedDecals is { } defined && defined.TryGetValue(style, out var s) && !string.IsNullOrEmpty(s?.PickableDecalId)
      && (Painter?.ArmyPainterSchemeService is not { } svc || svc.TryGetPickableDecal(s!.PickableDecalId, out var pick) && pick != null);

    internal static string AddFree(string style, Vector3 position, Quaternion rotation, ArmyPainterSerializedDecalTarget? like = null, bool linked = false)
    {
      var (_, list) = Current();
      var archetype = Scene?._archetype?.Identifier ?? "";
      // A unit the army gives no decal places (Chaplain, Librarian: Dan [RC], Dec 15) gets a list of its own.
      if (list == null && AddBlocked == "" && Working?.DecalValues is { } v && archetype != "")
      {
        list = EnsureData(v, archetype);
      }
      if (list == null || Working is not { } w)
      {
        return AddBlocked != "" ? AddBlocked : "This unit can't take decals in this scheme";
      }
      if (style == "")
      {
        return "This scheme defines no decal styles";
      }
      var made = Free(w.DecalValues, list, archetype, style);
      if (made == null)
      {
        return "This unit has no decal to copy";
      }
      Snapshot();
      // A new decal of an own type starts with its own copy of it (one type per decal: Unlink); a linked copy shares it.
      made.DecalStyleIdentifier = linked ? style : CopyOwnType(w.DecalValues, style, made.TargetIdentifier) ?? style;
      made.Position = position;
      made.Rotation = rotation;
      // A copy of the picked decal (Andreas, Dec 18: "how to just copy-paste the existing one"): its size, flip, tiling,
      // bend, symbol and finish.
      if (like != null)
      {
        made.Scale = like.Scale;
        made.Tiling = like.Tiling;
        made.BendX = like.BendX;
        made.BendY = like.BendY;
        made.CustomStencilPattern = like.CustomStencilPattern;
        made.UseInvertedColors = like.UseInvertedColors;
        DecalFinish.CopyTo(archetype, like.TargetIdentifier, like.DecalStyleIdentifier, archetype, made.TargetIdentifier, made.DecalStyleIdentifier);
      }
      DecalPlace.FitDepth(made, true);
      list.Add(made);
      Picked = list.Count - 1;
      DecalStore.Touch(w, archetype);
      // The scheme's army-wide type shows no symbol (chapter icon cleared): a new decal of it is there but can't be seen
      // (DblArchangel, Dec 27: "nothing happens"). It gets the first symbol of the list as its own.
      var blank = like == null && !HasSymbol(w.DecalValues, made.DecalStyleIdentifier) && Symbols() is { Count: > 0 } symbols
        && OwnTypeFor(w.DecalValues, made, archetype, symbols[0].Identifier) is { } shown ? shown : null;
      if (blank != null)
      {
        made.DecalStyleIdentifier = blank;
        made.CustomStencilPattern = "";
        SymbolLibrary.Share(false);
      }
      Rebake();
      DecalStore.RefreshSlots();
      if (blank != null)
      {
        return $"Placed with the symbol {SymbolLabel(0)}, as this army has no icon of its own; pick another below";
      }
      return like == null ? $"Placed {Words(style)}; move, resize or turn it below"
        : linked ? $"Linked copy placed: it shares the symbol and colours with {UseCount(w.DecalValues, made.DecalStyleIdentifier, made)} other decal(s)"
        : "Copy placed, with colours of its own";
    }

    /// <summary>
    /// The picked decal one layer up (1) or down (-1) among this unit's decals (Andreas, Dec 18: "an option to layer decals
    /// / control which one is where so ... the heart comes out on top of the check-mark"). The game draws a unit's decals
    /// one after another in the order of its list, so the last one lies on top where they overlap.
    /// </summary>
    internal static string LayerBy(int by)
    {
      if (Blocked != "" || Current().Targets is not { } list || At(Picked) is not { } t)
      {
        return Blocked != "" ? Blocked : "Pick a decal first";
      }
      var to = Picked + by;
      if (to < 0 || to >= list.Count)
      {
        return by > 0 ? "It's on top already" : "It's at the bottom already";
      }
      Snapshot();
      list.RemoveAt(Picked);
      list.Insert(to, t);
      Picked = to;
      if (Working is { } w && Scene?._archetype?.Identifier is { Length: > 0 } archetype)
      {
        DecalStore.Touch(w, archetype);
      }
      Rebake();
      DecalStore.RefreshSlots();
      return LayerText;
    }

    internal static string LayerText => PickedPlace != null && Count > 0
      ? $"Layer {Picked + 1}/{Count}{(Count > 1 && Picked == Count - 1 ? " top" : "")}"
      : "Layer";

    /// <summary>
    /// A copy of the picked decal on the unit's other side (Andreas, Dec 13: "I don't see a decal mirroring option"): the
    /// position across the unit's left-right plane (model x = 0) and the turn mirrored the same way, so the symbol still
    /// reads the right way round; size, depth, bend, tiling and symbol as the original.
    /// </summary>
    internal static string MirrorCopy()
    {
      if (Blocked != "")
      {
        return Blocked;
      }
      var (_, list) = Current();
      var archetype = Scene?._archetype?.Identifier ?? "";
      if (list == null || Working is not { } w)
      {
        return "Edit or create an advanced user scheme to add decals.";
      }
      if (At(Picked) is not { } t)
      {
        return "Pick a decal first";
      }
      var made = Free(w.DecalValues, list, archetype, t.DecalStyleIdentifier);
      if (made == null)
      {
        return "This unit has no decal to copy";
      }
      Snapshot();
      var p = t.Position;
      var q = t.Rotation;
      // A symbol of its own: the copy gets its own type with the same symbol and colours, not the original's (they were
      // linked, Dan [RC], Dec 15).
      made.DecalStyleIdentifier = CopyOwnType(w.DecalValues, t.DecalStyleIdentifier, made.TargetIdentifier) ?? t.DecalStyleIdentifier;
      DecalFinish.CopyTo(archetype, t.TargetIdentifier, t.DecalStyleIdentifier, archetype, made.TargetIdentifier, made.DecalStyleIdentifier);
      made.Position = new Vector3(-p.x, p.y, p.z);
      made.Rotation = new Quaternion(q.x, -q.y, -q.z, q.w);
      made.Scale = t.Scale;
      made.BendX = t.BendX;
      made.BendY = t.BendY;
      made.Tiling = t.Tiling;
      made.CustomStencilPattern = t.CustomStencilPattern;
      made.UseInvertedColors = t.UseInvertedColors;
      // The original's depth as it is: a depth fit from the mirrored spot pulled the copy off the shoulder (Dec 13 test).
      list.Add(made);
      Picked = list.Count - 1;
      DecalStore.Touch(w, archetype);
      Rebake();
      DecalStore.RefreshSlots();
      return Math.Abs(p.x) < 0.01f
        ? "Mirrored copy added, but the decal sits on the middle line: move it to one side"
        : "Mirrored copy added on the other side; move or turn it below if the sides differ";
    }

    /// <summary>
    /// The picked decal on every other unit of the army (Andreas, Dec 13: "if you place a kneepad decal to apply it to
    /// all units"). Units differ in shape, so the decal is measured from the nearest of this unit's own decal places (the
    /// game's knee, shoulder or chest place) and laid at the same spot relative to the place of the same name on each
    /// other unit, scaled by how big that place is there. Units without such a place are skipped and named.
    /// </summary>
    internal static string CopyToAllUnits()
    {
      if (Blocked != "")
      {
        return Blocked;
      }
      var (_, list) = Current();
      var archetype = Scene?._archetype?.Identifier ?? "";
      if (list == null || Working is not { } w || w.DecalValues is not { } values)
      {
        return "Edit or create an advanced user scheme to add decals.";
      }
      if (At(Picked) is not { } t)
      {
        return "Pick a decal first";
      }
      // The unit's own places, nearest first: a unit without the first one is measured from the next (Dec 29: the chapter icon went to
      // 5 of 22 units, because it was measured from the squad marking on the other shoulder and nothing else).
      var near = new List<(ArmyPainterSerializedDecalTarget Place, float D)>();
      for (var i = 0; i < list.Count; i++)
      {
        var a = list[i];
        if (a == null || a.Pointer == t.Pointer || a.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
        {
          continue;
        }
        near.Add((a, (a.Position - t.Position).magnitude));
      }
      near.Sort((x, y) => x.D.CompareTo(y.D));
      // One of the game's own places: the other units have it too, so theirs takes this one's symbol, colours and size.
      var gamePlace = !t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix);
      Vector3? stock = null;
      if (gamePlace)
      {
        foreach (var (_, c) in ConfigTargets(archetype))
        {
          if (c?.TargetIdentifier == t.TargetIdentifier)
          {
            stock = c.Scale;
            break;
          }
        }
      }
      if (near.Count == 0 && !gamePlace)
      {
        return "This unit has none of the game's decal places to measure from";
      }
      static float Size(Vector3 s) => (Mathf.Abs(s.x) + Mathf.Abs(s.y)) / 2f;
      var done = new List<string>();
      var skipped = new List<string>();
      var dict = values._archetypeDecalTargets;
      if (dict == null)
      {
        return "This scheme holds no other units' decals";
      }
      var keys = new List<string>();
      foreach (var kv in dict)
      {
        keys.Add(kv.Key);
      }
      Snapshot(true);
      foreach (var key in keys)
      {
        if (key == archetype || !dict.TryGetValue(key, out var data) || data?._decalTargets?.Writable is not { } other)
        {
          continue;
        }
        if (gamePlace && Same(other, t) is { } its)
        {
          its.DecalStyleIdentifier = CopyOwnType(values, t.DecalStyleIdentifier, its.TargetIdentifier) ?? t.DecalStyleIdentifier;
          if (stock is { } normal)
          {
            its.Scale *= Mathf.Clamp(Size(t.Scale) / Mathf.Max(0.001f, Size(normal)), 0.1f, 10f);
          }
          its.BendX = t.BendX;
          its.BendY = t.BendY;
          its.Tiling = t.Tiling;
          its.CustomStencilPattern = t.CustomStencilPattern;
          its.UseInvertedColors = t.UseInvertedColors;
          DecalFinish.CopyTo(archetype, t.TargetIdentifier, t.DecalStyleIdentifier, key, its.TargetIdentifier, its.DecalStyleIdentifier);
          DecalStore.Touch(w, key);
          done.Add(key);
          continue;
        }
        ArmyPainterSerializedDecalTarget? match = null;
        ArmyPainterSerializedDecalTarget? anchor = null;
        foreach (var (place, _) in near)
        {
          if (Same(other, place) is { } found)
          {
            (match, anchor) = (found, place);
            break;
          }
        }
        if (match == null || anchor == null)
        {
          skipped.Add(key);
          continue;
        }
        var inv = Quaternion.Inverse(anchor.Rotation);
        var relPos = inv * (t.Position - anchor.Position);
        var relRot = inv * t.Rotation;
        var k = Mathf.Clamp(Size(match.Scale) / Mathf.Max(0.001f, Size(anchor.Scale)), 0.5f, 2.5f);
        var made = Free(values, other, key, t.DecalStyleIdentifier);
        if (made == null)
        {
          skipped.Add(key);
          continue;
        }
        // Each copy with its own type (same symbol and colours) when the original has one: they were linked.
        made.DecalStyleIdentifier = CopyOwnType(values, t.DecalStyleIdentifier, made.TargetIdentifier) ?? t.DecalStyleIdentifier;
        made.Position = match.Position + match.Rotation * (relPos * k);
        made.Rotation = match.Rotation * relRot;
        made.Scale = t.Scale * k;
        made.BendX = t.BendX;
        made.BendY = t.BendY;
        made.Tiling = t.Tiling;
        made.CustomStencilPattern = t.CustomStencilPattern;
        made.UseInvertedColors = t.UseInvertedColors;
        other.Add(made);
        DecalFinish.CopyTo(archetype, t.TargetIdentifier, t.DecalStyleIdentifier, key, made.TargetIdentifier, made.DecalStyleIdentifier);
        DecalStore.Touch(w, key);
        done.Add(key);
      }
      DecalStore.Touch(w, archetype);
      Rebake();
      DecalStore.RefreshSlots();
      if (done.Count == 0)
      {
        return "No other unit has a place like it to copy it to";
      }
      return $"Copied to {done.Count} units ({UnitNames(done)})"
        + (skipped.Count > 0 ? $"; not on {UnitNames(skipped)} (no place like it there)" : "") + ". Save the scheme to keep them.";
    }

    /// <summary>A unit's place of the same name, else one of the same decal type on the same side.</summary>
    static ArmyPainterSerializedDecalTarget? Same(Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> other, ArmyPainterSerializedDecalTarget place)
    {
      for (var i = 0; i < other.Count; i++)
      {
        if (other[i]?.TargetIdentifier == place.TargetIdentifier)
        {
          return other[i];
        }
      }
      var side = Side(place.TargetIdentifier);
      for (var i = 0; i < other.Count; i++)
      {
        var o = other[i];
        if (o != null && !o.TargetIdentifier.StartsWith(DecalPlace.FreePrefix) && o.DecalStyleIdentifier == place.DecalStyleIdentifier && Side(o.TargetIdentifier) == side)
        {
          return o;
        }
      }
      return null;
    }

    static string Side(string id) =>
      id.Contains("Left", StringComparison.OrdinalIgnoreCase) || id.EndsWith("_L") ? "L"
      : id.Contains("Right", StringComparison.OrdinalIgnoreCase) || id.EndsWith("_R") ? "R" : "";

    /// <summary>A free place of a style: a copy of the unit's place of that style (else any of its places, else a place
    /// from an army's config), with a new id, every part in its masks and a shallow projection.</summary>
    internal static ArmyPainterSerializedDecalTarget? Free(ArmyPainterSchemeDecalValues values, Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> list, string archetype, string style, string? id = null)
    {
      ArmyPainterSerializedDecalTarget? template = null;
      for (var i = 0; i < list.Count && template == null; i++)
      {
        if (list[i].DecalStyleIdentifier == style && !list[i].TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
        {
          template = list[i];
        }
      }
      for (var i = 0; i < list.Count && template == null; i++)
      {
        template = list[i];
      }
      if (template == null)
      {
        foreach (var (_, t) in ConfigTargets(archetype))
        {
          template = Make(values, t);
          if (template != null)
          {
            break;
          }
        }
      }
      // A unit without decal places of its own (heroes: Chaplain, Librarian): another unit's place of the style, else
      // any, gives the size; the spot comes from the click.
      if (template == null && values._archetypeDecalTargets is { } byUnit)
      {
        ArmyPainterSerializedDecalTarget? any = null;
        foreach (var kv in byUnit)
        {
          var other = kv.Value?._decalTargets?.Writable;
          for (var i = 0; other != null && i < other.Count && template == null; i++)
          {
            var o = other[i];
            if (o == null || Mathf.Abs(o.Scale.x) <= 0.01f)
            {
              continue;
            }
            any ??= o;
            if (o.DecalStyleIdentifier == style && !o.TargetIdentifier.StartsWith(DecalPlace.FreePrefix))
            {
              template = o;
            }
          }
          if (template != null)
          {
            break;
          }
        }
        template ??= any;
      }
      if (template == null)
      {
        return null;
      }
      id ??= DecalPlace.DevId;
      var n = 1;
      while (id == null)
      {
        var candidate = DecalPlace.FreePrefix + n++;
        var taken = false;
        for (var i = 0; i < list.Count; i++)
        {
          taken |= list[i].TargetIdentifier == candidate;
        }
        id = taken ? null : candidate;
      }
      var same = template.DecalStyleIdentifier == style;
      // A flipped template (negative width or height) gives its size only: a new decal starts unflipped.
      var size = Mathf.Abs(template.Scale.x) > 0.01f
        ? new Vector3(Mathf.Abs(template.Scale.x), Mathf.Abs(template.Scale.y), Mathf.Abs(template.Scale.z))
        : new Vector3(0.4f, 0.4f, 0.6f);
      if (!same)
      {
        // Another type's place gives the size only, square: a stripe (Knight Castellan: 10.4 x 1.5, tiled twice) made
        // every new symbol stretched and repeated (Andreas, Dec 10: "triples it and stretches it").
        var side = Mathf.Min(Mathf.Abs(size.x), Mathf.Abs(size.y));
        size = new Vector3(side, side, side);
      }
      // Another unit's size on a Titan is a speck (God Machines, Dec 30: 40 cm on the Reaver's 35 m, and the Ork walkers
      // carry the Gorkanaut's places): at least a twelfth of its length, unless the player's own decal gave the size.
      if (!template.TargetIdentifier.StartsWith(DecalPlace.FreePrefix) && DecalPlace.ModelLength() is var tall && tall > 12f && tall / 12f is var least && Mathf.Min(size.x, size.y) < least)
      {
        size *= least / Mathf.Max(0.01f, Mathf.Min(size.x, size.y));
      }
      return new ArmyPainterSerializedDecalTarget
      {
        TargetIdentifier = id,
        DecalStyleIdentifier = style,
        Position = template.Position,
        Rotation = template.Rotation,
        Scale = new Vector3(size.x, size.y, Depth(size)),
        BendX = 0,
        BendY = 0,
        Tiling = same ? template.Tiling : Vector2.zero,
        ColorR = template.ColorR,
        ColorG = template.ColorG,
        ColorB = template.ColorB,
        ColorA = template.ColorA,
        UseInvertedColors = same && template.UseInvertedColors,
        CustomStencilPattern = same ? template.CustomStencilPattern : "",
        BattleRoleScaleMultiplier = template.BattleRoleScaleMultiplier,
        HasBattleRoleOffset = false,
        // The masks list the parts a decal skips (the game's chapter icon: FFFFFFEF, body part 4 only; Dec 9 test).
        MaterialTypeMask = DecalPlace.DevMask == "template" ? template.MaterialTypeMask : (MaskFlag32)LightsMask(),
        BodyPartMask = DecalPlace.DevMask == "template" ? template.BodyPartMask : DecalPlace.OnlyClickedPart(),
      };
    }

    /// <summary>The material types a new decal leaves out: lights, lenses and eyes (the resource library's glass_* and
    /// eyes; InQuisition, Dec 10: "any model with a light the decal should ignore").</summary>
    internal static int LightsMask()
    {
      var bakers = Scene?._bakers;
      var names = bakers != null && bakers.Count > 0 ? bakers[0]?.Library?._materialTypeMapping : null;
      var mask = 0;
      for (var i = 0; names != null && i < names.Length && i < 32; i++)
      {
        var n = names[i] ?? "";
        if (n.StartsWith("glass") || n == "eyes")
        {
          mask |= 1 << i;
        }
      }
      return mask;
    }

    /// <summary>How deep a place projects: as deep as the game's own (1.5 times their width, centred on the surface; 0.7.1
    /// made new places 0.1 to 0.3 deep and symbols faded or vanished on curved plates, Dec 10).</summary>
    internal static float Depth(Vector3 size) => Mathf.Max(size.z, 1.5f * Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.y)), 0.3f);

    // Another army's decal type on every unit (Discord, Dec 10: the Black Templars' cross on the knees of intercessors and
    // terminators; Andreas: "use any decal of the faction for any scheme ... regardless of the base template"). Each army
    // base brings decal types of its own with the game's places for them (Dark Angels: a knee icon, a double arrow); the
    // type joins the scheme and its places go on every unit that has them (DecalStore lays them as each unit's decals are
    // built). The Painter then lists it under All decal slots, where one symbol and colours serve every unit.
    internal readonly record struct ArmyType(string Army, string Style, ArmyPainterDecalStyleDefinition Definition);

    static List<ArmyType>? _armyTypes;
    static string _armyTypesFor = "";
    internal static int ArmyPick;

    internal static List<ArmyType> ArmyTypes()
    {
      var w = Working;
      var archetype = Scene?._archetype?.Identifier ?? "";
      var faction = archetype.Contains('_') ? archetype[..(archetype.IndexOf('_') + 1)] : "";
      var key = (w?.Identifier ?? "") + "|" + faction;
      if (_armyTypes != null && _armyTypesFor == key)
      {
        return _armyTypes.Where(t => w?.DecalValues?._definedDecals?.ContainsKey(t.Style) != true).ToList();
      }
      var list = new List<ArmyType>();
      var seen = new HashSet<string>();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var root = o.Cast<ArmyPainterRootSchemeData>();
        if (faction == "" || !root.name.StartsWith(faction))
        {
          continue;
        }
        var used = new HashSet<string>();
        var configs = root.Configs;
        for (var i = 0; configs != null && i < configs.Count; i++)
        {
          var targets = configs[i]?.BasicModeSetup?.DecalTargets;
          for (var j = 0; targets != null && j < targets.Count; j++)
          {
            used.Add(targets[j]?.DecalStyle ?? "");
          }
        }
        var types = root.DecalTypes;
        for (var i = 0; types != null && i < types.Count; i++)
        {
          var d = types[i];
          if (d == null || d.DecalType != ArmyPainterDecalType.StaticDecal || !used.Contains(d.Identifier) || !seen.Add(d.Identifier))
          {
            continue;
          }
          list.Add(new ArmyType(root.name, d.Identifier, d));
        }
      }
      _armyTypes = list.OrderBy(t => t.Army).ThenBy(t => t.Style).ToList();
      _armyTypesFor = key;
      return _armyTypes.Where(t => w?.DecalValues?._definedDecals?.ContainsKey(t.Style) != true).ToList();
    }

    internal static string ArmyTypeName
    {
      get
      {
        if (AddBlocked != "")
        {
          return "";
        }
        var list = ArmyTypes();
        if (list.Count == 0)
        {
          return "No other army decal types";
        }
        var t = list[(ArmyPick % list.Count + list.Count) % list.Count];
        return $"{Words(t.Style)} ({ArmyName(t.Army)})";
      }
    }

    internal static void ArmyPickBy(int by) => ArmyPick += by;

    /// <summary>The Painter's names of units ("Assault Intercessor" for spm_asintercessor).</summary>
    static string UnitNames(IEnumerable<string> archetypes)
    {
      var names = new Dictionary<string, string>();
      if (Painter?._currentConfigDataDictionary is { } configs)
      {
        foreach (var kv in configs)
        {
          if (kv.Value?.Identifier is { } id)
          {
            names.TryAdd(id, kv.Key);
          }
        }
      }
      return string.Join(", ", archetypes.Select(a => names.TryGetValue(a, out var n) ? n : a));
    }

    /// <summary>The units (archetypes) the army base gives a place of the type.</summary>
    internal static List<string> ArmyTypeUnits(ArmyType t)
    {
      var units = new List<string>();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var root = o.Cast<ArmyPainterRootSchemeData>();
        var configs = root.name == t.Army ? root.Configs : null;
        for (var i = 0; configs != null && i < configs.Count; i++)
        {
          var targets = configs[i]?.BasicModeSetup?.DecalTargets;
          for (var j = 0; targets != null && j < targets.Count; j++)
          {
            if (targets[j]?.DecalStyle == t.Style && configs[i].Archetype?.Identifier is { } a && !units.Contains(a))
            {
              units.Add(a);
            }
          }
        }
      }
      return units;
    }

    /// <summary>The picked army decal type joins the scheme, its places go on the unit on show now and on every other
    /// unit as its decals are built.</summary>
    internal static string AddArmyType()
    {
      if (AddBlocked is { Length: > 0 } why)
      {
        return why;
      }
      var list = ArmyTypes();
      if (list.Count == 0 || Working is not { } w || w.DecalValues is not { } values)
      {
        return "No other army decal types";
      }
      var t = list[(ArmyPick % list.Count + list.Count) % list.Count];
      Snapshot();
      if (Undos.Count > 0)
      {
        Undos[^1].ArmyStyle = t.Style;
      }
      var style = values.GetOrCreateDecalDefinition(t.Definition);
      if (style != null)
      {
        // Editable in the Painter's own slot (symbol and colours for every unit at once).
        style.AllowEdit = true;
      }
      DecalStore.AddArmyType(w, t.Army, t.Style);
      var archetype = Scene?._archetype?.Identifier ?? "";
      var added = Current().Targets is { } places ? DecalStore.LayArmyType(values, archetype, t.Army, t.Style, places) : 0;
      // Marks the edit, so saving the scheme puts the type on record (Dec 10: a save with only a type added kept nothing).
      if (archetype != "")
      {
        DecalStore.Touch(w, archetype);
      }
      Rebake();
      DecalStore.RefreshSlots();
      return $"{Words(t.Style)} of {ArmyName(t.Army)} added on {UnitNames(ArmyTypeUnits(t))}{(added == 0 ? " (this unit has no place for it)" : "")}; set its symbol and colours in the Army-wide decals tab";
    }

    internal static string AddName => AddBlocked != "" ? "" : Adding() is { } a ? $"Add: {Words(a.Target.DecalStyle)} ({ArmyName(a.Army)})" : "No other decals for this unit";

    internal static void AddPickBy(int by) => AddPick += by;

    /// <summary>The picked place joins the scheme: its style defined in the scheme, the place made by the game's own setup.</summary>
    internal static string AddPlace()
    {
      if (AddBlocked is { Length: > 0 } why)
      {
        return why;
      }
      if (Adding() is not { } a)
      {
        return "No other decals for this unit";
      }
      var t = a.Target;
      var (_, list) = Current();
      var archetype = Scene?._archetype?.Identifier ?? "";
      if (list == null || Make(Working!.DecalValues, t) is not { } made)
      {
        return $"The game made no place for {t.TargetIdentifier} ({t.DecalStyle})";
      }
      list.Add(made);
      Picked = list.Count - 1;
      DecalStore.Touch(Working!, archetype, t.TargetIdentifier, t.DecalStyle, a.Army);
      Rebake();
      return $"Added {Words(t.DecalStyle)} from {ArmyName(a.Army)}";
    }

    /// <summary>A scheme place from an army base's config place (DecalStore: added places after a game start).</summary>
    internal static ArmyPainterSerializedDecalTarget? MakePlace(ArmyPainterSchemeDecalValues values, string army, string archetype, string target, string style)
    {
      foreach (var (root, t) in ConfigTargets(archetype))
      {
        if (root == army && t.TargetIdentifier == target && t.DecalStyle == style)
        {
          return Make(values, t);
        }
      }
      return null;
    }

    /// <summary>The style defined in the scheme, then the place made by the game's own setup
    /// (ArmyPainterArchetypeDecalData.SetupData turns config places into scheme places: mask, colours, battle role offset).</summary>
    static ArmyPainterSerializedDecalTarget? Make(ArmyPainterSchemeDecalValues values, ArmyPainterDecalTarget t)
    {
      if (FindStyle(t.DecalStyle) is not { } style)
      {
        return null;
      }
      values.GetOrCreateDecalDefinition(style);
      var made = new ArmyPainterArchetypeDecalData();
      var one = new Il2CppSystem.Collections.Generic.List<ArmyPainterDecalTarget>();
      one.Add(t);
      made.SetupData(one);
      var created = made._decalTargets?.Writable;
      return created == null || created.Count == 0 ? null : created[0];
    }

    static ArmyPainterDecalStyleDefinition? FindStyle(string id)
    {
      ArmyPainterDecalStyleDefinition? any = null;
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var types = o.Cast<ArmyPainterRootSchemeData>().DecalTypes;
        for (var i = 0; types != null && i < types.Count; i++)
        {
          if (types[i]?.Identifier == id)
          {
            if (types[i].UserCanEdit)
            {
              return types[i];
            }
            any ??= types[i];
          }
        }
      }
      return any;
    }

    /// <summary>For the dev bridge: the unit's decal places as its config defines them (all armies), next to the styles the
    /// scheme defines and the places the scheme has.</summary>
    internal static string DescribeConfig()
    {
      var lines = new List<string>();
      var config = Painter?._currentBaseSchemeConfig;
      var targets = config?.DecalTargets;
      lines.Add($"config targets of {Scene?._archetype?.Identifier}: {targets?.Count ?? -1}");
      for (var i = 0; targets != null && i < targets.Count; i++)
      {
        var t = targets[i];
        lines.Add($"  {t.TargetIdentifier} style {t.DecalStyle} pos {t.Position} scale {t.Scale} custom '{t.CustomDecalPattern}' inverted {t.UseInvertedDecalColor}");
      }
      var defined = Working?.DecalValues?._definedDecals;
      var ids = new List<string>();
      if (defined != null)
      {
        foreach (var kv in defined)
        {
          ids.Add(kv.Key);
        }
      }
      lines.Add("scheme styles: " + string.Join(", ", ids));
      foreach (var (army, t) in ConfigTargets(Scene?._archetype?.Identifier ?? ""))
      {
        lines.Add($"  {army}: {t.TargetIdentifier} style {t.DecalStyle}");
      }
      var missing = Missing();
      lines.Add($"addable: {string.Join(", ", missing.Select(m => ArmyName(m.Army) + " " + m.Target.TargetIdentifier + " " + m.Target.DecalStyle))}");
      var (_, list) = Current();
      for (var i = 0; list != null && i < list.Count; i++)
      {
        lines.Add($"  place {list[i].TargetIdentifier} style {list[i].DecalStyleIdentifier}");
      }
      return string.Join("\n", lines);
    }

    /// <summary>For the dev bridge: every army base (root scheme) and its decal styles. A unit's decal place shows only
    /// when the scheme's base defines its style (Andreas, Dec 8: Dark Angels as a base give two decal places, Blood Ravens
    /// one).</summary>
    internal static string DescribeStyles()
    {
      var lines = new List<string>();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var r = o.Cast<ArmyPainterRootSchemeData>();
        var types = r.DecalTypes;
        var ids = new List<string>();
        for (var i = 0; types != null && i < types.Count; i++)
        {
          ids.Add($"{types[i].Identifier}:{types[i].DecalType}{(types[i].UserCanEdit ? "" : " locked")}");
        }
        lines.Add($"{r.name}: {string.Join(", ", ids)}");
      }
      return lines.Count == 0 ? "no root schemes loaded" : string.Join("\n", lines);
    }

    /// <summary>A test: another base's decal style added to the scheme being edited, so the unit's places for that style
    /// show too.</summary>
    internal static string AddStyle(string id)
    {
      if (Blocked is { Length: > 0 } why)
      {
        return why;
      }
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var types = o.Cast<ArmyPainterRootSchemeData>().DecalTypes;
        for (var i = 0; types != null && i < types.Count; i++)
        {
          if (types[i].Identifier == id)
          {
            Working!.DecalValues.GetOrCreateDecalDefinition(types[i]);
            Rebake();
            return "added " + id + "\n" + Describe();
          }
        }
      }
      return "no style " + id;
    }

    /// <summary>For the dev bridge: every decal place of the unit on show, with its game default.</summary>
    internal static string Describe()
    {
      var (data, list) = Current();
      if (data == null || list == null)
      {
        return $"no decal data (working {Working?.Title}, selected {Painter?.SelectedPreset?.SchemeData?.Title}, unit {Scene?._archetype?.Identifier})";
      }
      var lines = new List<string> { $"{list.Count} decal places on {Scene?._archetype?.Identifier} in \"{Working?.Title}\" (root {Working?.IsRoot}, selected \"{Painter?.SelectedPreset?.SchemeData?.Title}\", advanced {Painter?.SelectedPresetIsAdvanced}, blocked \"{Blocked}\")" };
      for (var i = 0; i < list.Count; i++)
      {
        var t = list[i];
        var d = Default(t);
        lines.Add($"  {i}: {t.TargetIdentifier} style {t.DecalStyleIdentifier} pos {t.Position} scale {t.Scale} rot {t.Rotation.eulerAngles} bend {t.BendX:0.##}/{t.BendY:0.##} tiling {t.Tiling} body {(int)t.BodyPartMask:X8} material {(int)t.MaterialTypeMask:X8} stencil '{t.CustomStencilPattern}' | default pos {d?.Position} scale {d?.Scale}");
      }
      var styles = Working?.DecalValues?.DefinedDecals;
      if (styles != null)
      {
        var names = new List<string>();
        foreach (var s in styles)
        {
          names.Add($"{s.Identifier}={s.PickableDecalId}{(s.AllowEdit ? "" : " (locked)")}");
        }
        lines.Add("styles: " + string.Join(", ", names));
      }
      return string.Join("\n", lines);
    }
  }
}
