using System.Diagnostics;
using System.Globalization;
using Assets.Code.ArmyPainter.Serialization;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// Route a1 of the study: each colour's mask is registered as a TexturePattern in the army's resource library, and a
/// pattern layer built by the game's own code (ArmyPainterSerializedPatternData.GetBrushLayer) is added to the bake
/// stack for the duration of ArmyPainterModelBaker.RenderCallback, then taken out again, so the scheme's own modifier
/// list never changes. Only the Painter's bakers (ArmyPainterSceneManager._bakers) get paint.
/// </summary>
[HarmonyPatch]
internal static class BakeHook
{
  /// <summary>Paint shows (the dev bridge's "show off" turns it off for before/after pictures).</summary>
  internal static bool Show = true;

  /// <summary>How the layer is made from the stack's first brush layer (phase 0: set from the dev bridge).</summary>
  internal static readonly Dictionary<string, string> Recipe = new();

  /// <summary>The recipe phase 0 settled on (see the changelog): the game's pattern layer, base colour transparent.</summary>
  internal static void DefaultRecipe()
  {
    Recipe.Clear();
    Recipe["base"] = "pattern";
    Recipe["color0"] = "clear";
    Recipe["regions"] = "union";
    Recipe["submesh"] = "each";
  }

  static BakeHook() => DefaultRecipe();

  /// <summary>The mask channel for this session (the dev bridge and the self test set it; else the config's).</summary>
  internal static string? ChannelOverride;
  internal static string Channel => ChannelOverride ?? Plugin.Cfg.Channel.Value;

  internal static int Calls, PainterBakes, BakeCalls, Injected;
  internal static double LastMs, MaxMs;
  internal static string LastInject = "";
  static float _askedAt = -1;
  static int _askedFrame;
  internal static string LastRebake = "";
  static bool _dumped;
  static bool _callbackSeen;
  static string _lastError = "";
  static long _start;

  /// <summary>The self test's paint, used instead of the stored paint while it runs.</summary>
  internal static ModelPaint? TestPaint;

  /// <summary>The layers this mod put into a stack (by object), so they are taken out again whatever the hook order.</summary>
  static readonly HashSet<IntPtr> Ours = new();

  internal static void RebakeAsked(string way)
  {
    _askedAt = Time.realtimeSinceStartup;
    _askedFrame = Time.frameCount;
    LastRebake = way + " asked, no bake yet";
  }

  /// <summary>The bake draws its stack here: the paint goes in now and comes out after.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void Before(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    Calls++;
    _callbackSeen = true;
    _start = Stopwatch.GetTimestamp();
    _battle = null;
    Guarded(() =>
    {
      if (Game.PainterBaker(__instance) == null && Helmet.Is(__instance) && Game.PainterOpen)
      {
        // Rem-Forge Mark VII's helmet, baked again after the Painter's preview changed.
        Helmet.Baked(__instance);
        AddHelmet(__instance);
        return;
      }
      if (Game.PainterBaker(__instance) == null && Pieces.Is(__instance) && Game.PainterOpen)
      {
        // An Armoury piece, baked after the Painter's bake (or alone after a stroke on it).
        Pieces.Baked(__instance);
        AddOwn(__instance, Pieces.Key(__instance), "Armoury piece");
        return;
      }
      if (Game.PainterBaker(__instance) == null)
      {
        // Not the Painter's: a battle bake may carry the player's paint (BattlePaint).
        _battle = BattlePaint.Take(__instance);
        if (_battle is { } b && (b.Lod != null || b.Paint != null) && LiftedOf(__instance._stack) is { } lifted)
        {
          lifted.Draw = cmd =>
          {
            if ((b.Lod != null && Overlay.Draw(cmd, b.Lod)) || (b.Paint != null && Overlay.Draw(cmd, b.Paint)))
            {
              BattlePaint.Drawn++;
            }
          };
        }
        return;
      }
      Add(__instance, true);
    });
  }

  /// <summary>The battle bake in progress: the marker taken out of its stack and the paint to draw (BattlePaint).</summary>
  static (IModelTextureModifier<ArmyPainterModelBaker> Marker, ModelPaint? Paint, LodPaint? Lod)? _battle;

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void After(ArmyPainterModelBaker __instance, UnityEngine.Rendering.CommandBuffer cmd)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    if (_battle is { } battle)
    {
      _battle = null;
      var drew = LiftedOf(__instance._stack)?.Drew == true;
      Overlay.Drawing = drew ? Overlay.Part.AfterDecals : Overlay.Part.All;
      Guarded(() =>
      {
        if (((battle.Lod != null && Overlay.Draw(cmd, battle.Lod)) || (battle.Paint != null && Overlay.Draw(cmd, battle.Paint))) && !drew)
        {
          BattlePaint.Drawn++;
        }
      });
      Overlay.Drawing = Overlay.Part.All;
      Guarded(() => PutBack(__instance._stack));
      // Back in, so a later bake of this baker (the game re-bakes after unloading) finds it again.
      Guarded(() => __instance._stack?.Add(battle.Marker));
      return;
    }
    Guarded(() =>
    {
      var drewInStack = LiftedOf(__instance._stack)?.Drew == true;
      PutBack(__instance._stack);
      var removed = Remove(__instance._stack) > 0;
      Overlay.Drawing = drewInStack ? Overlay.Part.AfterDecals : Overlay.Part.All;
      var drawn = _overlay != null && Overlay.Draw(cmd, _overlay.Value.Paint);
      Overlay.Drawing = Overlay.Part.All;
      _overlay = null;
      if (removed || drawn)
      {
        LastMs = (Stopwatch.GetTimestamp() - _start) * 1000.0 / Stopwatch.Frequency;
        MaxMs = Math.Max(MaxMs, LastMs);
        FrameLog.Add("baker drawn", LastMs);
      }
    });
  }

  /// <summary>Route a3: the paint the RenderCallback postfix draws over the colour target (set by the prefix).</summary>
  static (ArmyPainterModelBaker Baker, ModelPaint Paint)? _overlay;

  /// <summary>layer: route a1, pattern layers in the stack (the pattern isn't sampled with UV0: misplaced, see the
  /// changelog). overlay: route a3, the masks drawn over the bake's colour target in UV0 space (default).</summary>
  internal static string Route = "overlay";

  /// <summary>Fallback while RenderCallback hasn't been seen (it may be called later, or never reach the hook): the paint
  /// goes in when the bake starts; RenderCallback or the next bake takes it out again.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Bake), new[] { typeof(ModelRenderTexture), typeof(RenderTextureContext) })]
  static void BakeBefore(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    BakeCalls++;
    Guarded(() => LiftForBake(__instance));
    if (!_callbackSeen)
    {
      Guarded(() => Add(__instance, false));
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Bake), new[] { typeof(ModelRenderTexture) })]
  static void BakeBefore1(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    BakeCalls++;
    Guarded(() => LiftForBake(__instance));
    if (!_callbackSeen)
    {
      Guarded(() => Add(__instance, false));
    }
  }

  static void Guarded(Action a)
  {
    try
    {
      a();
    }
    catch (Exception e)
    {
      var msg = e.GetType().Name + ": " + e.Message;
      if (msg != _lastError)
      {
        _lastError = msg;
        Plugin.Logger.LogError("Freehand: bake hook: " + e);
      }
    }
  }

  static void Add(ArmyPainterModelBaker baker, bool callback)
  {
    var stack = baker._stack;
    var scope = Game.PainterBaker(baker);
    if (stack == null || scope == null)
    {
      return;
    }
    if (callback)
    {
      PainterBakes++;
      if (_askedAt >= 0)
      {
        LastRebake = $"bake ran {Time.frameCount - _askedFrame} frames / {(Time.realtimeSinceStartup - _askedAt) * 1000:0} ms after the ask";
        _askedAt = -1;
      }
    }
    // Never twice: whatever is still in from an earlier hook comes out first.
    Remove(stack);
    if (!_dumped)
    {
      _dumped = true;
      Plugin.Logger.LogInfo($"Freehand: first Painter bake ({(callback ? "RenderCallback" : "Bake")}), stack:\n" + Dump(baker));
    }
    if (Show && Game.PainterOpen)
    {
      Inject(scope, stack);
      if (_overlay is { } o && LiftedOf(stack) is { } lifted)
      {
        lifted.Draw = cmd => Overlay.Draw(cmd, o.Paint);
      }
    }
  }

  /// <summary>The helmet's paint, drawn in the RenderCallback postfix (or at the decal marker) like a Painter part's.</summary>
  static void AddHelmet(ArmyPainterModelBaker baker) => AddOwn(baker, Helmet.Key(baker), "Mark VII helmet");

  /// <summary>Another mod's baker with paint of its own (Rem-Forge's helmet, an Armoury piece): its paint drawn in the
  /// RenderCallback postfix (or at the decal marker).</summary>
  static void AddOwn(ArmyPainterModelBaker baker, string key, string what)
  {
    var stack = baker._stack;
    if (stack == null || !Show || Route != "overlay")
    {
      return;
    }
    Remove(stack);
    var mp = key == "" ? null : TestPaint ?? Store.Get(Game.SchemeId, key, false);
    if (mp == null || mp.Empty || (TestPaint != null && TestPaint.Model != key))
    {
      return;
    }
    _overlay = (baker, mp);
    Injected++;
    LastInject = $"{what} {baker._modelData?.name}: overlay of {mp.Layers.Count} colours";
    if (LiftedOf(stack) is { } lifted)
    {
      lifted.Draw = cmd => Overlay.Draw(cmd, mp);
    }
  }

  // --- Decals over the paint ---

  /// <summary>A layer at the stack's end that draws the paint instead of itself (LayerRender), so the decals moved behind
  /// it land on the paint (Andreas, Dec 10: "in IRL painting the decal would come on top after you are done with all
  /// the painting"). Effects stay under the paint as before. Should the game skip it, the paint is drawn after the stack
  /// as before (decals under it).</summary>
  sealed class Lifted
  {
    public readonly List<(int Index, IModelTextureModifier<ArmyPainterModelBaker> Entry)> Moved = new();
    public ArmyPainterBrushLayer Marker = null!;
    public Action<UnityEngine.Rendering.CommandBuffer>? Draw;
    public bool Drew;
  }

  // Stacks with their decals moved behind a marker, by stack (a bake's RenderCallback may come after other bakes).
  static readonly Dictionary<IntPtr, Lifted> LiftedStacks = new();
  internal static int DecalsMoved, DrawnInStack, LayerRenders, InCallback;
  internal static string LastStack = "";

  /// <summary>The marker's colour 0: brush layers are structs, so Render sees a copy of the marker, not the marker (Dec 10:
  /// matched by pointer, the twin drew as a second base coat over the effects).</summary>
  static readonly Color Tag = new(0.0123f, 0.0456f, 0.0789f, 0.0004f);

  static Lifted? LiftedOf(Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>? stack) =>
    stack != null && LiftedStacks.TryGetValue(stack.Pointer, out var l) ? l : null;

  internal static bool IsDecal(IModelTextureModifier<ArmyPainterModelBaker> e) =>
    Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(e.Pointer) == Il2CppInterop.Runtime.Il2CppClassPointerStore<ArmyPainterBrushDecal>.NativeClassPtr;

  /// <summary>Bake prefix: a bake that will carry paint (the Painter's with paint for its model, a battle bake with the
  /// paint's marker) gets its decals moved behind the marker. The bake prepares what it draws before RenderCallback
  /// (Dec 10: a marker added in RenderCallback was never drawn).</summary>
  static void LiftForBake(ArmyPainterModelBaker baker)
  {
    var stack = baker._stack;
    if (stack == null)
    {
      return;
    }
    PutBack(stack);
    if (Game.PainterBaker(baker) is { } painter)
    {
      DecalMask.Record(painter, stack);
    }
    if (!Plugin.Cfg.DecalsOnTop.Value)
    {
      return;
    }
    if (Game.PainterBaker(baker) is { } scope)
    {
      var mp = TestPaint ?? Store.Get(Game.SchemeId, scope.AssetGUID ?? "", false);
      if (!Show || !Game.PainterOpen || Route != "overlay" || mp == null || mp.Empty)
      {
        return;
      }
    }
    else if ((Helmet.Is(baker) || Pieces.Is(baker)) && Game.PainterOpen)
    {
      var key = Helmet.Is(baker) ? Helmet.Key(baker) : Pieces.Key(baker);
      var mp = key == "" ? null : Store.Get(Game.SchemeId, key, false);
      if (!Show || Route != "overlay" || mp == null || mp.Empty)
      {
        return;
      }
    }
    else
    {
      var marked = false;
      for (var i = 0; i < stack.Count && !marked; i++)
      {
        marked = BattlePaint.IsMarker(stack[i], out _);
      }
      if (!marked || !Plugin.Cfg.BattlePaint.Value)
      {
        return;
      }
    }
    Lift(stack);
  }

  static void Lift(Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>> stack)
  {
    var lifted = new Lifted();
    for (var i = 0; i < stack.Count; i++)
    {
      if (stack[i] != null && IsDecal(stack[i]))
      {
        lifted.Moved.Add((i, stack[i]));
      }
    }
    if (lifted.Moved.Count == 0)
    {
      return;
    }
    // A twin of the stack's first base layer (a layer made from scratch is skipped): every field the bake reads is set;
    // LayerRender draws the paint instead of it.
    ArmyPainterBrushLayer? template = null;
    for (var i = 0; i < stack.Count && template == null; i++)
    {
      var l = stack[i]?.TryCast<ArmyPainterBrushLayer>();
      if (l?._regions is { Count: > 0 })
      {
        template = l;
      }
    }
    if (template == null)
    {
      return;
    }
    lifted.Marker = Copy(template);
    lifted.Marker.color0 = Tag;
    for (var k = lifted.Moved.Count - 1; k >= 0; k--)
    {
      stack.RemoveAt(lifted.Moved[k].Index);
    }
    stack.Add(new IModelTextureModifier<ArmyPainterModelBaker>(lifted.Marker.Pointer));
    foreach (var (_, e) in lifted.Moved)
    {
      stack.Add(e);
    }
    LiftedStacks[stack.Pointer] = lifted;
    DecalsMoved += lifted.Moved.Count;
    var kinds = new List<string>();
    for (var i = 0; i < stack.Count; i++)
    {
      var e = stack[i];
      kinds.Add(e == null ? "null" : e.Pointer == lifted.Marker.Pointer ? "MARKER" : IsDecal(e) ? "decal" : e.TryCast<ArmyPainterBrushLayer>() != null ? "brush" : "other");
    }
    LastStack = string.Join(" ", kinds);
  }

  /// <summary>The stack as it was: the marker out, the decals back where they were.</summary>
  static void PutBack(Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>? stack)
  {
    if (stack == null || !LiftedStacks.Remove(stack.Pointer, out var lifted))
    {
      return;
    }
    var ours = new HashSet<IntPtr>(lifted.Moved.Select(m => m.Entry.Pointer)) { lifted.Marker.Pointer };
    for (var i = stack.Count - 1; i >= 0; i--)
    {
      if (stack[i] != null && ours.Contains(stack[i].Pointer))
      {
        stack.RemoveAt(i);
      }
    }
    foreach (var (index, e) in lifted.Moved)
    {
      stack.Insert(Math.Min(index, stack.Count), e);
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterBrushLayer), nameof(ArmyPainterBrushLayer.Render))]
  static bool LayerRender(ArmyPainterBrushLayer __instance, UnityEngine.Rendering.CommandBuffer cmd, ArmyPainterModelBaker context)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    LayerRenders++;
    if (LiftedStacks.Count == 0 || __instance.color0 != Tag)
    {
      return true;
    }
    InCallback++;
    if (LiftedOf(context?._stack) is { Draw: { } draw } lifted)
    {
      Overlay.Drawing = Overlay.Part.ColourInStack;
      Guarded(() =>
      {
        draw(cmd);
        lifted.Drew = true;
        DrawnInStack++;
      });
      Overlay.Drawing = Overlay.Part.All;
    }
    // The marker itself never draws.
    return false;
  }

  /// <summary>A decal just set up its draw: what it bound (the game's own copy of its picture, for Game decal stamps).</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterBrushDecal), nameof(ArmyPainterBrushDecal.Render))]
  static void DecalRendered(ArmyPainterBrushDecal __instance)
  {
    // Dev only (the probe for a bigger copy than the Painter's sprite found none, Dec 22): nothing per draw otherwise.
    if (!Plugin.Cfg.DevBridge.Value)
    {
      return;
    }
    try
    {
      GameDecals.Rendered(__instance);
    }
    catch
    {
      // Only a record for the stencil tool: never in the bake's way.
    }
  }

  static int Remove(Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>? stack)
  {
    if (stack == null || Ours.Count == 0)
    {
      return 0;
    }
    var n = 0;
    for (var i = stack.Count - 1; i >= 0; i--)
    {
      var e = stack[i];
      if (e != null && Ours.Contains(e.Pointer))
      {
        stack.RemoveAt(i);
        n++;
      }
    }
    if (n > 0)
    {
      Ours.Clear();
    }
    return n;
  }

  /// <summary>Adds this model's paint at the end of the stack (over the scheme, its decals and effects).</summary>
  static void Inject(ArmyPainterModelBakerScope baker, Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>> stack)
  {
    var guid = baker.AssetGUID ?? "";
    var mp = TestPaint ?? Store.Get(Game.SchemeId, guid, false);
    if (mp == null || mp.Empty || (TestPaint != null && TestPaint.Model != guid))
    {
      return;
    }
    if (mp.ModelName == "")
    {
      mp.ModelName = baker._modelData?.name ?? "";
      mp.VertexCount = baker.Mesh?.vertexCount ?? 0;
    }
    if (Route == "overlay")
    {
      // Drawn in the RenderCallback postfix, on top of everything the stack drew.
      _overlay = (baker, mp);
      Injected++;
      LastInject = $"{mp.ModelName}: overlay of {mp.Layers.Count} colours over a stack of {stack.Count}";
      return;
    }
    var layers = Build(baker, stack, mp, out var info);
    foreach (var l in layers)
    {
      stack.Add(l);
      Ours.Add(l.Pointer);
    }
    Injected++;
    LastInject = $"{mp.ModelName}: {layers.Count} layers ({mp.Layers.Count} colours) on a stack of {stack.Count - layers.Count}; {info}";
  }

  // --- Layers ---

  internal static ArmyPainterBrushLayer? Template(Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>> stack)
  {
    var want = Recipe.TryGetValue("template", out var t) && int.TryParse(t, out var ti) ? ti : -1;
    for (var i = 0; i < stack.Count; i++)
    {
      var l = stack[i]?.TryCast<ArmyPainterBrushLayer>();
      if (l != null && (want < 0 || i == want))
      {
        return l;
      }
    }
    return null;
  }

  static List<IModelTextureModifier<ArmyPainterModelBaker>> Build(ArmyPainterModelBakerScope baker,
    Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>> stack, ModelPaint mp, out string info)
  {
    var result = new List<IModelTextureModifier<ArmyPainterModelBaker>>();
    var template = Template(stack);
    if (template == null)
    {
      info = "no brush layer in the stack to copy";
      return result;
    }
    // Every region the scheme paints, by submesh: the paint covers the whole model.
    var bySub = new SortedDictionary<int, List<Vector2Int>>();
    for (var i = 0; i < stack.Count; i++)
    {
      var l = stack[i]?.TryCast<ArmyPainterBrushLayer>();
      if (l == null)
      {
        continue;
      }
      if (!bySub.TryGetValue(l.submesh, out var list))
      {
        bySub[l.submesh] = list = new List<Vector2Int>();
      }
      var regs = l._regions;
      for (var k = 0; regs != null && k < regs.Count; k++)
      {
        var r = regs[k];
        if (!list.Any(x => x.x == r.x && x.y == r.y))
        {
          list.Add(r);
        }
      }
    }
    var subs = Recipe.GetValueOrDefault("submesh", "each") switch
    {
      "each" => bySub.Keys.ToList(),
      "keep" => new List<int> { template.submesh },
      var s => new List<int> { int.Parse(s) },
    };
    var lib = baker.Library;
    var channel = Channel;
    for (var li = 0; li < mp.Layers.Count; li++)
    {
      var paint = mp.Layers[li];
      if (paint.Dirty || paint.Tex == null || paint.Tex.WasCollected || paint.TexFormat != channel)
      {
        Upload(paint, mp.Size, channel);
      }
      var name = $"dow4fh_{(mp.Model.Length > 12 ? mp.Model[..12] : mp.Model)}_{li}";
      Patterns.Ensure(lib, name, paint.Tex!, Patterns.ScaleFor(baker));
      foreach (var sub in subs)
      {
        var layer = Make(template, name, paint);
        layer.submesh = sub;
        var regionsWay = Recipe.GetValueOrDefault("regions", "union");
        if (regionsWay == "union")
        {
          var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
          foreach (var r in bySub.GetValueOrDefault(sub) ?? new List<Vector2Int>())
          {
            list.Add(r);
          }
          layer._regions = list;
        }
        else if (regionsWay == "none")
        {
          layer._regions = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        }
        result.Add(new IModelTextureModifier<ArmyPainterModelBaker>(layer.Pointer));
      }
    }
    info = $"submeshes [{string.Join(",", subs)}] regions {string.Join(" ", bySub.Select(kv => kv.Key + ":" + kv.Value.Count))}";
    return result;
  }

  /// <summary>One paint layer from the template, by the recipe.</summary>
  internal static ArmyPainterBrushLayer Make(ArmyPainterBrushLayer template, string pattern, PaintLayer paint)
  {
    var colour = new Color(paint.R / 255f, paint.G / 255f, paint.B / 255f, 1f);
    ArmyPainterBrushLayer layer;
    if (Recipe.GetValueOrDefault("base", "pattern") == "pattern")
    {
      var pd = new ArmyPainterSerializedPatternData
      {
        Color = colour,
        Pattern = pattern,
        Strength = F(Recipe.GetValueOrDefault("strength", "1")),
        Metallic = F(Recipe.GetValueOrDefault("pmetallic", "0")),
        Smoothness = F(Recipe.GetValueOrDefault("psmoothness", "0.3")),
        Emission = 0,
      };
      layer = pd.GetBrushLayer(template);
    }
    else
    {
      layer = Copy(template);
      layer.pattern = pattern;
      layer.color1 = colour;
    }
    foreach (var (k, v) in Recipe)
    {
      Apply(layer, k, v, colour);
    }
    return layer;
  }

  static ArmyPainterBrushLayer Copy(ArmyPainterBrushLayer t)
  {
    return new ArmyPainterBrushLayer
    {
      materialTypeMask = t.materialTypeMask,
      bodyPartMask = t.bodyPartMask,
      effectMask = t.effectMask,
      color = t.color,
      smoothness = t.smoothness,
      metallic = t.metallic,
      emission = t.emission,
      pattern = t.pattern,
      color0 = t.color0,
      color1 = t.color1,
      _regions = t._regions,
      gradient = t.gradient,
      source = t.source,
      tint = t.tint,
      ignore = t.ignore,
      submesh = t.submesh,
    };
  }

  static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

  static Color C(string v, Color paint)
  {
    switch (v)
    {
      case "paint": return paint;
      case "paint0": return new Color(paint.r, paint.g, paint.b, 0);
      case "clear": return new Color(0, 0, 0, 0);
      case "white": return Color.white;
    }
    var p = v.Split(',').Select(F).ToArray();
    return new Color(p[0], p[1], p[2], p.Length > 3 ? p[3] : 1);
  }

  static void Apply(ArmyPainterBrushLayer l, string k, string v, Color paint)
  {
    if (v == "keep")
    {
      return;
    }
    switch (k)
    {
      case "color": l.color = C(v, paint); break;
      case "color0": l.color0 = C(v, paint); break;
      case "color1": l.color1 = C(v, paint); break;
      case "tint": l.tint = C(v, paint); break;
      case "smoothness": l.smoothness = F(v); break;
      case "metallic": l.metallic = F(v); break;
      case "emission": l.emission = F(v); break;
      case "bodyPartMask": l.bodyPartMask = (MaskFlag32)(v == "all" ? -1 : int.Parse(v)); break;
      case "materialTypeMask": l.materialTypeMask = (MaskFlag32)(v == "all" ? -1 : int.Parse(v)); break;
      case "ignore": l.ignore = (BrushRenderTarget)int.Parse(v); break;
      case "effect":
      {
        var p = v.Split(',').Select(F).ToArray();
        var e = l.effectMask;
        e.channels = (UnityEngine.Rendering.ColorWriteMask)(int)p[0];
        if (p.Length > 1)
        {
          e.threshold = p[1];
        }
        if (p.Length > 2)
        {
          e.contrast = p[2];
        }
        l.effectMask = e;
        break;
      }
      case "source":
      {
        var p = v.Split(',').Select(F).ToArray();
        var s = l.source;
        s.opacity = p[0];
        if (p.Length > 1)
        {
          s.smoothness = p[1];
        }
        if (p.Length > 2)
        {
          s.metallic = p[2];
        }
        l.source = s;
        break;
      }
      case "galpha":
      {
        var g = l.gradient;
        g.alpha = F(v);
        l.gradient = g;
        break;
      }
      case "gstrength":
      {
        var g = l.gradient;
        g.strength = F(v);
        l.gradient = g;
        break;
      }
      case "gpattern":
      {
        var g = l.gradient;
        // "mask": the paint's own mask as the gradient's pattern.
        g.pattern = v == "none" ? "" : v == "mask" ? l.pattern : v;
        l.gradient = g;
        break;
      }
    }
  }

  // --- Upload ---

  static byte[] _buf = Array.Empty<byte>();

  /// <summary>The mask into its texture: RGBA32 with coverage in every channel (or one channel only, for the channel
  /// test), or a one-channel texture. No mipmaps: the bake reads it 1:1.</summary>
  internal static unsafe void Upload(PaintLayer l, int size, string channel)
  {
    var fmt = channel switch { "R8" => TextureFormat.R8, "A8" => TextureFormat.Alpha8, _ => TextureFormat.RGBA32 };
    if (l.Tex == null || l.Tex.WasCollected || l.TexFormat != channel || l.Tex.width != size)
    {
      l.Dispose();
      l.Tex = new Texture2D(size, size, fmt, false, true) { name = "DoW4Freehand_" + l.Hex, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
      l.Tex.ignoreMipmapLimit = true;
      Keep.Asset(l.Tex);
      l.TexFormat = channel;
    }
    var px = size * size;
    var cov = l.Cov;
    int len;
    if (fmt == TextureFormat.RGBA32)
    {
      len = px * 4;
      if (_buf.Length < len)
      {
        _buf = new byte[len];
      }
      var only = channel switch { "R" => 0, "G" => 1, "B" => 2, "A" => 3, _ => -1 };
      fixed (byte* dst = _buf)
      {
        if (channel == "WA")
        {
          // The overlay's texture: white, coverage in alpha.
          for (var i = 0; i < px; i++)
          {
            var o = dst + i * 4;
            o[0] = 255;
            o[1] = 255;
            o[2] = 255;
            o[3] = cov[i];
          }
        }
        else if (only < 0)
        {
          for (var i = 0; i < px; i++)
          {
            var c = cov[i];
            var o = dst + i * 4;
            o[0] = c;
            o[1] = c;
            o[2] = c;
            o[3] = c;
          }
        }
        else
        {
          new Span<byte>(dst, len).Clear();
          for (var i = 0; i < px; i++)
          {
            dst[i * 4 + only] = cov[i];
          }
        }
        l.Tex.LoadRawTextureData((IntPtr)dst, len);
      }
    }
    else
    {
      len = px;
      fixed (byte* src = cov)
      {
        l.Tex.LoadRawTextureData((IntPtr)src, len);
      }
    }
    l.Tex.Apply(false, false);
    l.Dirty = false;
  }

  // --- Phase 0: what the stack holds ---

  internal static string Dump(ArmyPainterModelBaker baker)
  {
    var lines = new List<string>();
    var stack = baker._stack;
    if (stack == null)
    {
      return "no stack";
    }
    for (var i = 0; i < stack.Count; i++)
    {
      var e = stack[i];
      if (e == null)
      {
        lines.Add($"[{i}] null");
        continue;
      }
      var type = new Il2CppSystem.Object(e.Pointer).GetType().Name;
      var l = e.TryCast<ArmyPainterBrushLayer>();
      if (l != null)
      {
        lines.Add($"[{i}] {Describe(l)}");
        continue;
      }
      var fx = e.TryCast<ArmyPainterBrushLayerEffect>();
      if (fx != null)
      {
        lines.Add($"[{i}] Effect opacity {fx.opacity:0.##} amount {fx.amount:0.##} contrast {fx.contrast:0.##} variant {fx.variant} color {Col(fx.color)} body 0x{(int)fx.bodyPartMask:X} mat 0x{(int)fx.materialTypeMask:X} sub {fx.submesh}");
        continue;
      }
      lines.Add($"[{i}] {type}");
    }
    return string.Join("\n", lines);
  }

  internal static string Describe(ArmyPainterBrushLayer l)
  {
    var regs = l._regions;
    var rs = new List<string>();
    for (var k = 0; regs != null && k < regs.Count && k < 12; k++)
    {
      rs.Add($"{regs[k].x}:{regs[k].y}");
    }
    var e = l.effectMask;
    var s = l.source;
    var g = l.gradient;
    return $"Brush pattern '{l.pattern}' color {Col(l.color)} c0 {Col(l.color0)} c1 {Col(l.color1)} tint {Col(l.tint)} sm {l.smoothness:0.##} met {l.metallic:0.##} em {l.emission:0.##} "
      + $"body 0x{(int)l.bodyPartMask:X} mat 0x{(int)l.materialTypeMask:X} regions {regs?.Count ?? 0} [{string.Join(" ", rs)}] "
      + $"effect ch {(int)e.channels} th {e.threshold:0.##} co {e.contrast:0.##} source op {s.opacity:0.##} sm {s.smoothness:0.##} met {s.metallic:0.##} em {s.emission:0.##} hsb {s.hue:0.##}/{s.saturation:0.##}/{s.brightness:0.##} "
      + $"gradient '{g?.pattern}' str {g?.strength:0.##} alpha {g?.alpha:0.##} shape {g?.shape:0.##} ignore {(int)l.ignore} submesh {l.submesh}";
  }

  static string Col(Color c) => $"({c.r:0.##},{c.g:0.##},{c.b:0.##},{c.a:0.##})";

  /// <summary>Phase 0: the template layer next to what GetBrushLayer makes of it, and the finished paint layer.</summary>
  internal static string ProbePattern()
  {
    var baker = Game.Bakers().FirstOrDefault();
    var stack = baker?._stack;
    if (baker == null || stack == null)
    {
      return "no baker";
    }
    var t = Template(stack);
    if (t == null)
    {
      return "no brush layer in the stack";
    }
    var pd = new ArmyPainterSerializedPatternData { Color = new Color(1, 0, 0, 1), Pattern = "probe", Strength = 0.5f, Metallic = 0.25f, Smoothness = 0.75f, Emission = 0 };
    var made = pd.GetBrushLayer(t);
    var final = Make(t, "probe", new PaintLayer(255, 0, 0, 1));
    return "template:    " + Describe(t) + "\npattern(red, strength .5, met .25, smooth .75):\n             " + Describe(made) + "\npaint layer: " + Describe(final);
  }

  internal static string Bakers()
  {
    var lines = new List<string>();
    foreach (var b in Game.Bakers())
    {
      var md = b._modelData;
      var desc = b._descriptors;
      var sizes = new List<string>();
      for (var i = 0; desc != null && i < desc.Length; i++)
      {
        var d = desc[i];
        sizes.Add($"{d.name} {d.width}x{d.height} {d.format}{(d.useMipMap ? " mips" : "")}");
      }
      var mesh = b.Mesh;
      var tex = b.RenderTexture?._textures;
      var texs = new List<string>();
      for (var i = 0; tex != null && i < tex.Length; i++)
      {
        texs.Add(tex[i] == null ? "null" : $"{tex[i].name} {tex[i].width}x{tex[i].height} {tex[i].graphicsFormat} mips {tex[i].mipmapCount}");
      }
      string uvs = "";
      if (mesh != null)
      {
        uvs = mesh.isReadable ? $"readable, {mesh.vertexCount} verts, uv0 {mesh.uv?.Length ?? 0} uv1 {mesh.uv2?.Length ?? 0}" : $"not readable, {mesh.vertexCount} verts";
      }
      lines.Add($"{md?.name} guid {b.AssetGUID} library {b.Library?.name} compression {md?.TextureCompression} mipmaps {md?.TextureMipMaps} culling {md?._culling} mesh {mesh?.name} ({uvs}) submeshes {mesh?.subMeshCount}");
      lines.Add("  targets: " + string.Join("; ", sizes));
      lines.Add("  output: " + string.Join("; ", texs));
      lines.Add($"  stack {b._stack?.Count}");
    }
    return lines.Count == 0 ? "no bakers" : string.Join("\n", lines);
  }
}

/// <summary>The masks as patterns in an army's library (the painter mod's PatternLibrary does the same for its
/// patterns; both copy the list, so either order keeps the other's entries).</summary>
internal static class Patterns
{
  /// <summary>The mask's tiling so it covers UV 0..1 once: the bake tiles patterns by its own aspect (4096x2048 -> u
  /// twice), so x is scaled by height / width (phase 0, test 2 and the map test). The recipe's "scalex" / "scaley"
  /// override it.</summary>
  internal static Vector2 ScaleFor(ArmyPainterModelBaker baker)
  {
    float sx = 1, sy = 1;
    var d = baker._descriptors;
    if (d != null && d.Length > 0 && d[0].width > 0)
    {
      sx = (float)d[0].height / d[0].width;
    }
    if (BakeHook.Recipe.TryGetValue("scalex", out var x))
    {
      sx = float.Parse(x, CultureInfo.InvariantCulture);
    }
    if (BakeHook.Recipe.TryGetValue("scaley", out var y))
    {
      sy = float.Parse(y, CultureInfo.InvariantCulture);
    }
    return new Vector2(sx, sy);
  }

  internal static void Ensure(ArmyPainterResourceLibrary lib, string name, Texture2D tex, Vector2 scale)
  {
    var lookup = lib._textureLookupTable;
    var arr = lib._textures;
    if (lookup == null || arr == null)
    {
      return;
    }
    if (lookup.TryGetValue(name, out var idx) && idx < arr.Length)
    {
      var p = arr[idx];
      if (p.texture == null || p.texture.Pointer != tex.Pointer || p.scale.x != scale.x || p.scale.y != scale.y)
      {
        p.texture = tex;
        p.scale = scale;
        arr[idx] = p;
      }
      return;
    }
    var list = new Il2CppReferenceArray<ArmyPainterResourceLibrary.TexturePattern>(arr.Length + 1);
    for (var i = 0; i < arr.Length; i++)
    {
      list[i] = arr[i];
    }
    list[arr.Length] = new ArmyPainterResourceLibrary.TexturePattern { name = name, texture = tex, scale = scale, offset = Vector2.zero };
    lookup[name] = arr.Length;
    lib._textures = list;
  }
}
