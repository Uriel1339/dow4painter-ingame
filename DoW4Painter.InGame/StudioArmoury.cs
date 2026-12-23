using System.Reflection;
using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// The Armoury's pieces (dow4-mods/Armoury: back banner, wax seals, crests) as parts in the Painter's own part picking
  /// (step 2 of Andreas's Dec 15 order, "a standard feature for release", Dec 16; design in
  /// dev_docs/plans/2026-12-14_part-mod.md, "Step 2 design"). Each piece bakes its own part numbers (body part, material
  /// type); the Armoury's public DoW4.Armoury.PieceParts (ApiVersion 1) tells which piece part is under the cursor, which
  /// piece parts the unit on show has and their names. Here: a click on a piece selects its part (as a click on the
  /// unit's own part does), the hover outline follows the piece, the part lists (Select all, box select, parts one by
  /// one, quick select, style tools) include the pieces, part names come from the Armoury, and a piece part joins the
  /// Painter's slot of the unit's part it takes its paint from (NativeOf: part of ApiVersion 1, looked up by name, so an
  /// Armoury without it only leaves the slots out). From ApiVersion 2 the piece parts are the pieces' own pairs, not body
  /// part 0. Read by reflection only: without the Armoury (or with an Armoury older than ApiVersion 1) nothing here does
  /// anything.
  /// </summary>
  [HarmonyPatch]
  internal static class ArmouryPieces
  {
    static MethodInfo? _tryPartAt, _parts, _nameOf, _nativeOf;
    static float _lookAgain = -1f;
    static int _version;

    /// <summary>What was found (dev bridge, log).</summary>
    internal static string State { get; private set; } = "not looked for yet";

    /// <summary>The Armoury's PieceParts is loaded and new enough. Looked for once, then every 30 s while it isn't there
    /// (the Armoury loads with the other plugins; this only covers a late load).</summary>
    internal static bool Available
    {
      get
      {
        if (_tryPartAt != null)
        {
          return true;
        }
        if (Time.unscaledTime < _lookAgain)
        {
          return false;
        }
        _lookAgain = Time.unscaledTime + 30f;
        Look();
        return _tryPartAt != null;
      }
    }

    static void Look()
    {
      Type? type = null;
      foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
      {
        try
        {
          type = a.GetType("DoW4.Armoury.PieceParts", false);
        }
        catch (Exception)
        {
        }
        if (type != null)
        {
          break;
        }
      }
      if (type == null)
      {
        State = "the Armoury isn't loaded";
        return;
      }
      const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
      try
      {
        _version = type.GetField("ApiVersion", pub)?.GetRawConstantValue() is int v ? v : 0;
      }
      catch (Exception)
      {
        _version = 0;
      }
      if (_version < 1)
      {
        State = $"the Armoury's PieceParts has ApiVersion {_version}, 1 or later needed";
        return;
      }
      var tryPartAt = type.GetMethod("TryPartAt", pub, null, new[]
      {
        typeof(float), typeof(float), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(), typeof(float).MakeByRefType(), typeof(string).MakeByRefType(),
      }, null);
      _parts = type.GetMethod("Parts", pub, null, Type.EmptyTypes, null);
      _nameOf = type.GetMethod("NameOf", pub, null, new[] { typeof(int), typeof(int) }, null);
      // public static int NativeOf(int bodyPart, int material): the unit's part a piece part takes its paint from until it
      // is painted itself (-1: none). Found by name (the Armoury agent, Dec 16: it stays under ApiVersion 1).
      var nativeOf = type.GetMethod("NativeOf", pub, null, new[] { typeof(int), typeof(int) }, null);
      _nativeOf = nativeOf != null && nativeOf.ReturnType == typeof(int) ? nativeOf : null;
      _tryPartAt = tryPartAt != null && tryPartAt.ReturnType == typeof(bool) ? tryPartAt : null;
      State = _tryPartAt == null ? "the Armoury's PieceParts has no TryPartAt(float, float, out int, out int, out float, out string)"
        : $"Armoury pieces as Painter parts: on (PieceParts ApiVersion {_version}{(_nativeOf != null ? ", NativeOf" : "")})";
      Plugin.Logger.LogInfo(State);
    }

    /// <summary>The piece part under a screen point (Unity pixels from the bottom left) when a piece is the nearest
    /// surface there. Armoury builds from Dec 19 also answer the unit's own part (name "") where a piece hides part of a
    /// skin: the Armoury draws that skin through a copy the game's own pick can't see (Andreas: no part glowed or could
    /// be selected while a helmet was on).</summary>
    internal static (Vector2Int Part, string Name)? PartAt(Vector2 screen)
    {
      if (!Available)
      {
        return null;
      }
      try
      {
        var args = new object?[] { screen.x, screen.y, -1, -1, float.MaxValue, "" };
        if (_tryPartAt!.Invoke(null, args) is true && args[2] is int body && args[3] is int material && body >= 0 && body < 32 && material >= 0 && material < 32)
        {
          return (new Vector2Int(body, material), args[5] as string ?? "");
        }
      }
      catch (Exception e)
      {
        Quiet("piece pick", e);
      }
      return null;
    }

    /// <summary>Every piece part on the unit on show.</summary>
    internal static List<Vector2Int> OnModel()
    {
      var found = new List<Vector2Int>();
      if (!Available || _parts == null)
      {
        return found;
      }
      try
      {
        if (_parts.Invoke(null, null) is int[] ids)
        {
          foreach (var id in ids)
          {
            if (id >= 0 && id < 32 * 32)
            {
              found.Add(new Vector2Int(id / 32, id % 32));
            }
          }
        }
      }
      catch (Exception e)
      {
        Quiet("piece parts", e);
      }
      return found;
    }

    /// <summary>A piece part's name ("Wax seal A, wax"), or null when no piece on show has that part.</summary>
    internal static string? NameOf(Vector2Int p)
    {
      if (!Available || _nameOf == null)
      {
        return null;
      }
      try
      {
        return _nameOf.Invoke(null, new object[] { p.x, p.y }) as string;
      }
      catch (Exception e)
      {
        Quiet("piece name", e);
        return null;
      }
    }

    /// <summary>The unit's body part a piece part takes its paint from (same material type), or -1.</summary>
    static int NativeOf(Vector2Int p)
    {
      if (!Available || _nativeOf == null)
      {
        return -1;
      }
      try
      {
        return _nativeOf.Invoke(null, new object[] { p.x, p.y }) is int n ? n : -1;
      }
      catch (Exception e)
      {
        Quiet("piece native part", e);
        return -1;
      }
    }

    // One log line per kind of failure, not one per frame.
    static readonly HashSet<string> Told = new();

    static void Quiet(string what, Exception e)
    {
      var inner = e.InnerException ?? e;
      if (Told.Add(what + inner.GetType().Name))
      {
        Plugin.Logger.LogInfo($"Armoury pieces: {what}: {inner.Message}");
      }
    }

    static Il2CppSystem.Threading.Tasks.Task Done()
    {
      var done = new Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool>();
      done.SetResult(true);
      return done.Task;
    }

    /// <summary>A click whose nearest surface is a piece selects the piece's part (Shift or "Click adds" add it), before
    /// the game picks the unit's part behind it and before the Mark VII helmet check.</summary>
    [HarmonyPrefix, HarmonyPriority(Priority.High), HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.SelectBodyPart))]
    static bool Click(Vector2 mousePosition, bool addToSelection, ref Il2CppSystem.Threading.Tasks.Task __result)
    {
      var found = PartAt(mousePosition);
      LastClick = $"{Time.frameCount}: SelectBodyPart at {mousePosition} -> {(found is { } f ? $"{f.Part.x}/{f.Part.y} {f.Name}" : "no piece")}";
      if (found is not { } hit)
      {
        return true;
      }
      Parts.SelectOne(hit.Part, addToSelection || Parts.ClickAdds);
      StudioPanel.Say(hit.Name != "" ? "Armoury: " + hit.Name : Parts.PartName(hit.Part));
      __result = Done();
      return false;
    }

    /// <summary>The last click a prefix here saw (dev bridge "selparts").</summary>
    internal static string LastClick = "";

    /// <summary>The click prefix on the game's input (dev bridge "inputprefix off" turns it off for an A/B test).</summary>
    internal static bool InputClick = true;
    static bool _pressOnPiece;
    static Vector2 _pressAt;
    static Vector2Int _pressPart;
    static string _pressName = "";

    /// <summary>The game's own click on the model (its part selection input, LeftMouseButton(value: pressed, handled)):
    /// a click on a piece selects the piece's part here. The game's click reaches its selection without passing the
    /// SelectBodyPart prefix above, so a click on a piece (not in the unit's mesh) counted as a miss and cleared the
    /// selection (Armoury test turn, Dec 16: a piece part stayed selected 42 s until the game's own empty-space click).
    /// The press on a piece and its release are both kept from the game; the release selects (Shift or "Click adds" add)
    /// when the cursor stayed within 10 px. Low priority: with the Freehand brush on, its prefix has the click and this
    /// one leaves it alone.</summary>
    [HarmonyPrefix, HarmonyPriority(Priority.Low), HarmonyPatch(typeof(Assets.Code.ArmyPainter.Input.ArmyPainterPartSelectionInputMode), nameof(Assets.Code.ArmyPainter.Input.ArmyPainterPartSelectionInputMode.LeftMouseButton))]
    static bool ClickInput(Assets.Code.ArmyPainter.Input.ArmyPainterPartSelectionInputMode __instance, bool value, bool handled, ref bool __result, bool __runOriginal)
    {
      if (!InputClick || !__runOriginal || !Available)
      {
        _pressOnPiece = false;
        return true;
      }
      try
      {
        var at = __instance._mousePosition;
        LastClick = $"{Time.frameCount}: LeftMouseButton {(value ? "press" : "release")} at {at} handled {handled}";
        if (value)
        {
          _pressOnPiece = false;
          if (handled || PartAt(at) is not { } hit)
          {
            return true;
          }
          _pressOnPiece = true;
          _pressAt = at;
          _pressPart = hit.Part;
          _pressName = hit.Name;
          __result = true;
          return false;
        }
        if (!_pressOnPiece)
        {
          return true;
        }
        _pressOnPiece = false;
        if ((at - _pressAt).sqrMagnitude <= 100f)
        {
          Parts.SelectOne(_pressPart, __instance._shiftHeld || Parts.ClickAdds);
          StudioPanel.Say(_pressName != "" ? "Armoury: " + _pressName : Parts.PartName(_pressPart));
        }
        __result = true;
        return false;
      }
      catch (Exception e)
      {
        _pressOnPiece = false;
        Quiet("piece click", e);
        return true;
      }
    }

    // Hover: the piece check casts a ray against the unit's skin too, so it runs at most 10 times a second and only with
    // pieces on the unit; in between the last answer stands while the cursor stays within a few pixels.
    static float _hoverAt = -1f;
    static Vector2 _hoverFrom = new(-1e6f, -1e6f);
    static Vector2Int? _hoverPart;
    static int _piecesFrame = -1000;
    static bool _hasPieces;

    /// <summary>The cursor over a piece: the piece's part is the hovered part, so the Painter's outline (and what reads
    /// the hovered part: the style tools) follows the piece.</summary>
    [HarmonyPrefix, HarmonyPriority(Priority.High), HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.HoverBodyPart))]
    static bool Hover(ArmyPainterSceneManager __instance, Vector2 mousePosition, ref Il2CppSystem.Threading.Tasks.Task __result)
    {
      if (!Available)
      {
        return true;
      }
      if (Time.frameCount - _piecesFrame > 30)
      {
        _piecesFrame = Time.frameCount;
        _hasPieces = OnModel().Count > 0;
      }
      if (!_hasPieces)
      {
        _hoverPart = null;
        return true;
      }
      if (Time.unscaledTime - _hoverAt > 0.1f || (mousePosition - _hoverFrom).sqrMagnitude > 16f && Time.unscaledTime - _hoverAt > 0.05f)
      {
        _hoverAt = Time.unscaledTime;
        _hoverFrom = mousePosition;
        _hoverPart = PartAt(mousePosition)?.Part;
      }
      if (_hoverPart is not { } part)
      {
        return true;
      }
      try
      {
        if (__instance._hoveredBodyPart != part)
        {
          __instance._hoveredBodyPart = part;
          __instance.UpdateOutline();
        }
      }
      catch (Exception e)
      {
        Quiet("piece hover", e);
        return true;
      }
      __result = Done();
      return false;
    }

    /// <summary>After the Painter maps parts to its slots: a piece part joins the slot of the unit's part it takes its
    /// paint from (same material type), so the slot's hover outline, "which style is on this part" and the selection's
    /// slot cover the piece like the armour under it. Needs the Armoury's NativeOf; the scheme's own data is untouched.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.RefreshSlotTargets))]
    static void SlotsRefreshed(ArmyPainterAdvancedSlotModule __instance)
    {
      if (_nativeOf == null || !Available)
      {
        return;
      }
      try
      {
        var map = __instance._targetToSlot;
        if (map == null)
        {
          return;
        }
        var joined = 0;
        foreach (var p in OnModel())
        {
          var native = NativeOf(p);
          if (native < 0 || map.ContainsKey(p))
          {
            continue;
          }
          var from = new Vector2Int(native, p.y);
          if (map.ContainsKey(from))
          {
            map[p] = map[from];
            joined++;
          }
        }
        if (joined > 0 && Told.Add("slots" + joined))
        {
          Plugin.Logger.LogInfo($"Armoury pieces: {joined} piece part(s) joined the slots of the parts they take their paint from");
        }
      }
      catch (Exception e)
      {
        Quiet("piece slots", e);
      }
    }

    /// <summary>Dev: what the Armoury tells now.</summary>
    internal static string Describe(Vector2? at = null)
    {
      var avail = Available;
      var parts = OnModel();
      var lines = new List<string> { State, $"{parts.Count} piece part(s): " + string.Join("; ", parts.Select(p => $"{p.x}/{p.y} {NameOf(p)}{(_nativeOf != null ? $" (paint of {NativeOf(p)})" : "")}")) };
      if (avail && at is { } point)
      {
        lines.Add(PartAt(point) is { } hit ? $"at {point}: {hit.Part.x}/{hit.Part.y} {hit.Name}" : $"at {point}: no piece in front");
      }
      return string.Join("\n", lines);
    }
  }

  /// <summary>
  /// The Armoury's pieces on parade copies (Andreas, Dec 22: "each model within a squad should exactly appear as
  /// modeled": a squad look's own back banner or helmet on the models that use that look). The Armoury follows the
  /// scheme on show, so each look of Preview squad gets its own pieces; from its PieceParts ApiVersion 4 the preview
  /// waits for them (Settled) before it takes a copy, a copy takes the pieces that sit beside the model too (Beside:
  /// skinned pieces, stand-ins for trimmed skins), and the Armoury's meshes a copy draws stay until the copy goes (Keep,
  /// Release). Read by reflection only: without the Armoury, or with an older one, nothing here does anything.
  /// </summary>
  internal static class ArmouryParade
  {
    static MethodInfo? _settled, _beside, _keep, _release;
    static float _lookAgain = -1f;
    static bool _found;

    static bool Ready()
    {
      if (_found)
      {
        return true;
      }
      if (Time.unscaledTime < _lookAgain)
      {
        return false;
      }
      _lookAgain = Time.unscaledTime + 30f;
      Type? type = null;
      foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
      {
        try
        {
          type = a.GetType("DoW4.Armoury.PieceParts", false);
        }
        catch (Exception)
        {
        }
        if (type != null)
        {
          break;
        }
      }
      if (type == null)
      {
        return false;
      }
      const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
      int version;
      try
      {
        version = type.GetField("ApiVersion", pub)?.GetRawConstantValue() is int v ? v : 0;
      }
      catch (Exception)
      {
        version = 0;
      }
      if (version < 4)
      {
        return false;
      }
      _settled = type.GetMethod("Settled", pub, null, Type.EmptyTypes, null);
      _beside = type.GetMethod("Beside", pub, null, Type.EmptyTypes, null);
      _keep = type.GetMethod("Keep", pub, null, new[] { typeof(Mesh) }, null);
      _release = type.GetMethod("Release", pub, null, new[] { typeof(Mesh) }, null);
      _found = _settled != null && _beside != null && _keep != null && _release != null;
      if (_found)
      {
        Plugin.Logger.LogInfo($"Armoury pieces on parade copies: on (PieceParts ApiVersion {version})");
      }
      return _found;
    }

    /// <summary>The Armoury's pieces for the scheme and unit on show are on (true without the Armoury).</summary>
    internal static bool Settled()
    {
      try
      {
        return !Ready() || _settled!.Invoke(null, null) is not false;
      }
      catch (Exception)
      {
        return true;
      }
    }

    /// <summary>What the Armoury draws for the unit on show beside the model (none without the Armoury).</summary>
    internal static Renderer[] Beside()
    {
      try
      {
        return Ready() && _beside!.Invoke(null, null) is Renderer[] r ? r.Where(x => x != null && !x.WasCollected).ToArray() : Array.Empty<Renderer>();
      }
      catch (Exception)
      {
        return Array.Empty<Renderer>();
      }
    }

    /// <summary>A copy draws this mesh: true when it is the Armoury's (Release it when the copy goes).</summary>
    internal static bool Keep(Mesh? mesh)
    {
      try
      {
        return mesh != null && !mesh.WasCollected && Ready() && _keep!.Invoke(null, new object[] { mesh }) is true;
      }
      catch (Exception)
      {
        return false;
      }
    }

    internal static void Release(Mesh mesh)
    {
      try
      {
        if (Ready())
        {
          _release!.Invoke(null, new object[] { mesh });
        }
      }
      catch (Exception)
      {
      }
    }
  }
}
