using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using KingArt.Dow.Pool;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Model pieces the game left on another layer than the rest of their unit (DblArchangel, Dec 26: "you can't click on
  /// the targeting squig to color him"). The Painter's click and its outlines skip them, while the paint bake does not:
  /// the Warboss's targetsquig, and the repaired Technoarcheologist's axe, flamer, phosphor blaster and plasma caliver
  /// (layer 9, everything else on layer 0; scan of all 587 model prefabs). In the Painter they get their unit's layer, and
  /// their own back when another model comes on show or the Painter closes (models are pooled and go to battles too).
  /// </summary>
  internal static class PieceLayers
  {
    static IntPtr _for;
    static readonly List<(GameObject Go, int Own)> Moved = new();

    /// <summary>LateUpdate while the Painter is open: once per model.</summary>
    internal static void Hold()
    {
      var model = Model;
      var at = model == null ? IntPtr.Zero : model.Pointer;
      if (at == _for)
      {
        return;
      }
      Restore();
      _for = at;
      if (model == null)
      {
        return;
      }
      var pieces = new List<GameObject>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<ModelLODController>(), true))
      {
        var entries = c.Cast<ModelLODController>()._entries;
        for (var i = 0; entries != null && i < entries.Length; i++)
        {
          if (entries[i]?._renderer is { } r)
          {
            pieces.Add(r.gameObject);
          }
        }
      }
      if (pieces.Count < 2)
      {
        return;
      }
      var main = pieces.FirstOrDefault(p => p.name == "main")?.layer ?? pieces.GroupBy(p => p.layer).OrderByDescending(g => g.Count()).First().Key;
      foreach (var p in pieces.Where(p => p.layer != main))
      {
        Moved.Add((p, p.layer));
        p.layer = main;
      }
      if (Moved.Count > 0)
      {
        Plugin.Logger.LogInfo($"Pieces: {string.Join(", ", Moved.Select(m => $"{m.Go.name} (layer {m.Own})"))} of {Scene?._archetype?.Identifier} put on layer {main}, so clicks and outlines reach them");
      }
    }

    internal static void Restore()
    {
      foreach (var (go, own) in Moved)
      {
        if (go != null && !go.WasCollected)
        {
          go.layer = own;
        }
      }
      Moved.Clear();
      _for = IntPtr.Zero;
    }
  }

  /// <summary>
  /// Details the game drew into a stock texture without a part of their own, so any style on the part around them wiped
  /// them out: the crosshair on the targeting squig's eye (Andreas, Dec 26). In the Painter's cleaned part masks they
  /// get a free part number: with no style they keep the stock look, and they can take a colour of their own.
  /// </summary>
  internal static class DrawnDetails
  {
    // Body part 21 "targeting_squid", material 31 "paper": no texel of the squig's mesh has it and no built-in Ork scheme
    // styles it.
    static readonly Vector2Int Crosshair = new(21, 31);
    static readonly Vector2Int CrosshairEye = new(21, 4);
    const string CrosshairMask = "ork_warboss_LOD0_APid";

    // Runs of texels (row from the bottom, first column, length) in the 4096 x 4096 mask: the dark lines of both halves
    // of the ring in the eye's stock colour map, at least two texels wide (the edge smoothing takes single ones away).
    static readonly int[] CrosshairRuns =
    {
      3756,3757,2, 3757,3756,4, 3758,3756,5, 3759,3759,2, 3759,3766,2, 3760,3758,2, 3760,3766,3, 3761,3758,2,
      3761,3767,2, 3762,3757,2, 3763,3757,2, 3764,3757,2, 3764,3770,2, 3765,3757,2, 3765,3770,2, 3766,3758,4,
      3767,3757,5, 3768,3755,7, 3769,3755,2, 3769,3758,2, 3770,3758,2, 3771,3758,2, 3772,3760,2, 3773,3760,3,
      3774,3761,3, 3775,3762,4, 3775,3771,2, 3776,3764,9, 3777,3766,8, 3778,3771,3, 3779,3771,2, 3780,3771,2,
      3786,3872,2, 3787,3863,6, 3787,3871,3, 3788,3859,14, 3789,3859,4, 3789,3869,5, 3790,3853,5, 3790,3870,5,
      3791,3853,5, 3791,3869,3, 3791,3873,3, 3792,3855,3, 3792,3869,2, 3792,3874,3, 3793,3855,4, 3793,3875,3,
      3794,3854,2, 3794,3857,2, 3794,3876,3, 3795,3854,2, 3795,3877,3, 3796,3878,2, 3797,3852,2, 3798,3852,2,
      3799,3852,2, 3800,3852,2, 3801,3852,2, 3802,3853,2, 3803,3853,2, 3804,3853,2, 3805,3858,2, 3806,3855,5,
      3807,3855,4, 3807,3879,3, 3808,3856,4, 3808,3879,3, 3809,3854,8, 3809,3869,2, 3810,3854,2, 3810,3860,11,
      3810,3875,2, 3811,3854,2, 3811,3862,7, 3811,3875,2,
    };

    /// <summary>A mask's bytes (RGBA) with the details' own part in.</summary>
    internal static void Apply(string mask, byte[] raw, int w, int h)
    {
      if (mask != CrosshairMask || w != 4096 || h != 4096)
      {
        return;
      }
      for (var i = 0; i + 2 < CrosshairRuns.Length; i += 3)
      {
        for (var k = 0; k < CrosshairRuns[i + 2]; k++)
        {
          var o = (CrosshairRuns[i] * w + CrosshairRuns[i + 1] + k) * 4;
          raw[o] = (byte)((Crosshair.x * 255 + 15) / 31);
          raw[o + 1] = (byte)((Crosshair.y * 255 + 15) / 31);
          raw[o + 3] = 255;
        }
      }
    }

    /// <summary>The parts of the unit on show and its details: their lines are too thin for the list's samples (triangle
    /// corners and centres).</summary>
    internal static HashSet<Vector2Int> With(HashSet<Vector2Int> parts)
    {
      if (Plugin.Cfg.CleanGameMasks.Value && Scene?._archetype?.Identifier == "ork_warboss" && parts.Contains(CrosshairEye))
      {
        parts.Add(Crosshair);
      }
      return parts;
    }

    internal static string? NameOf(Vector2Int part) =>
      part == Crosshair && Scene?._archetype?.Identifier == "ork_warboss" ? "targeting squig, crosshair" : null;
  }
}
