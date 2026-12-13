using Assets.Code.Entities;
using KingArt.BattleLib.Actors;
using KingArt.GameLib;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The anime look in single-player battles, on the units only (Andreas, Dec 13: "Models only: ... make it so"; setting
/// [Battle] AnimeLook). Battle units are drawn by the entity system, not as GameObjects, so the boxes come from the
/// simulation: every unit's members, at their ground positions (the spatial service), a box each (infantry 1.5 x 2.8 m,
/// vehicles 6 x 5 m), only those in view and visible to the player, nearest first, up to the shader's 128. Five
/// times a second; every frame they go to the shader as screen rectangles (Studio.Anime.BattleFrame). Off in
/// multiplayer and outside battles.
/// </summary>
internal static class BattleAnime
{
  static float _next;
  static string _last = "";
  /// <summary>Dev: box size multiplier, and the whole picture instead of boxes (to tune against the real models).</summary>
  internal static float Scale = 1f;
  internal static bool Whole;

  static Game? Game
  {
    get
    {
      try
      {
        var g = VisualPuppetResolverService.Instance?.EntityService?._game;
        return g != null && !g.WasCollected ? g : null;
      }
      catch (Exception)
      {
        return null;
      }
    }
  }

  internal static void Tick()
  {
    var mode = Plugin.Cfg.BattleAnime.Value ?? "Off";
    var want = mode != "Off" && SchemeExtras.BattleHook.InBattle && !SchemeExtras.BattleHook.Multiplayer && !Driver.PainterOpen;
    if (!want)
    {
      if (Studio.Anime.InBattle)
      {
        Studio.Anime.BattleOff();
      }
      return;
    }
    if (Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.2f;
    var whole = Whole || mode == "WholePicture";
    var info = "whole picture";
    var boxes = whole ? new List<Bounds>() : Boxes(out info);
    _last = info;
    Studio.Anime.BattleTick(boxes, Plugin.Cfg.BattleAnimeComic.Value, Plugin.Cfg.BattleAnimeRim.Value, whole);
  }

  internal static string Describe() => $"battle anime: setting {Plugin.Cfg.BattleAnime.Value}, in battle {SchemeExtras.BattleHook.InBattle}, multiplayer {SchemeExtras.BattleHook.Multiplayer}, on {Studio.Anime.InBattle}; {_last}";

  static List<Bounds> Boxes(out string info)
  {
    var found = new List<(Bounds Box, float Distance)>();
    info = "no battle view";
    var view = Game?.BattleView;
    var units = view?.UnitSystemActor;
    var spatial = VisualPuppetResolverService.Instance?.SpatialService;
    var cam = Camera.main;
    if (units == null || spatial == null || cam == null)
    {
      return new List<Bounds>();
    }
    var planes = GeometryUtility.CalculateFrustumPlanes(cam);
    var camAt = cam.transform.position;
    var ids = units.GetAllUnitEntityIDs();
    int seen = 0, hidden = 0;
    for (var i = 0; ids != null && i < ids.Count; i++)
    {
      var id = ids[i];
      UnitActor? unit = null;
      try
      {
        if (units.IsUnit(id, out var uid))
        {
          unit = units.GetUnitActor(uid);
        }
      }
      catch (Exception)
      {
      }
      if (unit == null || unit.WasCollected)
      {
        continue;
      }
      // Enemies in the fog stay unmarked (a box on empty ground would show where they are).
      if (view!.EntitySystemActor != null && !view.EntitySystemActor.IsVisible(id))
      {
        hidden++;
        continue;
      }
      var members = unit.MemberIds;
      for (var k = 0; members != null && k < members.Count; k++)
      {
        var m = members[k];
        if (!spatial.TryGetFloorPosition(m, out var floor))
        {
          continue;
        }
        var vehicle = false;
        try
        {
          vehicle = units.IsVehicle(m);
        }
        catch (Exception)
        {
        }
        // Tight around the models: the screen rectangle takes the ground inside it too.
        var size = (vehicle ? new Vector3(6f, 5f, 6f) : new Vector3(1.5f, 2.8f, 1.5f)) * Scale;
        // From a little above the ground (the ground under them stays as it is) to the top.
        var box = new Bounds(floor + Vector3.up * (size.y / 2f + 0.05f), size);
        if (!GeometryUtility.TestPlanesAABB(planes, box))
        {
          continue;
        }
        seen++;
        found.Add((box, (box.center - camAt).sqrMagnitude));
      }
    }
    var list = found.OrderBy(f => f.Distance).Take(Studio.Anime.MaxBoxes).Select(f => f.Box).ToList();
    var shown = string.Join(" ", list.Take(3).Select(b =>
    {
      var foot = cam.WorldToScreenPoint(new Vector3(b.center.x, b.min.y, b.center.z));
      return $"[{b.center.x:0.0},{b.min.y:0.0},{b.center.z:0.0} -> screen {foot.x:0},{Screen.height - foot.y:0}]";
    }));
    info = $"{list.Count} boxes ({seen} models in view, {hidden} units hidden, {ids?.Count ?? 0} units) {shown}";
    return list;
  }
}
