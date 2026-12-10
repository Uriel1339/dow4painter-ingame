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

    /// <summary>Size and turn steps of the panel's buttons (Shift: bigger).</summary>
    internal static float SizeStep => Native.KeyHeld(0x10) ? 1.25f : 1.05f;
    internal static float TurnStep => Native.KeyHeld(0x10) ? 15f : 5f;

    /// <summary>The section's two lines of help, or why it can't be used.</summary>
    internal static string Hint => AddBlocked is { Length: > 0 } why ? why
      : "Pick a decal with < >, then move, resize, turn it or change its Symbol (Shift: bigger steps). Game decals can be hidden or reset, yours deleted. "
        + "The Army-wide decals tab sets a symbol for the whole army; Symbol here changes one decal. Save the scheme to keep changes.";

    // The game's symbols the scheme's army can pick (icons and images), for Symbol.
    static List<ArmyPainterPickableDecalDefinition>? _symbols;
    static string _symbolsArmy = "";

    internal static List<ArmyPainterPickableDecalDefinition> Symbols()
    {
      var w = Working;
      var svc = Painter?.ArmyPainterSchemeService;
      if (w == null || svc == null)
      {
        return new();
      }
      var key = w.Faction.ToString();
      if (_symbols != null && _symbolsArmy == key)
      {
        return _symbols;
      }
      var result = new List<ArmyPainterPickableDecalDefinition>();
      var seen = new HashSet<string>();
      foreach (var type in new[] { DecalIconType.Icons, DecalIconType.Images })
      {
        var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterPickableDecalDefinition>();
        svc.GetPreDefinedDecals(w.Faction, type, list);
        for (var i = 0; i < list.Count; i++)
        {
          var d = list[i];
          if (d != null && !string.IsNullOrEmpty(d.TexturePattern) && seen.Add(d.TexturePattern))
          {
            result.Add(d);
          }
        }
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
      if (Changing(index) is not { } t)
      {
        return;
      }
      var list = Symbols();
      var own = OwnSymbol(t);
      var at = own == null ? -1 : list.FindIndex(d => d.Identifier == own);
      var n = list.Count + 1;
      var next = ((at + 1 + by) % n + n) % n - 1;
      if (next < 0)
      {
        t.DecalStyleIdentifier = OriginalStyle(t);
        t.CustomStencilPattern = OriginalStencil(t);
      }
      else if (Working?.DecalValues is { } values && SymbolStyle(values, list[next].Identifier) is { } style)
      {
        // Army-wide types draw their pickable decal and ignore a place's stencil; battle role types take the place's
        // stencil but their colours per slot (a new place stayed invisible). So each symbol gets a copy of the scheme's
        // army-wide type with that pickable decal (Dec 9 tests).
        t.DecalStyleIdentifier = style;
        t.CustomStencilPattern = "";
      }
      Rebake();
    }

    internal const string SymbolPrefix = "DoW4PSym_";

    /// <summary>The pickable decal id of a decal's own symbol, null when it shows its type's (army-wide) symbol.</summary>
    static string? OwnSymbol(ArmyPainterSerializedDecalTarget t) =>
      t.DecalStyleIdentifier?.StartsWith(SymbolPrefix) == true ? t.DecalStyleIdentifier[SymbolPrefix.Length..] : null;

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
      if (defined.ContainsKey(key))
      {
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
        if (OwnSymbol(t) is not { } own)
        {
          return "Symbol: army's own";
        }
        var d = Symbols().FirstOrDefault(s => s.Identifier == own);
        return "Symbol: " + SymbolWords(d?.TexturePattern ?? own);
      }
    }

    /// <summary>"Blood Angels grail" from "spm_bloodangels_symbol_grail01_rgb": the texture name without army prefixes,
    /// channel suffixes and numbers.</summary>
    internal static string SymbolWords(string stencil)
    {
      var words = stencil.ToLowerInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries).ToList();
      var drop = new HashSet<string> { "pd", "spm", "ork", "orks", "adm", "nec", "shared", "common", "symbol", "icon", "decal", "rgb", "rg", "r", "a", "tex" };
      var kept = new List<string>();
      foreach (var w in words)
      {
        var t = w.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (t.Length == 0 || drop.Contains(t))
        {
          continue;
        }
        kept.Add(Armies.TryGetValue(t, out var army) ? army : t);
      }
      if (kept.Count == 0)
      {
        return stencil;
      }
      var text = string.Join(" ", kept);
      return char.ToUpperInvariant(text[0]) + text[1..];
    }

    static readonly Dictionary<string, Sprite?> Sprites = new();

    /// <summary>A picture of the picked decal's symbol (the library's sprite of its stencil).</summary>
    internal static Sprite? SymbolSprite
    {
      get
      {
        if (AddBlocked != "" || At(Picked) is not { } t)
        {
          return null;
        }
        var stencil = t.CustomStencilPattern ?? "";
        if (OwnSymbol(t) is { } own && Painter?.ArmyPainterSchemeService is { } service && service.TryGetPickableDecal(own, out var picked) && picked != null)
        {
          stencil = picked.TexturePattern ?? "";
        }
        if (stencil == "" && Working?.DecalValues?._definedDecals is { } defined && defined.TryGetValue(t.DecalStyleIdentifier, out var style)
          && Painter?.ArmyPainterSchemeService is { } svc && svc.TryGetPickableDecal(style.PickableDecalId ?? "", out var pick) && pick != null)
        {
          stencil = pick.TexturePattern ?? "";
        }
        if (stencil == "")
        {
          return null;
        }
        if (Sprites.TryGetValue(stencil, out var cached) && (cached == null || !cached.WasCollected))
        {
          return cached;
        }
        // Straight from the library's table (TryFindPatternData hands its struct out through an out parameter, which
        // closed the game, Dec 9), then a sprite of our own.
        Sprite? sprite = null;
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>()))
        {
          if (sprite != null)
          {
            break;
          }
          var lib = o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>();
          var lookup = lib?._textureLookupTable;
          var textures = lib?._textures;
          if (lookup == null || textures == null || !lookup.ContainsKey(stencil))
          {
            continue;
          }
          var index = lookup[stencil];
          var tex = index >= 0 && index < textures.Length ? textures[index].texture : null;
          if (tex != null)
          {
            sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
          }
        }
        Sprites[stencil] = sprite;
        return sprite;
      }
    }

    internal static int Count => Current().Targets?.Count ?? 0;

    /// <summary>The decal place picked in the panel.</summary>
    internal static int Picked;

    /// <summary>Why decals can't be changed now ("" when they can): official schemes stay as the game ships them.</summary>
    internal static string Blocked =>
      Working is not { } s ? "Open the Painter first."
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

    static ArmyPainterSerializedDecalTarget? At(int index)
    {
      var list = Current().Targets;
      return list == null || index < 0 || index >= list.Count ? null : list[index];
    }

    /// <summary>The game's own place for a decal (to reset to), matched by its target id.</summary>
    static ArmyPainterSerializedDecalTarget? Default(ArmyPainterSerializedDecalTarget t)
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
        Rebake();
      }
    }

    internal static void Resize(int index, float factor)
    {
      if (!Hidden(index) && Changing(index) is { } t)
      {
        t.Scale *= factor;
        Rebake();
      }
    }

    internal static void Turn(int index, float degrees)
    {
      if (Changing(index) is { } t)
      {
        t.Rotation = t.Rotation * Quaternion.Euler(0, 0, degrees);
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
      if (t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix) && Current().Targets is { } list && Working is { } w)
      {
        list.RemoveAt(index);
        Picked = Math.Max(0, Math.Min(Picked, list.Count - 1));
        DecalStore.Touch(w, Scene?._archetype?.Identifier ?? "");
        Rebake();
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

    static IEnumerable<(string Army, ArmyPainterDecalTarget Target)> ConfigTargets(string archetype)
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

    static string AddBlocked =>
      Working is not { } s ? "Open the Painter first."
      : s.IsRoot || Painter?.InEditMode != true ? "Edit or create an advanced user scheme to add decals."
      : "";

    internal static string AddBlockedText => AddBlocked;

    internal static bool HasPicked => At(Picked) != null;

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
      // The game's places cover only their own part (a shoulder pad): the place now covers the clicked one.
      t.BodyPartMask = DecalPlace.OnlyClickedPart();
      t.MaterialTypeMask = 0;
      Rebake();
      return $"Moved {Name(Picked)}";
    }

    /// <summary>A new place of a style where the player clicked (DecalPlace: Place). It copies one of the unit's places
    /// (colours, stencil, battle role settings) and covers every part, so it lands on whatever it's projected on.</summary>
    internal static string AddFree(string style, Vector3 position, Quaternion rotation)
    {
      var (_, list) = Current();
      var archetype = Scene?._archetype?.Identifier ?? "";
      if (list == null || Working is not { } w)
      {
        return "Edit or create an advanced user scheme to add decals.";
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
      made.Position = position;
      made.Rotation = rotation;
      list.Add(made);
      Picked = list.Count - 1;
      DecalStore.Touch(w, archetype);
      Rebake();
      return $"Placed {Words(style)}; move, resize or turn it below";
    }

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
      var size = template.Scale.x > 0.01f ? template.Scale : new Vector3(0.4f, 0.4f, 0.3f);
      var same = template.DecalStyleIdentifier == style;
      return new ArmyPainterSerializedDecalTarget
      {
        TargetIdentifier = id,
        DecalStyleIdentifier = style,
        Position = template.Position,
        Rotation = template.Rotation,
        Scale = new Vector3(size.x, size.y, Mathf.Min(Mathf.Max(size.z, 0.1f), 0.3f)),
        BendX = 0,
        BendY = 0,
        Tiling = template.Tiling,
        ColorR = template.ColorR,
        ColorG = template.ColorG,
        ColorB = template.ColorB,
        ColorA = template.ColorA,
        UseInvertedColors = same && template.UseInvertedColors,
        CustomStencilPattern = same ? template.CustomStencilPattern : "",
        BattleRoleScaleMultiplier = template.BattleRoleScaleMultiplier,
        HasBattleRoleOffset = false,
        // The masks list the parts a decal skips (the game's chapter icon: FFFFFFEF, body part 4 only; Dec 9 test).
        MaterialTypeMask = DecalPlace.DevMask == "template" ? template.MaterialTypeMask : (MaskFlag32)0,
        BodyPartMask = DecalPlace.DevMask == "template" ? template.BodyPartMask : DecalPlace.OnlyClickedPart(),
      };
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
