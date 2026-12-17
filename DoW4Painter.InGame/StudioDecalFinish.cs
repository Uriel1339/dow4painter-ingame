using Assets.Code.ArmyPainter.Serialization;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Decal finish: metallic and gloss per decal (Dan on Discord, Dec 11: metallic and emissive decals). The game bakes
  /// each decal as an ArmyPainterBrushDecal with metallicR..A and smoothnessR..A, but draws decals with
  /// ignore = Mask (logged Dec 11), so they never write the mask map (metallic in R, smoothness in A) and keep the
  /// finish of the paint under them. With Mask no longer ignored the values show: a white squad marking turned chrome
  /// at 1 / 1 (Dec 11, Ultramarines Intercessor). A decal with a finish of ours gets both values for its four colours
  /// and writes the mask map. The finish is kept in the decal record (DecalStore.Place.Finish), so it goes with saves,
  /// scheme copies and scheme codes, and shows in battle. Emission: not yet (decals carry no emission value).
  /// </summary>
  [HarmonyPatch]
  internal static class DecalFinish
  {
    // Finishes set while editing, until the scheme is saved: "unit|target|style" -> [metal, gloss] (null: the game's).
    static readonly Dictionary<string, float[]?> Edits = new();
    static IntPtr _editing;
    // Brushes the bake was handed with a finish of ours, so Render draws them with it (the bake may copy them).
    static readonly Dictionary<IntPtr, float[]> Brushes = new();
    static int _logged;

    internal const float Step = 0.1f;

    static string Key(string archetype, string target, string style) => $"{archetype}|{target}|{style}";

    static ArmyPainterSerializedDecalTarget? PickedTarget(out string archetype)
    {
      archetype = Scene?._archetype?.Identifier ?? "";
      var places = Decals.Places();
      return places != null && Decals.HasPicked && Decals.Picked < places.Count ? places[Decals.Picked] : null;
    }

    /// <summary>The picked decal's finish now (as edited, else as recorded), or null for the game's.</summary>
    internal static float[]? Picked()
    {
      var t = PickedTarget(out var archetype);
      var working = Painter?._workingScheme;
      if (t == null || working == null)
      {
        return null;
      }
      var key = Key(archetype, t.TargetIdentifier, t.DecalStyleIdentifier);
      if (working.Pointer == _editing && Edits.TryGetValue(key, out var e))
      {
        return e;
      }
      return DecalStore.FinishOf(working.Identifier ?? "", archetype, t.TargetIdentifier, t.DecalStyleIdentifier);
    }

    /// <summary>The picked decal's finish: metal and gloss from 0 to 1; negative values: the game's again.</summary>
    internal static string Set(float metal, float gloss)
    {
      var t = PickedTarget(out var archetype);
      var working = Painter?._workingScheme;
      if (Painter?._inEditMode != true || working == null)
      {
        return "Edit the scheme first (the pencil next to its name).";
      }
      if (t == null)
      {
        return "Pick a decal first.";
      }
      if (working.Pointer != _editing)
      {
        Edits.Clear();
        _editing = working.Pointer;
      }
      var f = metal < 0 || gloss < 0 ? null : new[] { Mathf.Clamp01(metal), Mathf.Clamp01(gloss) };
      Edits[Key(archetype, t.TargetIdentifier, t.DecalStyleIdentifier)] = f;
      DecalStore.Touch(working, archetype);
      Painter.SetPreviewDirty();
      return f == null ? "Decal finish: the game's (like the paint under it)" : $"Decal finish: metal {f[0]:0.0}, gloss {f[1]:0.0} (save the scheme to keep it)";
    }

    /// <summary>A copy of a decal (Decals.CopyToAllUnits, a mirrored copy) takes the original's finish; so does a decal
    /// whose type changed (unlinked: <paramref name="toStyle"/>).</summary>
    internal static void CopyTo(string archetype, string target, string style, string toArchetype, string toTarget, string? toStyle = null)
    {
      var working = Painter?._workingScheme;
      if (working == null)
      {
        return;
      }
      var key = Key(archetype, target, style);
      var f = working.Pointer == _editing && Edits.TryGetValue(key, out var e) ? e : DecalStore.FinishOf(working.Identifier ?? "", archetype, target, style);
      if (f == null)
      {
        return;
      }
      if (working.Pointer != _editing)
      {
        Edits.Clear();
        _editing = working.Pointer;
      }
      Edits[Key(toArchetype, toTarget, toStyle ?? style)] = (float[])f.Clone();
    }

    /// <summary>The panel's - and + buttons: the picked decal's metal or gloss by a step (starting from 0 / 0.5).</summary>
    internal static string StepBy(int metal, int gloss)
    {
      var f = Picked() ?? new[] { 0f, 0.5f };
      return Set(f[0] + metal * Step, f[1] + gloss * Step);
    }

    /// <summary>The panel's line for the picked decal.</summary>
    internal static string Text => !Decals.HasPicked ? "Finish: pick a decal"
      : Picked() is { } f ? $"Metal {f[0]:0.0}  Gloss {f[1]:0.0}" : "Finish: the game's";

    /// <summary>For DecalStore.Snapshot when the scheme is saved: a place's finish as edited, else as before.</summary>
    internal static float[]? FinishFor(string archetype, string target, string style, float[]? before) =>
      Edits.TryGetValue(Key(archetype, target, style), out var f) ? f : before;

    /// <summary>The scheme was saved: the edits are on record now.</summary>
    internal static void Committed() => Edits.Clear();

    /// <summary>Test switch (bridge "decalfinish render <metal> <gloss> [red] [all]"): every decal the baker draws gets
    /// this finish right before it is drawn ("all": with the mask map written). null: off.</summary>
    internal static (float Metal, float Gloss, bool Red, bool AllTargets)? RenderTest;

    /// <summary>Every decal, right before the baker draws it (ArmyPainterBrushDecal.Render).</summary>
    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterBrushDecal), nameof(ArmyPainterBrushDecal.Render))]
    static void Rendering(ArmyPainterBrushDecal __instance)
    {
      using var perf = Perf.Measure(Perf.DecalRender);
      try
      {
        if (Brushes.TryGetValue(__instance.Pointer, out var f))
        {
          Give(__instance, f);
        }
        if (RenderTest is not { } t)
        {
          return;
        }
        if (t.AllTargets)
        {
          __instance.ignore = BrushRenderTarget.None;
        }
        __instance.metallicR = __instance.metallicG = __instance.metallicB = __instance.metallicA = t.Metal;
        __instance.smoothnessR = __instance.smoothnessG = __instance.smoothnessB = __instance.smoothnessA = t.Gloss;
        if (t.Red)
        {
          __instance.colorR = __instance.colorG = __instance.colorB = __instance.colorA = new Color(1f, 0f, 0f, 1f);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decal finish: render: " + e.Message);
      }
    }

    /// <summary>A finish on a brush: both values for its four colours, and the mask map written.</summary>
    static void Give(ArmyPainterBrushDecal d, float[] f)
    {
      d.metallicR = d.metallicG = d.metallicB = d.metallicA = f[0];
      d.smoothnessR = d.smoothnessG = d.smoothnessB = d.smoothnessA = f[1];
      d.ignore &= ~BrushRenderTarget.Mask;
    }

    /// <summary>Battle units and parade copies (the scheme's decals for one unit type).</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeDecalValues), nameof(ArmyPainterSchemeDecalValues.GetDecalModifiers))]
    static void Built(ArmyPainterSchemeDecalValues __instance, string archetype, Il2CppSystem.Object __result)
    {
      using var perf = Perf.Measure(Perf.DecalModifiers);
      // A battle builds its units' decals while it loads: the moment its armies are known (SchemeExtras.OnBattle).
      SchemeExtras.BattleHook.Read(true);
      Session.MarkOnce("decals", "units' decals built");
      if (DecalStore.Off())
      {
        return;
      }
      var id = DecalStore.SchemeIdOf(__instance);
      Apply(archetype, __result, id == null ? null : Targets(__instance, archetype), id, false);
    }

    /// <summary>The Painter's model: every modifier of the preview, decals among them.</summary>
    [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.RefreshPreview))]
    static void Previewing(Il2CppSystem.Object __0)
    {
      var working = Painter?._workingScheme;
      var archetype = Scene?._archetype?.Identifier ?? "";
      var editing = working != null && working.Pointer == _editing && Painter?._inEditMode == true;
      Apply(archetype, __0, Decals.Places(), working?.Identifier, editing);
    }

    static Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget>? Targets(ArmyPainterSchemeDecalValues values, string archetype) =>
      values.TryGetArchetypeDecalData(archetype, out var ad) ? ad?._decalTargets?.Writable : null;

    /// <summary>The finishes of a unit type's decals onto its baked brushes, matched by place (position).</summary>
    static void Apply(string archetype, Il2CppSystem.Object? modifiers, Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget>? targets,
      string? schemeId, bool editing)
    {
      try
      {
        var list = modifiers?.TryCast<Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>>();
        if (list == null || targets == null || string.IsNullOrEmpty(schemeId))
        {
          return;
        }
        if (Brushes.Count > 4000)
        {
          Brushes.Clear();
        }
        var given = 0;
        for (var i = 0; i < list.Count; i++)
        {
          if (list[i]?.TryCast<ArmyPainterBrushDecal>() is not { } d)
          {
            continue;
          }
          var t = Nearest(targets, d.position);
          if (t == null)
          {
            continue;
          }
          var key = Key(archetype, t.TargetIdentifier, t.DecalStyleIdentifier);
          var f = editing && Edits.TryGetValue(key, out var e) ? e
            : DecalStore.FinishOf(schemeId, archetype, t.TargetIdentifier, t.DecalStyleIdentifier);
          if (f is not { Length: 2 })
          {
            continue;
          }
          Give(d, f);
          Brushes[d.Pointer] = f;
          given++;
        }
        if (given > 0 && _logged++ < 20)
        {
          Plugin.Logger.LogInfo($"Decal finish: {given} decal(s) of {archetype} in {schemeId} with a finish");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decal finish: " + e.Message);
      }
    }

    /// <summary>The place a brush was made from: the one at its position (the bake keeps the place's position).</summary>
    static ArmyPainterSerializedDecalTarget? Nearest(Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> targets, Vector3 at)
    {
      ArmyPainterSerializedDecalTarget? best = null;
      var bestD = 0.01f;
      for (var i = 0; i < targets.Count; i++)
      {
        var t = targets[i];
        var dist = t == null ? float.MaxValue : Vector3.Distance(t.Position, at);
        if (dist < bestD)
        {
          best = t;
          bestD = dist;
        }
      }
      return best;
    }
  }
}
