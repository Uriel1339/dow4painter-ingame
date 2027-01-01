using System.Diagnostics;
using Configs.Configurations;
using HarmonyLib;
using KingArt.Application.ApplicationSequenceTasks;
using KingArt.BattleLib.Factions;
using KingArt.Dow.ArmyPainter;
using KingArt.Dow.Pool;
using KingArt.Rendering.DecalBaker;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Jan 1 2027 (Andreas: "the game tends to get stuck around 64%. maybe you want to investigate what happens right around there and
/// optimize?"): what the loading screen does step by step, and how much paint is baked meanwhile. During the loading screen the game bakes
/// the paint of every unit it prepares. Writes about 30 lines per battle load with the dev bridge on, none without it.
/// </summary>
[HarmonyPatch]
internal static class LoadSteps
{
  static readonly Stopwatch Clock = new();
  static int _made, _before, _asked;
  static long _bytes;

  /// <summary>Dev bridge "loadsteps seq|all|game [limit]": how the next load bakes ("game": as the game set it).</summary>
  internal static bool? Sequential;
  internal static int Limit;

  static bool On => Plugin.Cfg.DevBridge.Value;

  [HarmonyPostfix, HarmonyPatch(typeof(PrewarmPoolsTask), nameof(PrewarmPoolsTask.LoadStep))]
  static void Step(PrewarmPoolsTask __instance, string info, bool __result)
  {
    if (!On)
    {
      return;
    }
    try
    {
      Plugin.Logger.LogInfo($"Load steps: {Clock.ElapsedMilliseconds / 1000f:0.0} s, step {__instance._currentSubStep} of {PrewarmPoolsTask.SUB_STEP_COUNT} ({__instance._SubProgress_k__BackingField * 100:0} %) '{info}' {(__result ? "" : "skipped ")}; paint maps made {_made} (+{_made - _before}), {_bytes >> 20} MB, {_asked} models asked for so far");
      _before = _made;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Load steps: " + e.Message);
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(PrewarmPoolsTask), nameof(PrewarmPoolsTask.Run))]
  static void Begin()
  {
    Clock.Restart();
    (_made, _before, _asked, _bytes) = (0, 0, 0, 0);
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ModelLODFactory), nameof(ModelLODFactory.Preload))]
  static void Preload(ModelLODFactory __instance, Il2CppSystem.Collections.Generic.List<InstancePreloadRequest<ModelSchemeID, ModelLODInstanceDescriptor>> instanceRequests)
  {
    try
    {
      if (Sequential is { } s)
      {
        __instance.SequentialProcessing = s;
      }
      var limits = "";
      foreach (var m in __instance.Materials)
      {
        if (m == null)
        {
          continue;
        }
        if (Limit > 0)
        {
          m.RenderLimitPerFrame = Limit;
        }
        limits += $" {(m.SequentialProcessing ? "one by one" : "together")}/{m.RenderLimitPerFrame}";
      }
      if (On)
      {
        _asked += instanceRequests.Count;
        if (Sequential != null || Limit > 0)
        {
          Plugin.Logger.LogInfo($"Load steps: {Clock.ElapsedMilliseconds / 1000f:0.0} s, {instanceRequests.Count} models asked for, one by one {__instance.SequentialProcessing} (game setting {GameConfiguration.MainGameConfig?.LOD0SequentialProcessing}), per detail level:{limits}");
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Load steps: " + e.Message);
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Allocate))]
  static void Allocated(ArmyPainterModelBaker __instance, ModelRenderTexture __result)
  {
    if (!On || !Clock.IsRunning || __result == null)
    {
      return;
    }
    try
    {
      _made++;
      long bytes = 0;
      var size = "";
      foreach (var t in __result._textures)
      {
        if (t == null)
        {
          continue;
        }
        size = $"{t.width}x{t.height}";
        bytes += (long)t.width * t.height * 4 * (t.mipmapCount > 1 ? 4 : 3) / 3;
      }
      _bytes += bytes;
      if (bytes > 100L << 20)
      {
        Plugin.Logger.LogInfo($"Load steps: {Clock.ElapsedMilliseconds / 1000f:0.0} s, big one: {__instance._modelData?.name} {size}, {bytes >> 20} MB");
      }
    }
    catch (Exception)
    {
      // counting only
    }
  }
}
