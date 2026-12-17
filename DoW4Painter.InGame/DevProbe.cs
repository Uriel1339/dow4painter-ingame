using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Dev bridge probes ("probe ..."): read what only the running game can tell (pattern textures, the model's components,
/// asset lifetimes, addressable keys, scenes). Off with the bridge. Unity thread.
/// </summary>
internal static class DevProbe
{
  static readonly List<Object> Kept = new();
  static float _watchUntil;
  static float _nextWatch;

  internal static string Run(string what, string arg)
  {
    switch (what)
    {
      case "patterns":
      {
        var lines = new List<string>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>()))
        {
          var lib = o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>();
          var tex = lib._textures;
          lines.Add($"{lib.name}: textures {tex?.Length}, sprites {lib._sprites?.Length}, lookup {lib._textureLookupTable?.Count}, sprite lookup {lib._spriteLookupTable?.Count}");
          for (var i = 0; tex != null && i < tex.Length; i++)
          {
            var p = tex[i];
            var t = p.texture;
            lines.Add($"  {p.name}: {(t == null ? "null" : $"{t.name} {t.width}x{t.height} {t.format} {t.graphicsFormat} mips {t.mipmapCount} wrap {t.wrapMode} readable {t.isReadable}")} scale {p.scale} offset {p.offset}");
          }
          var sprites = lib._sprites;
          for (var i = 0; sprites != null && i < sprites.Length && i < 12; i++)
          {
            lines.Add($"  sprite {sprites[i]?.name}");
          }
          var keys = new List<string>();
          var e = lib._spriteLookupTable?.Keys.GetEnumerator();
          while (e != null && e.MoveNext())
          {
            keys.Add(e.Current);
          }
          lines.Add("  sprite keys: " + string.Join(", ", keys.Take(30)));
        }
        return string.Join("\n", lines);
      }
      case "comps":
      {
        var model = Studio.Model;
        if (model == null)
        {
          return "no model";
        }
        var lines = new List<string>();
        foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Component>(), true))
        {
          var name = c.GetIl2CppType().FullName;
          if (name != "UnityEngine.Transform")
          {
            lines.Add($"{c.gameObject.name}: {name}");
          }
        }
        var a = model.GetComponentInChildren(Il2CppType.Of<Animator>(), true)?.Cast<Animator>();
        if (a != null)
        {
          lines.Add($"Animator on {a.gameObject.name}: avatar {a.avatar?.name} controller {a.runtimeAnimatorController?.name} optimized {!a.hasTransformHierarchy} culling {a.cullingMode} update {a.updateMode} rootMotion {a.applyRootMotion}");
        }
        return string.Join("\n", lines.Distinct().Take(80));
      }
      case "keep":
      {
        Kept.Clear();
        var model = Studio.Model;
        foreach (var c in model!.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
        {
          Kept.Add(c.Cast<SkinnedMeshRenderer>().sharedMesh);
        }
        var a = model.GetComponentInChildren(Il2CppType.Of<Animator>(), true)?.Cast<Animator>();
        if (a?.avatar != null)
        {
          Kept.Add(a.avatar);
        }
        var clip = Studio.Scene?._animation?._wrappedAnimator?._currentlyPlayedPlayable.GetAnimationClip();
        if (clip != null)
        {
          Kept.Add(clip);
        }
        return "kept " + string.Join(", ", Kept.Select(k => k.GetIl2CppType().Name + " " + k.name));
      }
      case "alive":
        return string.Join("\n", Kept.Select(k => $"{k.GetIl2CppType().Name}: alive {k != null && !k.WasCollected && k.GetInstanceID() != 0 && (Object)k != null}"));
      case "watch":
        _watchUntil = Time.unscaledTime + (float.TryParse(arg, out var s) ? s : 10f);
        return "watching the played clip";
      case "buildscenes":
      {
        var lines = new List<string>();
        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings; i++)
        {
          lines.Add(UnityEngine.SceneManagement.SceneUtility.GetScenePathByBuildIndex(i));
        }
        return string.Join("\n", lines);
      }
      case "tree":
      {
        // The first active object whose path has the text: its children (4 deep) and their components.
        Transform? found = null;
        foreach (var o in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<RectTransform>(), FindObjectsSortMode.None))
        {
          var t = o.Cast<Transform>();
          if (t.name.Contains(arg, StringComparison.OrdinalIgnoreCase))
          {
            found = t;
            break;
          }
        }
        if (found == null)
        {
          return "not found";
        }
        var lines = new List<string>();
        void Dump(Transform t, int depth)
        {
          var comps = t.GetComponents(Il2CppType.Of<Component>()).Select(c => c.GetIl2CppType().Name).Where(n => n != "RectTransform");
          lines.Add(new string(' ', depth * 2) + t.name + (t.gameObject.activeSelf ? "" : " (off)") + " [" + string.Join(",", comps) + "]");
          for (var i = 0; depth < 4 && i < t.childCount && lines.Count < 60; i++)
          {
            Dump(t.GetChild(i), depth + 1);
          }
        }
        Dump(found, 0);
        return string.Join("\n", lines);
      }
      case "gm":
      {
        // gm: God Machines' Titan list (read from its DLL), the Painter's root and model scale, the unit's model data,
        // meshes and paint / decal data.
        var lines = new List<string> { "mod titans: " + string.Join("; ", Studio.Titans.All.Select(t => $"{t.Id} '{t.Name}' painter {t.PainterScale} donor {t.Donor}")) + $" (from {Studio.Titans.Source})" };
        var sm = Studio.Scene;
        var arch = sm?._archetype?.Identifier;
        lines.Add($"unit {arch} faction {sm?._archetype?.Faction}; root {sm?._root?.name} scale {sm?._root?.localScale}; model {Studio.Model?.name} scale {Studio.Model?.localScale} lossy {Studio.Model?.lossyScale}");
        var bk = sm?._bakers;
        for (var i = 0; bk != null && i < bk.Count; i++)
        {
          var md = bk[i]?._modelData;
          var mask = md?._regionMaskTexture;
          lines.Add($"  baker {i}: model data {md?.name} mask {mask?.name} {mask?.width}x{mask?.height}");
        }
        if (Studio.Model is { } model)
        {
          foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
          {
            var smr = c.Cast<SkinnedMeshRenderer>();
            var mesh = smr.sharedMesh;
            long tris = 0;
            for (var s2 = 0; mesh != null && s2 < mesh.subMeshCount; s2++)
            {
              tris += (long)mesh.GetIndexCount(s2) / 3;
            }
            lines.Add($"  mesh {smr.name}: {mesh?.name} {tris} triangles, bounds {smr.bounds.size}");
          }
        }
        var w = Studio.Painter?._workingScheme;
        var hasData = arch != null && w?.ArchetypeDataDictionary?.ContainsKey(arch) == true;
        var decals = arch != null && w?.DecalValues != null && w.DecalValues.TryGetArchetypeDecalData(arch, out var dd) && dd != null ? dd._decalTargets?.Writable?.Count ?? -1 : -1;
        lines.Add($"scheme '{w?.Title}' faction {w?.Faction}: paint data {hasData}, decal places {decals}");
        return string.Join("\n", lines);
      }
      case "decalcoll":
      {
        // decalcoll [text]: every pickable decal of the game (id, texture, factions, kind, listed) and the count per faction.
        var coll = Assets.Code.UI.Ingame.Config.ArmyPainterDecalCollection._instance;
        var list = coll?.Decals;
        if (list == null)
        {
          return "no decal collection";
        }
        var lines = new List<string>();
        var per = new Dictionary<string, int>();
        for (var i = 0; i < list.Count; i++)
        {
          var d = list[i];
          if (d == null)
          {
            continue;
          }
          var f = d.AllowedFactions.ToString();
          per[f] = per.TryGetValue(f, out var n) ? n + 1 : 1;
          var line = $"{d.Identifier} | {d.TexturePattern} | {f} | {d.IconType} | listed {d.ShowInArmyPainter}";
          if (arg != "" && line.Contains(arg, StringComparison.OrdinalIgnoreCase))
          {
            lines.Add(line);
          }
        }
        lines.Insert(0, $"{list.Count} decals; per faction set: " + string.Join(", ", per.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}={kv.Value}")));
        return string.Join("\n", lines.Take(400));
      }
      case "meshmasks": return Studio.Parts.DescribeMeshMasks();
      case "smrs":
      {
        // smrs: the unit on show's skinned meshes: their place and scale against the model (decal space checks, A2/A3)
        var model = Studio.Model;
        if (model == null)
        {
          return "no model";
        }
        var lines = new List<string> { $"model {model.name} pos {model.position} lossy {model.lossyScale}" };
        foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          var t = smr.transform;
          var local = model.InverseTransformPoint(t.position);
          var rot = (Quaternion.Inverse(model.rotation) * t.rotation).eulerAngles;
          lines.Add($"{smr.name} mesh {smr.sharedMesh?.name} on {smr.enabled && smr.gameObject.activeInHierarchy} verts {smr.sharedMesh?.vertexCount} at {local} rot {rot} lossy {t.lossyScale} root bone {smr.rootBone?.name} bounds {smr.bounds.center}/{smr.bounds.size} shadows {smr.shadowCastingMode}");
          if (smr.sharedMesh is { } sm)
          {
            var bp = sm.bindposes;
            lines.Add($"  shared mesh local bounds {sm.bounds.center}/{sm.bounds.size} readable {sm.isReadable} bindposes {bp?.Length ?? 0} bones {smr.bones?.Length ?? 0}"
              + (smr.rootBone is { } rb ? $" root bone at {model.InverseTransformPoint(rb.position)} rot {(Quaternion.Inverse(model.rotation) * rb.rotation).eulerAngles} scale {rb.lossyScale}" : ""));
          }
        }
        // The bakers' meshes: the space the bake projects decals in (A2/A3: is it the renderer's mesh as modelled?).
        var bakers = Studio.Scene?._bakers;
        for (var i = 0; bakers != null && i < bakers.Count; i++)
        {
          var b = bakers[i];
          if (b == null)
          {
            continue;
          }
          lines.Add($"baker {b._modelData?.name}");
          foreach (var (which, m) in new (string, Mesh?)[] { ("Mesh", b.Mesh), ("_mesh", b._modelData?._mesh), ("SourceMesh", b._modelData?.SourceMesh) })
          {
            lines.Add(m == null ? $"  {which}: none" : $"  {which}: {m.name} verts {m.vertexCount} submeshes {m.subMeshCount} readable {m.isReadable} local bounds {m.bounds.center}/{m.bounds.size}");
          }
        }
        return string.Join("\n", lines);
      }
      case "meshdata":
      {
        // meshdata u v [u v ...]: each baker's mesh data texture (the positions the bake projects decals onto) read at
        // those UVs (A2/A3: a free decal on the Warhound's limbs, the Warlord's arms never drew)
        var uv = arg.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var lines = new List<string>();
        var bakers = Studio.Scene?._bakers;
        for (var i = 0; bakers != null && i < bakers.Count; i++)
        {
          var md = bakers[i]?._modelData;
          if (md == null)
          {
            continue;
          }
          foreach (var (which, tex) in new (string, Texture?)[] { ("mesh data", md.MeshDataTexture), ("region mask", md.RegionMaskTexture) })
          {
            if (tex == null)
            {
              lines.Add($"{md.name} {which}: none");
              continue;
            }
            var fmt = tex.TryCast<Texture2D>() is { } t2 ? t2.format.ToString() : tex.GetType().Name;
            var line = $"{md.name} {which}: {tex.name} {tex.width}x{tex.height} {fmt} {tex.dimension} filter {tex.filterMode}";
            var rt = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var read = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            var was = RenderTexture.active;
            for (var k = 0; k + 1 < uv.Length; k += 2)
            {
              Graphics.Blit(tex, rt, Vector2.zero, new Vector2(uv[k], uv[k + 1]));
              RenderTexture.active = rt;
              read.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
              read.Apply();
              var c = read.GetPixel(0, 0);
              line += $" | uv ({uv[k]:0.###}, {uv[k + 1]:0.###}) = ({c.r:0.###}, {c.g:0.###}, {c.b:0.###}, {c.a:0.###})";
            }
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(rt);
            Object.Destroy(read);
            lines.Add(line);
          }
        }
        return lines.Count == 0 ? "no bakers" : string.Join("\n", lines);
      }
      case "decaldata":
      {
        // decaldata: the scheme being edited: every unit type's decal places (target / type) and its decal types.
        var values = Studio.Painter?._workingScheme?.DecalValues;
        if (values == null)
        {
          return "no scheme being edited";
        }
        var lines = new List<string>();
        if (values._archetypeDecalTargets is { } byUnit)
        {
          foreach (var kv in byUnit)
          {
            var l = kv.Value?._decalTargets?.Writable;
            var ids = new List<string>();
            for (var i = 0; l != null && i < l.Count; i++)
            {
              ids.Add(l[i].TargetIdentifier + "/" + l[i].DecalStyleIdentifier);
            }
            if (arg == "" || kv.Key.Contains(arg))
            {
              lines.Add($"{kv.Key}: {string.Join(", ", ids)}");
            }
          }
        }
        if (values._definedDecals is { } defined)
        {
          var types = new List<string>();
          foreach (var kv in defined)
          {
            types.Add($"{kv.Key}={kv.Value?.PickableDecalId}");
          }
          lines.Add("types: " + string.Join(", ", types));
        }
        return string.Join("\n", lines);
      }
      case "vfx":
      {
        var lines = new List<string>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ParticleSystem>()))
        {
          lines.Add("ps " + o.Cast<ParticleSystem>().gameObject.transform.root.name);
        }
        return string.Join("\n", lines.Distinct().Take(80));
      }
    }
    return "unknown probe";
  }

  /// <summary>Every frame: the clip watch (which clip the Painter's model plays, and its time).</summary>
  internal static void Tick()
  {
    if (Time.unscaledTime > _watchUntil || Time.unscaledTime < _nextWatch)
    {
      return;
    }
    _nextWatch = Time.unscaledTime + 0.25f;
    var a = Studio.Scene?._animation?._wrappedAnimator;
    if (a == null)
    {
      return;
    }
    string clip;
    try
    {
      clip = a._currentlyPlayedPlayable.GetAnimationClip()?.name ?? "-";
    }
    catch (Exception)
    {
      clip = "?";
    }
    Plugin.Logger.LogInfo($"Probe: clip {clip} time {a.GetTime():0.00} of {a.GetDuration():0.00}");
  }
}

/// <summary>Probe logs for the skirmish lobby and battle setup (AI schemes groundwork).</summary>
[HarmonyPatch]
internal static class SetupProbe
{
  // The Painter's scene loading, as the game calls it (when it preloads, shows, hides and unloads its scene).
  static void Log(string what, Assets.Code.ArmyPainter.ArmyPainterSceneManager m, string arg = "") =>
    Plugin.Logger.LogInfo($"Probe scene: {what}({arg}) loaded {m.IsSceneLoaded} preview {m._previewSceneName} sub {m._subsceneName} at {Time.realtimeSinceStartup:0.0}");

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.PreloadArmyPainterScene))]
  static void Preload(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance, string sceneName) => Log("Preload", __instance, sceneName);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.LoadArmyPainterScene))]
  static void LoadScene(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance, string sceneName) => Log("Load", __instance, sceneName);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.UnloadArmyPainterScene))]
  static void Unload(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("Unload", __instance);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.ShowArmyPainterScene))]
  static void Show(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("Show", __instance);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.HideArmyPainterScene))]
  static void Hide(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("Hide", __instance);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.ResetForReload))]
  static void Reset(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("ResetForReload", __instance);

  [HarmonyPostfix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel), nameof(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel.RefreshAvailableColors))]
  static void Colors(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel __instance)
  {
    try
    {
      var setup = __instance.AssignedSetupSlot;
      var slot = setup?.BattleSetup;
      var entries = __instance.ColorSetting?.AvailableEntries;
      var list = new List<string>();
      for (var i = 0; entries != null && i < entries.Count; i++)
      {
        var e = entries[i];
        list.Add($"[{e.Text}|{e.Icon}|{(e.HasColor ? ColorUtility.ToHtmlStringRGB(e.Color) : "-")}]");
      }
      Plugin.Logger.LogInfo($"Probe lobby: slot {slot?.BattleSlotId} ai {setup?.IsOccupiedByAI} faction {slot?.ChosenFaction} scheme '{slot?.SetSchemeIdentifier}' variant '{slot?.ModelVariantScheme}' selected {__instance.ColorSetting?.SelectedEntry?.Text}/{(__instance.ColorSetting?.SelectedEntry?.HasColor == true ? ColorUtility.ToHtmlStringRGB(__instance.ColorSetting.SelectedEntry.Color) : "-")} entries {string.Join(" ", list)}");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Probe lobby: " + e.Message);
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.SetupBattleSlots))]
  static void Setup(KingArt.BattleLib.Config.BattleSetup battleSetup)
  {
    try
    {
      var slots = battleSetup?.Slots;
      for (var i = 0; slots != null && i < slots.Count; i++)
      {
        var s = slots[i];
        Plugin.Logger.LogInfo($"Probe setup: slot {s.BattleSlotId} faction {s.ChosenFaction} ai {s.AIType} scheme '{s.SetSchemeIdentifier}' variant '{s.ModelVariantScheme}'");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Probe setup: " + e.Message);
    }
  }
}
