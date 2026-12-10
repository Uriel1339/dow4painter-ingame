using System.Collections;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// Phase 0 without looking at pictures: test paint goes into the Painter's bake of the first model on show, the baked
/// textures are read back (scaled down) and compared with a bake without it. Answers: does a recipe show paint where
/// the mask is 1 and leave the scheme alone where it is 0 (test 2), is the mask mapped 1:1 on the UVs, which mask
/// channel works (test 3), which call re-bakes and how fast (test 5), and does a dab land where the hit test says (test
/// 6). Nothing is saved; the scheme isn't touched. Results go to BepInEx/config/DoW4Painter.Freehand/selftest.txt.
/// </summary>
internal static class SelfTest
{
  static IEnumerator? _run;
  static readonly List<string> Lines = new();
  static Dictionary<string, string>? _savedRecipe;
  static string? _savedChannel;
  static bool _savedShow;
  static string Path => System.IO.Path.Combine(Plugin.Folder, "selftest.txt");

  internal static bool Running => _run != null;

  internal static string Start(string what)
  {
    if (_run != null)
    {
      return "already running";
    }
    if (!Game.PainterOpen || Game.Bakers().Count == 0)
    {
      return "open the Painter with a unit first";
    }
    Lines.Clear();
    _savedRecipe = new Dictionary<string, string>(BakeHook.Recipe);
    _savedChannel = BakeHook.ChannelOverride;
    _savedShow = BakeHook.Show;
    _run = Run(what);
    return "started; results in " + Path;
  }

  /// <summary>Steps of nested waits (a step that yields an IEnumerator runs it to the end first).</summary>
  static readonly Stack<IEnumerator> Nested = new();

  internal static void Tick()
  {
    if (_run == null)
    {
      return;
    }
    try
    {
      while (true)
      {
        var top = Nested.Count > 0 ? Nested.Peek() : _run;
        if (!top.MoveNext())
        {
          if (Nested.Count == 0)
          {
            Finish(false);
            return;
          }
          Nested.Pop();
          continue;
        }
        if (top.Current is IEnumerator inner)
        {
          Nested.Push(inner);
          continue;
        }
        return;
      }
    }
    catch (Exception e)
    {
      Say("ERROR " + e);
      Finish(true);
    }
  }

  static void Finish(bool failed)
  {
    _run = null;
    Nested.Clear();
    BakeHook.TestPaint?.Clear();
    BakeHook.TestPaint = null;
    BakeHook.Show = _savedShow;
    if (failed && _savedRecipe != null)
    {
      BakeHook.Recipe.Clear();
      foreach (var kv in _savedRecipe)
      {
        BakeHook.Recipe[kv.Key] = kv.Value;
      }
      BakeHook.ChannelOverride = _savedChannel;
    }
    Say("done; recipe now " + string.Join(" ", BakeHook.Recipe.Select(kv => kv.Key + "=" + kv.Value)) + "; channel " + BakeHook.Channel);
    Brush.RequestBake();
  }

  static void Say(string s)
  {
    Lines.Add(s);
    Plugin.Logger.LogInfo("Freehand self test: " + s);
    try
    {
      Directory.CreateDirectory(Plugin.Folder);
      File.WriteAllLines(Path, Lines);
    }
    catch (Exception)
    {
      // Next line tries again.
    }
  }

  static int _waited;
  static string? _way;
  static bool _baked;

  /// <summary>Asks for a re-bake and waits (up to 3 s) until the Painter's bake has run, plus a few frames for the GPU.</summary>
  static IEnumerator Bake(string way)
  {
    if (way == "dirty" && _way != null)
    {
      way = _way;
    }
    var before = BakeHook.PainterBakes;
    var beforeBake = BakeHook.BakeCalls;
    Game.Rebake(way);
    _waited = 0;
    while (_waited < 180 && BakeHook.PainterBakes == before && BakeHook.BakeCalls == beforeBake)
    {
      _waited++;
      yield return null;
    }
    _baked = BakeHook.PainterBakes != before || BakeHook.BakeCalls != beforeBake;
    for (var i = 0; i < 6; i++)
    {
      yield return null;
    }
  }

  /// <summary>The baker's outputs read back at n x n, RGB 0..1 per texture (row 0 = v 0).</summary>
  static List<float[]> Read(ArmyPainterModelBakerScope b, int n)
  {
    var list = new List<float[]>();
    var tex = b.RenderTexture?._textures;
    for (var i = 0; tex != null && i < tex.Length; i++)
    {
      list.Add(tex[i] == null ? Array.Empty<float>() : ReadOne(tex[i], n));
    }
    return list;
  }

  static float[] ReadOne(Texture t, int n)
  {
    var rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    Graphics.Blit(t, rt);
    var prev = RenderTexture.active;
    RenderTexture.active = rt;
    var t2 = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
    t2.ReadPixels(new Rect(0, 0, n, n), 0, 0);
    t2.Apply(false, false);
    RenderTexture.active = prev;
    RenderTexture.ReleaseTemporary(rt);
    var px = t2.GetPixels32();
    var s = px.AsSpan();
    var f = new float[n * n * 3];
    for (var i = 0; i < n * n; i++)
    {
      f[i * 3] = s[i].r / 255f;
      f[i * 3 + 1] = s[i].g / 255f;
      f[i * 3 + 2] = s[i].b / 255f;
    }
    Object.Destroy(t2);
    return f;
  }

  static float Green(float[] a, int i) => a[i * 3 + 1] - MathF.Max(a[i * 3], a[i * 3 + 2]);

  static float Diff(float[] a, float[] b, int i) => MathF.Abs(a[i * 3] - b[i * 3]) + MathF.Abs(a[i * 3 + 1] - b[i * 3 + 1]) + MathF.Abs(a[i * 3 + 2] - b[i * 3 + 2]);

  /// <summary>Test paint: green on a square of UV space (u, v from 0.1 to 0.4) on this model.</summary>
  static ModelPaint SquarePaint(string guid)
  {
    var mp = new ModelPaint { Scheme = "__selftest", Model = guid, Size = 1024 };
    var l = new PaintLayer(0, 255, 0, mp.Size);
    mp.Layers.Add(l);
    for (var y = (int)(0.1f * mp.Size); y < (int)(0.4f * mp.Size); y++)
    {
      for (var x = (int)(0.1f * mp.Size); x < (int)(0.4f * mp.Size); x++)
      {
        l.Cov[y * mp.Size + x] = 255;
      }
    }
    return mp;
  }

  /// <summary>Compares a bake with test paint to the plain bake: inside the square (paint expected) and outside (the
  /// scheme expected unchanged). Returns (share of inside texels that turned green, share of outside texels that turned
  /// green: tiling, share of outside texels changed some other way: the layer hides the scheme).</summary>
  static (float In, float OutGreen, float OutOther) Score(float[] baseA, float[] a, int n)
  {
    int inside = 0, inGreen = 0, outside = 0, outGreen = 0, outOther = 0;
    for (var y = 0; y < n; y++)
    {
      for (var x = 0; x < n; x++)
      {
        float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
        var i = y * n + x;
        var green = Green(a, i) > 0.25f && Green(baseA, i) < 0.15f;
        if (u > 0.13f && u < 0.37f && v > 0.13f && v < 0.37f)
        {
          inside++;
          inGreen += green ? 1 : 0;
        }
        else if (u < 0.07f || u > 0.43f || v < 0.07f || v > 0.43f)
        {
          outside++;
          if (green)
          {
            outGreen++;
          }
          else if (Diff(a, baseA, i) > 0.08f)
          {
            outOther++;
          }
        }
      }
    }
    return ((float)inGreen / Math.Max(1, inside), (float)outGreen / Math.Max(1, outside), (float)outOther / Math.Max(1, outside));
  }

  static readonly (string Name, string[] Recipe)[] Recipes =
  {
    ("pattern, color0 clear (default)", new[] { "base=pattern", "color0=clear" }),
    ("pattern as the game makes it", new[] { "base=pattern" }),
    ("pattern, color and color0 clear", new[] { "base=pattern", "color=clear", "color0=clear" }),
    ("pattern, color0 = paint at alpha 0", new[] { "base=pattern", "color0=paint0" }),
    ("pattern, color0 clear, source opacity 0", new[] { "base=pattern", "color0=clear", "source=0" }),
    ("copy of the base layer, color1 = paint, color0 clear", new[] { "base=copy", "color0=clear" }),
    ("copy, color = paint at alpha 0, color0 clear", new[] { "base=copy", "color=paint0", "color0=clear" }),
    ("pattern, color0 clear, gradient pattern = mask, gradient alpha 1", new[] { "base=pattern", "color0=clear", "gpattern=mask", "galpha=1", "gstrength=1" }),
    ("copy, color = paint, gradient pattern = mask, gradient alpha 1", new[] { "base=copy", "color=paint", "color1=paint", "gpattern=mask", "galpha=1", "gstrength=1" }),
  };

  static void SetRecipe(string[] r)
  {
    BakeHook.DefaultRecipe();
    BakeHook.Recipe.Remove("color0");
    foreach (var kv in r)
    {
      var p = kv.Split('=', 2);
      BakeHook.Recipe[p[0]] = p[1];
    }
  }

  static IEnumerator Run(string what)
  {
    var all = what == "all";
    var b = Game.Bakers()[0];
    var guid = b.AssetGUID ?? "";
    const int n = 128;
    Say($"model {Game.Model?.name}, baker {b._modelData?.name} {guid}, scheme '{Game.SchemeTitle}' {Game.SchemeId}");
    Say("test 1, bakers:\n" + BakeHook.Bakers());
    Say("stack of the first baker:\n" + BakeHook.Dump(b));
    Say("pattern layer probe:\n" + BakeHook.ProbePattern());

    if (all || what == "rebake")
    {
      // Test 5: which call re-bakes, how soon, and the bake's CPU time.
      BakeHook.Show = false;
      foreach (var way in new[] { "dirty", "flag", "apply", "refresh", "preview", "base", "direct" })
      {
        yield return Bake(way);
        Say($"test 5, re-bake by {way}: {(_baked ? $"baked after {_waited} frames" : "no bake within 180 frames")} (RenderCallback seen {BakeHook.PainterBakes}, Bake {BakeHook.BakeCalls})");
        if (_baked && _way == null)
        {
          _way = way;
        }
      }
      Say("test 5: using re-bake way " + (_way ?? Plugin.Cfg.Rebake.Value));
    }

    BakeHook.Show = false;
    yield return Bake("dirty");
    var plain = Read(b, n);
    Say($"plain bake read back: {plain.Count} textures ({string.Join(", ", plain.Select(p => p.Length / 3 + " px"))})");
    yield return Bake("dirty");
    var plain2 = Read(b, n);
    var noise = plain.Count > 0 && plain[0].Length > 0 ? Enumerable.Range(0, n * n).Count(i => Diff(plain[0], plain2[0], i) > 0.08f) / (float)(n * n) : -1;
    Say($"two plain bakes differ in {noise:P1} of texels (should be about 0)");

    BakeHook.Show = true;
    BakeHook.TestPaint = SquarePaint(guid);
    string[]? best = null;
    if (BakeHook.Route == "overlay" && (all || what == "recipes" || what == "overlay"))
    {
      // Route a3: the square drawn over the colour target.
      foreach (var flip in new[] { false, true })
      {
        Overlay.FlipV = flip;
        BakeHook.TestPaint.MarkDirty();
        yield return Bake("dirty");
        var got = Read(b, n);
        var (inn, outGreen, outOther) = Score(plain[0], got[0], n);
        var others = string.Join(" ", Enumerable.Range(1, Math.Min(got.Count, plain.Count) - 1)
          .Select(k => $"tex{k} changed {Enumerable.Range(0, n * n).Count(i => got[k].Length > 0 && Diff(got[k], plain[k], i) > 0.08f) / (float)(n * n):P0}"));
        var ok = inn > 0.5f && outOther < 0.03f && outGreen < 0.01f;
        Say($"test 2, overlay flip {flip}: green inside {inn:P0}, green outside {outGreen:P1}, outside changed otherwise {outOther:P1} -> {(ok ? "PAINT ON TOP, SCHEME KEPT" : "not right")}; {others}; {Overlay.Last}");
        if (ok)
        {
          break;
        }
      }
      Say($"test 2: overlay flip {Overlay.FlipV}");
    }
    else if (all || what == "recipes")
    {
      // Test 2: which layer shows the paint on top of the scheme without hiding it, mapped 1:1 on the UVs.
      foreach (var (name, recipe) in Recipes)
      {
        SetRecipe(recipe);
        BakeHook.TestPaint.MarkDirty();
        yield return Bake("dirty");
        var got = Read(b, n);
        if (got.Count == 0 || got[0].Length == 0 || plain.Count == 0)
        {
          Say($"test 2, {name}: nothing read back");
          continue;
        }
        var (inn, outGreen, outOther) = Score(plain[0], got[0], n);
        var others = string.Join(" ", Enumerable.Range(1, Math.Min(got.Count, plain.Count) - 1)
          .Select(k => $"tex{k} changed {Enumerable.Range(0, n * n).Count(i => got[k].Length > 0 && Diff(got[k], plain[k], i) > 0.08f) / (float)(n * n):P0}"));
        var ok = inn > 0.08f && outOther < 0.03f && outGreen < 0.01f;
        Say($"test 2, {name}: green inside {inn:P0}, green outside {outGreen:P1}, outside changed otherwise {outOther:P1} -> {(ok ? "PAINT ON TOP, SCHEME KEPT" : inn <= 0.08f ? "no paint" : outOther >= 0.03f ? "hides the scheme" : "tiled or misplaced")}; {others}; {BakeHook.LastInject}");
        if (ok && best == null)
        {
          best = recipe;
        }
      }
      Say(best == null ? "test 2: no recipe passed" : "test 2: first passing recipe " + string.Join(" ", best));
    }
    SetRecipe(best ?? Recipes[0].Recipe);

    if (BakeHook.Route != "overlay" && (all || what == "channels"))
    {
      // Test 3: which channel of the mask the layer reads.
      var works = new List<string>();
      foreach (var ch in new[] { "RGBA", "R", "G", "B", "A", "R8", "A8" })
      {
        BakeHook.ChannelOverride = ch;
        BakeHook.TestPaint.MarkDirty();
        yield return Bake("dirty");
        var got = Read(b, n);
        if (got.Count == 0 || got[0].Length == 0)
        {
          continue;
        }
        var (inn, outGreen, outOther) = Score(plain[0], got[0], n);
        Say($"test 3, mask in {ch}: green inside {inn:P0}, outside green {outGreen:P1}, outside changed {outOther:P1}");
        if (inn > 0.08f)
        {
          works.Add(ch);
        }
      }
      // The cheapest texture that works: one channel beats RGBA.
      BakeHook.ChannelOverride = works.Contains("R8") ? "R8" : works.Contains("A8") ? "A8" : works.Contains("RGBA") ? "RGBA" : works.FirstOrDefault();
      Say($"test 3: channels that work [{string.Join(", ", works)}]; using {BakeHook.Channel}");
    }

    if (what == "metal" || what == "primer")
    {
      // Metal: the mask map's red channel (metallic) inside a painted square, plain / metal paint / acrylic paint.
      // Primer: share of colour-map texels near plastic grey, and metallic, with the primer on.
      float MeanR(float[] t, bool inside)
      {
        double sum = 0;
        var cnt = 0;
        for (var y = 0; y < n; y++)
        {
          for (var x = 0; x < n; x++)
          {
            float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
            var inn = u > 0.13f && u < 0.37f && v > 0.13f && v < 0.37f;
            if (inn == inside)
            {
              sum += t[(y * n + x) * 3];
              cnt++;
            }
          }
        }
        return (float)(sum / Math.Max(1, cnt));
      }
      if (what == "metal")
      {
        BakeHook.TestPaint = SquarePaint(guid);
        BakeHook.TestPaint.Layers[0].Metal = true;
        BakeHook.Show = true;
        yield return Bake("dirty");
        var metal = Read(b, n);
        BakeHook.TestPaint.Layers[0].Metal = false;
        BakeHook.TestPaint.MarkDirty();
        yield return Bake("dirty");
        var acrylic = Read(b, n);
        var k = Overlay.MaskTarget;
        Say($"metal: mask map (texture {k}) red inside the square: plain {MeanR(plain[k], true):0.00}, metal paint {MeanR(metal[k], true):0.00}, acrylic paint {MeanR(acrylic[k], true):0.00}; outside {MeanR(plain[k], false):0.00} / {MeanR(metal[k], false):0.00} / {MeanR(acrylic[k], false):0.00}");
      }
      else
      {
        var mp = new ModelPaint { Scheme = "__selftest", Model = guid, Size = 1024, Primer = true };
        BakeHook.TestPaint = mp;
        BakeHook.Show = true;
        yield return Bake("dirty");
        var grey = Read(b, n);
        int near = 0, total = n * n;
        var g = Overlay.Plastic.linear;
        for (var i = 0; i < total; i++)
        {
          // The read-back is linear; compare with the grey in linear terms, loosely (lighting isn't in the bake).
          if (Math.Abs(grey[0][i * 3] - g.r) < 0.12f && Math.Abs(grey[0][i * 3 + 1] - g.g) < 0.12f && Math.Abs(grey[0][i * 3 + 2] - g.b) < 0.12f)
          {
            near++;
          }
        }
        Say($"primer: {near / (float)total:P0} of colour-map texels near plastic grey (plain bake: {Enumerable.Range(0, total).Count(i => Math.Abs(plain[0][i * 3] - g.r) < 0.12f && Math.Abs(plain[0][i * 3 + 1] - g.g) < 0.12f && Math.Abs(plain[0][i * 3 + 2] - g.b) < 0.12f) / (float)total:P0}); metallic mean {MeanR(grey[Overlay.MaskTarget], false):0.00} (plain {MeanR(plain[Overlay.MaskTarget], false):0.00})");
      }
    }

    if (what == "map")
    {
      // Where a disc at UV (0.25, 0.25) lands in the bake: a 32 x 16 map of new green texels (v up) and their middle.
      var mp = new ModelPaint { Scheme = "__selftest", Model = guid, Size = 1024 };
      mp.Layers.Add(new PaintLayer(0, 255, 0, mp.Size));
      for (var y = 0; y < mp.Size; y++)
      {
        for (var x = 0; x < mp.Size; x++)
        {
          var dx = x - mp.Size / 4;
          var dy = y - mp.Size / 4;
          if (dx * dx + dy * dy < 40 * 40)
          {
            mp.Layers[0].Cov[y * mp.Size + x] = 255;
          }
        }
      }
      BakeHook.TestPaint = mp;
      BakeHook.Show = true;
      yield return Bake("dirty");
      var got = Read(b, n);
      var rows = new List<string>();
      double su = 0, sv = 0;
      var cnt = 0;
      var grid = new bool[16, 32];
      for (var y = 0; y < n; y++)
      {
        for (var x = 0; x < n; x++)
        {
          var i = y * n + x;
          if (Green(got[0], i) > 0.25f && Green(plain[0], i) < 0.15f)
          {
            su += (x + 0.5) / n;
            sv += (y + 0.5) / n;
            cnt++;
            grid[y * 16 / n, x * 32 / n] = true;
          }
        }
      }
      for (var r = 15; r >= 0; r--)
      {
        rows.Add(new string(Enumerable.Range(0, 32).Select(c => grid[r, c] ? '#' : '.').ToArray()));
      }
      Say($"map (scale {Patterns.ScaleFor(b)}): {cnt} green texels, middle at uv {(cnt > 0 ? su / cnt : 0):0.000},{(cnt > 0 ? sv / cnt : 0):0.000} (disc at 0.250,0.250)\n" + string.Join("\n", rows));
    }

    if (all || what == "hit")
    {
      // Test 6: a dab where the hit test says lands there in the bake.
      var cam = Game.Cam;
      var m = Game.ModelInstance;
      if (cam != null && m != null)
      {
        var bounds = KingArt.Dow.Pool.ModelInstance.GetBounds(m);
        var sp = cam.WorldToScreenPoint(bounds.center);
        Mesh3D.Build();
        var ray = cam.ScreenPointToRay(new Vector3(sp.x, sp.y, 0));
        var hit = Mesh3D.Raycast(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
          System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z)));
        Say($"test 6, hit test at the model's middle on screen ({sp.x:0},{Screen.height - sp.y:0} from the top left): {(hit is { } hh ? $"{hh.Part.Name} paint uv{Plugin.Cfg.UvChannel.Value} {hh.Uv.X:0.000},{hh.Uv.Y:0.000} bake uv0 {hh.Uv0.X:0.000},{hh.Uv0.Y:0.000} baker {hh.Part.Baker?.AssetGUID}" : "miss")}; {Mesh3D.LastInfo}");
        if (hit is { } h && h.Part.Baker?.AssetGUID == guid)
        {
          var mp = new ModelPaint { Scheme = "__selftest", Model = guid, Size = 1024 };
          mp.Layers.Add(new PaintLayer(0, 255, 0, mp.Size));
          var pu = ((h.Uv.X % 1) + 1) % 1;
          var pv = ((h.Uv.Y % 1) + 1) % 1;
          var u = ((h.Uv0.X % 1) + 1) % 1;
          var v = ((h.Uv0.Y % 1) + 1) % 1;
          int cx = (int)(pu * mp.Size), cy = (int)(pv * mp.Size), r = mp.Size / 25;
          for (var y = cy - r; y <= cy + r; y++)
          {
            for (var x = cx - r; x <= cx + r; x++)
            {
              if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r)
              {
                mp.Layers[0].Cov[((y % mp.Size + mp.Size) % mp.Size) * mp.Size + (x % mp.Size + mp.Size) % mp.Size] = 255;
              }
            }
          }
          BakeHook.TestPaint = mp;
          const int hn = 256;
          BakeHook.Show = false;
          yield return Bake("dirty");
          var before = Read(b, hn);
          BakeHook.Show = true;
          yield return Bake("dirty");
          var after = Read(b, hn);
          if (before.Count > 0 && after.Count > 0 && before[0].Length > 0)
          {
            int px = (int)(u * hn), py = (int)(v * hn), near = 0, total = 0;
            for (var y = 0; y < hn; y++)
            {
              for (var x = 0; x < hn; x++)
              {
                var i = y * hn + x;
                if (Green(after[0], i) > 0.25f && Green(before[0], i) < 0.15f)
                {
                  total++;
                  near += Math.Abs(x - px) <= hn / 25 + 2 && Math.Abs(y - py) <= hn / 25 + 2 ? 1 : 0;
                }
              }
            }
            var disc = MathF.PI * (hn / 25f) * (hn / 25f);
            Say($"test 6: {total} texels turned green ({total / disc:0.00} of the dab's area), {near} of them at the hit's UV -> {(total > 0 && near >= total * 0.8f ? "THE DAB LANDS AT THE HIT" : total == 0 ? "no paint seen" : "paint elsewhere too (tiling or a different UV channel)")}");
          }
        }
      }
      else
      {
        Say("test 6: no camera or model");
      }
    }
  }
}
