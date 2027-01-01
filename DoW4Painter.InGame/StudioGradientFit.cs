using System.Text.Json;
using Assets.Code.ArmyPainter.Serialization;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// "Fit gradient to the selected parts" (Andreas, Dec 26: "I always assume the gradient is scaled to the selected
  /// part"). The game lays a gradient over the whole model: on the Warboss's squig, 0.6 m of 8, any gradient is one flat
  /// colour. This makes a copy of the selected parts' style whose gradient runs over those parts as the original's runs
  /// over the game's box for the unit (8 m high for a Warboss of 5.5), and paints them with it; other parts with the
  /// original keep it.
  /// The game turns a style's centre and width into points in the model's own space with its own code
  /// (ArmyPainterSerializedGradientData.GetGradientLayer, asked here), so the values are searched against that and need
  /// no formula of ours. The bake's ramp goes in a straight line from the start point to the end point. A radial one has
  /// its centre in the start point and its outer and inner radius (metres) in the end point's x and y; the
  /// radius of the style is metres too, its offset a share of the box, its width is the inner radius' share of the outer (probed in game Dec 26).
  /// </summary>
  internal static class GradientFit
  {
    const string Tag = " (fitted";

    internal readonly record struct Ramp(Vector3 Start, Vector3 End, bool Radial);

    /// <summary>The gradient layers the game makes of a style's gradient on a model with these bounds.</summary>
    internal static List<Ramp> Ramps(ArmyPainterSerializedGradientData g, Vector3 bounds)
    {
      var list = new List<Ramp>();
      var all = g.GetGradientLayer(new ArmyPainterBrushLayer(), bounds);
      if (all == null)
      {
        return list;
      }
      var e = all.GetEnumerator();
      var move = e.Cast<Il2CppSystem.Collections.IEnumerator>();
      while (move.MoveNext())
      {
        if (e.Current?.gradient is { } r)
        {
          list.Add(new Ramp(r.start, r.end, r.shape > 0.5f));
        }
      }
      return list;
    }

    static string _meshes = "";

    /// <summary>The picked parts' surface in the model's own space (metres), one point per texel: the mesh the bake uses, drawn into its texture layout with the game's own position pass (as Freehand does; the
    /// mesh can't be read, and pieces of their own, as the Warboss's squig, are not in the unit's skinned mesh). The
    /// MeshDataTexture is no help: its values are 0..1, not places.</summary>
    static List<Vector3> Points(HashSet<Vector2Int> picked)
    {
      var mine = new List<Vector3>();
      var note = new List<string>();
      var bakers = Scene?._bakers;
      for (var i = 0; bakers != null && i < bakers.Count; i++)
      {
        if (bakers[i]?._modelData is not { } md || !Parts.OnShow(md) || md.SourceMesh is not { } mesh
          || bakers[i].Library?._positionTexture is not { } pass || pass._material is not { } mat)
        {
          continue;
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        const int w = 1024, h = 1024;
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var read = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
        var was = RenderTexture.active;
        var cmd = new UnityEngine.Rendering.CommandBuffer { name = "DoW4Painter positions" };
        cmd.SetRenderTarget(rt);
        cmd.ClearRenderTarget(false, true, new Color(0, 0, 0, 0));
        cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
        for (var s = 0; s < mesh.subMeshCount; s++)
        {
          cmd.DrawMesh(mesh, Matrix4x4.identity, mat, s, pass._positionPass);
        }
        Graphics.ExecuteCommandBuffer(cmd);
        cmd.Release();
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        RenderTexture.active = was;
        RenderTexture.ReleaseTemporary(rt);
        var raw = MaskClean.Bytes(read.GetRawTextureData());
        var partOf = Parts.PartLookupOf(md);
        var before = mine.Count;
        bool Drawn(int o) => BitConverter.ToInt32(raw, o) != 0 || BitConverter.ToInt32(raw, o + 4) != 0 || BitConverter.ToInt32(raw, o + 8) != 0 || BitConverter.ToInt32(raw, o + 12) != 0;
        // The drawing can come out upside down: the way up that covers the model's parts is right.
        int straight = 0, turned = 0;
        for (var y = 0; y < h; y += 8)
        {
          for (var x = 0; x < w; x += 8)
          {
            var has = partOf(new Vector2((x + 0.5f) / w, (y + 0.5f) / h)) != null;
            straight += has == Drawn((y * w + x) * 16) ? 1 : 0;
            turned += has == Drawn(((h - 1 - y) * w + x) * 16) ? 1 : 0;
          }
        }
        var flip = turned > straight;
        for (var y = 0; y < h; y++)
        {
          for (var x = 0; x < w; x++)
          {
            if (partOf(new Vector2((x + 0.5f) / w, (y + 0.5f) / h)) is not { } part)
            {
              continue;
            }
            if (!picked.Contains(part))
            {
              continue;
            }
            var o = ((flip ? h - 1 - y : y) * w + x) * 16;
            if (!Drawn(o))
            {
              continue;
            }
            mine.Add(new Vector3(BitConverter.ToSingle(raw, o), BitConverter.ToSingle(raw, o + 4), BitConverter.ToSingle(raw, o + 8)));
          }
        }
        UnityEngine.Object.Destroy(read);
        note.Add($"{md.name} {w}x{h}: {mine.Count - before} texels picked, {(flip ? "turned" : "straight")} {Math.Max(straight, turned) * 64f / (w * h):0.00} ({clock.ElapsedMilliseconds} ms)");
      }
      _read = string.Join(", ", note);
      return mine;
    }

    static string _read = "";

    /// <summary>How far points reach along a direction, without the outermost 0.2 % at either end (seam texels).</summary>
    static (float Lo, float Hi) Along(List<Vector3> points, Vector3 dir)
    {
      var at = points.Select(p => Vector3.Dot(p, dir)).ToArray();
      Array.Sort(at);
      var skip = at.Length / 500;
      return (at[skip], at[at.Length - 1 - skip]);
    }

    /// <summary>The style the selected parts show: the last Advanced style on them, else their base style.</summary>
    static ArmyPainterMaterial? StyleOf(ArmyPainterArchetypeData data, HashSet<Vector2Int> picked)
    {
      bool On(Il2CppSystem.Collections.Generic.List<Vector2Int>? l)
      {
        for (var i = 0; l != null && i < l.Count; i++)
        {
          if (picked.Contains(l[i]))
          {
            return true;
          }
        }
        return false;
      }
      var scheme = Painter?._workingScheme;
      var advanced = data.AdvancedTargets;
      ArmyPainterMaterial? found = null, plain = null;
      for (var i = (advanced?.Count ?? 0) - 1; scheme != null && i >= 0; i--)
      {
        if (On(advanced![i]?.TargetList) && ById(scheme, advanced[i].MaterialIdentifier) is { } m)
        {
          if (HasGradient(m))
          {
            return m;
          }
          found ??= m;
        }
      }
      if (found != null)
      {
        return found;
      }
      var based = data.BaseMaterialTargets;
      for (var i = 0; scheme != null && based != null && i < based.Count; i++)
      {
        if (On(based[i]?.MaterialTargets) && ById(scheme, based[i].AssignedMaterialIdentifier) is { } m)
        {
          if (HasGradient(m))
          {
            return m;
          }
          plain ??= m;
        }
      }
      return plain;
    }

    internal static ArmyPainterMaterial? ById(ArmyPainterSchemeData scheme, string? id)
    {
      if (string.IsNullOrEmpty(id))
      {
        return null;
      }
      var custom = scheme.AdvancedStyles;
      for (var i = 0; custom != null && i < custom.Count; i++)
      {
        if (custom[i]?.Identifier == id)
        {
          return custom[i];
        }
      }
      var map = scheme.BaseValues?._baseMaterialMapping;
      if (map != null)
      {
        foreach (var kv in map)
        {
          if (kv.Key == id || kv.Value?.Identifier == id)
          {
            return kv.Value;
          }
        }
      }
      return null;
    }

    static ArmyPainterMaterial? Original(ArmyPainterSchemeData scheme, ArmyPainterMaterial style)
    {
      var at = style.DisplayName?.IndexOf(Tag, StringComparison.Ordinal) ?? -1;
      if (at < 0)
      {
        return null;
      }
      var name = style.DisplayName![..at];
      var custom = scheme.AdvancedStyles;
      for (var i = 0; custom != null && i < custom.Count; i++)
      {
        if (custom[i] is { } m && m.DisplayName == name && HasGradient(m))
        {
          return m;
        }
      }
      return null;
    }

    static bool HasGradient(ArmyPainterMaterial m) => m.GradientData is { } g && g.GradientType.ToString() != "None" && m.MaterialType.ToString().Contains("Gradient");

    internal static string Last { get; private set; } = "";

    internal static string Fit()
    {
      if (Painter?._workingScheme is not { } scheme || Scene?._archetype?.Identifier is not { Length: > 0 } unit)
      {
        return "Open a scheme in the Advanced painter first";
      }
      var picked = new HashSet<Vector2Int>();
      var sel = Scene.GetSelectedBodyParts();
      for (var i = 0; sel != null && i < sel.Count; i++)
      {
        picked.Add(sel[i]);
      }
      if (picked.Count == 0 && Parts.LastPainted is var (on, last) && on == unit && last.Count > 0)
      {
        // Painted just now, and so no longer selected.
        var again = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        foreach (var p in last)
        {
          picked.Add(p);
          again.Add(p);
        }
        Parts.Select(again);
      }
      if (picked.Count == 0)
      {
        return "Select the parts the gradient should fit first";
      }
      var dict = scheme.ArchetypeDataDictionary;
      var data = dict != null && dict.ContainsKey(unit) ? dict[unit] : null;
      if (data == null || StyleOf(data, picked) is not { } style)
      {
        return "The selected parts have no style yet: paint them with a gradient style first";
      }
      if (!HasGradient(style))
      {
        return $"\"{style.DisplayName}\" on the selected parts has no gradient: paint them with a gradient style first";
      }
      var mine = Points(picked);
      if (mine.Count < 3)
      {
        Last = _read;
        return "The selected parts were not found on the model";
      }
      var reach = mine.Aggregate(mine[0], Vector3.Max) - mine.Aggregate(mine[0], Vector3.Min);
      if (reach.magnitude < 0.01f)
      {
        // The Warboss's squig's eye: folded into one point in the mesh, opened by its bones.
        Last = $"{reach.magnitude * 1000f:0.0} mm across; {_read}";
        return "These parts are folded into one point in the game's model, so a gradient can only be one colour on them";
      }
      // Fitted before: start from the style it was made from, so fitting it to other parts gives the same as the first time.
      var source = Original(scheme, style) ?? style;
      var d = Palette.Describe(source);
      if (d["gradient"] is not Dictionary<string, object?> gd || Solve(source, data.GradientBounds, mine, gd) is not { } note)
      {
        return "This gradient could not be fitted to the selected parts";
      }
      var name = string.IsNullOrEmpty(style.DisplayName) ? "Gradient" : style.DisplayName;
      var at = name.IndexOf(Tag, StringComparison.Ordinal);
      name = (at >= 0 ? name[..at] : name) + Tag;
      var styles = scheme.AdvancedStyles;
      var used = new HashSet<string>();
      for (var i = 0; styles != null && i < styles.Count; i++)
      {
        used.Add(styles[i]?.DisplayName ?? "");
      }
      var full = name + ")";
      using var doc = JsonDocument.Parse(JsonSerializer.Serialize(d));
      // The same fit made before is used again.
      var want = JsonSerializer.Serialize(Palette.Describe(Palette.Build(doc.RootElement)));
      ArmyPainterMaterial? same = null;
      for (var i = 0; styles != null && i < styles.Count && same == null; i++)
      {
        same = styles[i]?.DisplayName?.StartsWith(name) == true && JsonSerializer.Serialize(Palette.Describe(styles[i])) == want ? styles[i] : null;
      }
      for (var n = 2; same == null && used.Contains(full); n++)
      {
        full = $"{name} {n})";
      }
      full = same?.DisplayName ?? full;
      var got = Ramps(Palette.Build(doc.RootElement).GradientData, data.GradientBounds);
      note += "; ramps " + string.Join(" | ", got.Select(r => $"{r.Start:F2}->{r.End:F2}"));
      var (made, _) = Palette.AddMaterial(full, () => Palette.Build(doc.RootElement), true);
      Last = $"{unit} (gradient box {data.GradientBounds:F2}) {picked.Count} part(s), \"{style.DisplayName}\" -> \"{full}\": {note}; {_read}";
      Plugin.Logger.LogInfo("Gradient fit: " + Last);
      History.Poke();
      return made == null ? "Custom Styles is full: delete one in the Painter first" : $"\"{full}\" runs over the selected parts";
    }

    /// <summary>Sets centre, width (and the reflected stripe's width, or a radial gradient's place and size) in the
    /// style's description so its ramps cover the picked points as they covered the game's box. A note, or null.</summary>
    static string? Solve(ArmyPainterMaterial style, Vector3 bounds, List<Vector3> mine, Dictionary<string, object?> gd)
    {
      // A copy to try values on: the style itself is in use.
      using var doc = JsonDocument.Parse(JsonSerializer.Serialize(Palette.Describe(style)));
      var g = Palette.Build(doc.RootElement).GradientData;
      if (g == null)
      {
        return null;
      }
      var was = Ramps(g, bounds);
      if (was.Count == 0)
      {
        return null;
      }
      if (was[0].Radial)
      {
        return Radial(g, bounds, mine, gd, was);
      }
      // The way it runs and its full length: the same gradient at its softest, in the middle, not reflected (a hard edge,
      // width 1, starts and ends in the same point).
      var (width, centre, kind) = (g.Width, g.GradientCenterOffset, g.GradientType);
      (g.Width, g.GradientCenterOffset, g.GradientType) = (0f, 0.5f, GradientType.Normal);
      var full = Ramps(g, bounds);
      (g.Width, g.GradientCenterOffset, g.GradientType) = (width, centre, kind);
      var dir = full.Count == 0 ? Vector3.zero : full[0].End - full[0].Start;
      if (dir.sqrMagnitude < 1e-10f)
      {
        return null;
      }
      dir = dir.normalized;
      float mlo = Vector3.Dot(full[0].Start, dir), mhi = Vector3.Dot(full[0].End, dir);
      var (lo, hi) = Along(mine, dir);
      if (style.DisplayName?.Contains(Tag) == true)
      {
        // Fitted before and its original is gone: what its ramps span is what goes onto these parts.
        var ends = was.SelectMany(r => new[] { Vector3.Dot(r.Start, dir), Vector3.Dot(r.End, dir) }).ToList();
        (mlo, mhi) = (ends.Min(), ends.Max());
      }
      if (mhi - mlo < 1e-5f || hi - lo < 1e-5f)
      {
        return null;
      }
      var k = (hi - lo) / (mhi - mlo);
      var want = was.SelectMany(r => new[] { Vector3.Dot(r.Start, dir), Vector3.Dot(r.End, dir) }).Select(x => lo + (x - mlo) * k).ToArray();
      var reflect = g.GradientType.ToString().Contains("Reflect");
      var x = reflect ? new[] { (double)g.GradientCenterOffset, g.Width, g.ReflectWideness } : new[] { (double)g.GradientCenterOffset, g.Width };
      double[] Miss(double[] p)
      {
        g.GradientCenterOffset = (float)p[0];
        g.Width = (float)p[1];
        if (reflect)
        {
          g.ReflectWideness = (float)p[2];
        }
        var now = Ramps(g, bounds).SelectMany(r => new[] { Vector3.Dot(r.Start, dir), Vector3.Dot(r.End, dir) }).ToArray();
        return want.Select((w, i) => i < now.Length ? (now[i] - w) / (double)(hi - lo) : 1d).ToArray();
      }
      var (best, miss) = Search(Miss, x);
      gd["center"] = Math.Round(best[0], 5);
      gd["width"] = Math.Round(best[1], 5);
      if (reflect)
      {
        gd["reflect"] = Math.Round(best[2], 5);
      }
      return $"box {mlo:0.00}..{mhi:0.00} m, parts {lo:0.00}..{hi:0.00} m; centre {x[0]:0.###} -> {best[0]:0.####}, width {x[1]:0.###} -> {best[1]:0.####}"
        + (reflect ? $", stripe {x[2]:0.###} -> {best[2]:0.####}" : "") + $"; off by {miss:0.000} of the parts' length";
    }

    static string? Radial(ArmyPainterSerializedGradientData g, Vector3 bounds, List<Vector3> mine, Dictionary<string, object?> gd, List<Ramp> was)
    {
      // A spot on the parts' surface, on the side being looked at (round the parts' middle, inside them, the whole surface
      // is about as far away and gets one colour; seen Dec 26), reaching over most of the parts.
      Vector3 lo = mine[0], hi = mine[0];
      foreach (var q in mine)
      {
        lo = Vector3.Min(lo, q);
        hi = Vector3.Max(hi, q);
      }
      var middle = (lo + hi) / 2f;
      var look = Vector3.up;
      if (Model != null && (Cam ?? Camera.main) is { } cam)
      {
        look = (Model.InverseTransformPoint(cam.transform.position) - middle).normalized;
      }
      var aside = (hi - lo).magnitude * 0.05f;
      var centre = mine.OrderBy(q => Vector3.Cross(q - middle, look).magnitude - (Vector3.Dot(q - middle, look) > 0 ? aside : 0)).First();
      var far = mine.Select(q => (q - centre).magnitude).ToArray();
      Array.Sort(far);
      var radius = far[far.Length - 1 - far.Length / 500] * 0.7f;
      if (radius < 1e-4f)
      {
        return null;
      }
      // The offset is a share of the box, not metres: how far one step moves the centre is measured on each axis.
      var o = g.RadialPositionOffset;
      var from = o;
      for (var axis = 0; axis < 3; axis++)
      {
        var step = from;
        step[axis] += 0.1f;
        g.RadialPositionOffset = step;
        var moved = (Ramps(g, bounds)[0].Start[axis] - was[0].Start[axis]) / 0.1f;
        o[axis] = Math.Abs(moved) < 1e-5f ? from[axis] : from[axis] + (centre[axis] - was[0].Start[axis]) / moved;
      }
      g.RadialPositionOffset = from;
      gd["offset"] = new[] { Math.Round(o.x, 5), Math.Round(o.y, 5), Math.Round(o.z, 5) };
      gd["radius"] = Math.Round(radius, 5);
      return $"radial, parts' middle {middle:F2}, seen from {look:F2}; centre {was[0].Start:F2} -> {centre:F2}, radius {g.RadiusSize:0.###} -> {radius:0.###}";
    }

    /// <summary>Damped least squares with measured slopes: the game's points are straight-line in these values.</summary>
    static (double[] Best, double Miss) Search(Func<double[], double[]> miss, double[] from)
    {
      static double Norm(double[] e) => Math.Sqrt(e.Sum(v => v * v) / Math.Max(1, e.Length));
      var x = (double[])from.Clone();
      var e0 = miss(x);
      var damp = 1e-6;
      for (var round = 0; round < 60 && Norm(e0) > 1e-5; round++)
      {
        var n = x.Length;
        var j = new double[n][];
        for (var i = 0; i < n; i++)
        {
          var p = (double[])x.Clone();
          var h = Math.Max(1e-3, Math.Abs(p[i]) * 0.02);
          p[i] += h;
          var e1 = miss(p);
          j[i] = e1.Select((v, r) => (v - e0[r]) / h).ToArray();
        }
        var a = new double[n, n + 1];
        for (var r = 0; r < n; r++)
        {
          for (var c = 0; c < n; c++)
          {
            a[r, c] = j[r].Select((v, i) => v * j[c][i]).Sum() + (r == c ? damp + 1e-9 : 0);
          }
          a[r, n] = -j[r].Select((v, i) => v * e0[i]).Sum();
        }
        var step = Gauss(a, n);
        var next = x.Select((v, i) => v + step[i]).ToArray();
        var e = miss(next);
        if (Norm(e) < Norm(e0))
        {
          x = next;
          e0 = e;
          damp = Math.Max(damp / 10, 1e-9);
        }
        else if ((damp *= 10) > 1e6)
        {
          break;
        }
      }
      miss(x);
      return (x, Norm(e0));
    }

    static double[] Gauss(double[,] a, int n)
    {
      for (var c = 0; c < n; c++)
      {
        var p = c;
        for (var r = c + 1; r < n; r++)
        {
          p = Math.Abs(a[r, c]) > Math.Abs(a[p, c]) ? r : p;
        }
        for (var k = c; k <= n; k++)
        {
          (a[c, k], a[p, k]) = (a[p, k], a[c, k]);
        }
        for (var r = 0; r < n && Math.Abs(a[c, c]) > 1e-15; r++)
        {
          if (r != c)
          {
            var f = a[r, c] / a[c, c];
            for (var k = c; k <= n; k++)
            {
              a[r, k] -= f * a[c, k];
            }
          }
        }
      }
      var x = new double[n];
      for (var i = 0; i < n; i++)
      {
        x[i] = Math.Abs(a[i, i]) > 1e-15 ? a[i, n] / a[i, i] : 0;
      }
      return x;
    }

    /// <summary>Dev bridge "gradprobe": the points the game makes for a grid of values, on bounds 2 x 4 x 6.</summary>
    internal static string Probe()
    {
      var lines = new List<string>();
      foreach (var type in Enum.GetNames(typeof(GradientType)).Where(n => n != "None"))
      {
        foreach (var (c, w, r) in new[] { (0.5f, 1f, 0.5f), (0.5f, 0.2f, 0.5f), (0.2f, 0.2f, 0.5f), (-0.5f, 0.2f, 0.5f), (1.5f, 0.2f, 0.5f), (0.5f, 0.01f, 0.5f), (0.5f, 0.2f, 0.1f), (0.5f, 0.2f, 0f) })
        {
          using var doc = JsonDocument.Parse("{\"type\":\"Gradient\",\"color\":\"#101010\",\"gradient\":{\"type\":\"" + type + "\",\"rotationX\":0,\"rotationY\":0,\"center\":" + F(c) + ",\"width\":" + F(w) + ",\"reflect\":" + F(r) + ",\"radius\":" + F(r) + ",\"color\":\"#F0F0F0\"}}");
          var g = Palette.Build(doc.RootElement).GradientData;
          var ramps = Ramps(g, new Vector3(2, 4, 6));
          lines.Add($"{type} c {c} w {w} r {r} (kept {g.GradientCenterOffset} {g.Width} {g.ReflectWideness} {g.RadiusSize}): " + string.Join(" | ", ramps.Select(x => $"{x.Start:F2}->{x.End:F2}{(x.Radial ? " radial" : "")}")));
        }
      }
      return string.Join("\n", lines);
      static string F(float v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
  }
}
