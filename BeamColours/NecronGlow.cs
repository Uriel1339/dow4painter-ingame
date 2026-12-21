using Assets.Code.Gameplay.Structures;
using HarmonyLib;
using KingArt.BattleLib.Config;
using KingArt.Dow.Pool;
using KingArt.Entities.Components;
using KingArt.VFX;
using KingArt.VFX.Pooling;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4.BeamColours;

/// <summary>
/// Necron glow in the army's Necron beam colour (Andreas, Dec 20, top priority: "Necron glow effects on buildings to
/// toggle on/off to match the chosen beam colors of Crons; e.g. so the materialization effects are purple instead of
/// green for a specific scheme. but also the monolith stone, the pylons, etc."). Research:
/// dow4-mods/Beams/research/necron-glow.md. Units' own glow already follows the scheme's GlowBody style (the Painter bake);
/// this covers what no scheme reaches:
/// - buildings: green point lights, green glow colours on their materials (emission and highlight tints, the solar
///   syphon's crystal tints, build-up and phase colours) and their green emission maps (a grey copy, tinted);
/// - units: green lights (Monolith);
/// - effects a Necron unit or building spawns for itself (scarabs, portals, lightning, idle and damage effects), through
///   its effect controller, which knows its battle slot;
/// - phase and teleport materials (MaterialOverrideController), as recoloured copies.
/// Colour: the army's beam colour (its scheme's Beam colour row, else colours.json Necrons.Beam). No colour: stock green.
/// Switch: colours.json "necronGlow" and the host's NecronGlow setting. Multiplayer: stock.
/// </summary>
internal static class NecronGlow
{
  const float MinSat = 0.3f;
  const int MaxGrey = 2048;

  /// <summary>Material shaders whose green is glow (buildings, build-up, phase, scarabs).</summary>
  static readonly string[] Shaders =
  {
    "DoW/GPBuilding", "DoW/LargeNecronStructures_MultiLayered", "Shader Graphs/GPBuilding_NEC_Phase",
    "Shader Graphs/Nec_Scarab_BuildUp", "Shader Graphs/nec_scarab_shader",
  };

  /// <summary>Colours the game sets from the scheme (army colours): never touched.</summary>
  static readonly HashSet<string> ArmyColours = new() { "_Color_Primary", "_Color_Secondary" };

  sealed class Owner
  {
    internal Transform Root = null!;
    internal int Slot;
    internal bool Structure;
    internal string Name = "";
    internal string Applied = "";
    internal readonly HashSet<IntPtr> Seen = new();
    internal readonly HashSet<IntPtr> Tops = new();
    internal readonly HashSet<IntPtr> SeenFx = new();
    internal readonly List<Part> Parts = new();
    internal float NextScan;
    internal int Scans;
  }

  static readonly Dictionary<IntPtr, Owner> Owners = new();
  static readonly Dictionary<IntPtr, Texture2D?> Greys = new();
  static readonly List<Object> Made = new();
  static readonly HashSet<string> Told = new();
  static float _nextTick;
  static IntPtr _battle;

  /// <summary>Glow recolouring allowed now: switched on and not a multiplayer battle.</summary>
  internal static bool On => Colours.File.NecronGlow && Host.NecronGlow() && !Battle.Blocked;

  internal static int OwnerCount => Owners.Count;

  /// <summary>The glow colour of a battle slot's army: its Necron beam colour, or null (stock green).</summary>
  internal static Target? TargetOf(int slot)
  {
    if (slot < 0 || !On || Battle.FactionOfSlot(slot) != Faction.Necron)
    {
      return null;
    }
    return Colours.Resolve(Faction.Necron, slot, Category.Beam, Category.Beam);
  }

  internal static void Install(Harmony h, List<string> report)
  {
    Try(report, "StructureVisualInstance.UpdateSimpleArmyPainterColors", () => h.Patch(
      AccessTools.Method(typeof(StructureVisualInstance), nameof(StructureVisualInstance.UpdateSimpleArmyPainterColors)),
      postfix: new HarmonyMethod(typeof(NecronGlow), nameof(StructureColours))));
    Try(report, "StructureVisualInstance.SetStructureToPhase", () => h.Patch(
      AccessTools.Method(typeof(StructureVisualInstance), nameof(StructureVisualInstance.SetStructureToPhase)),
      postfix: new HarmonyMethod(typeof(NecronGlow), nameof(StructureColours))));
    Try(report, "StructureVisualInstance.Reset", () => h.Patch(
      AccessTools.Method(typeof(StructureVisualInstance), nameof(StructureVisualInstance.Reset)),
      prefix: new HarmonyMethod(typeof(NecronGlow), nameof(StructureReset))));
    Try(report, "ModelInstanceVfxController.UpdateBattleSlotId", () => h.Patch(
      AccessTools.Method(typeof(ModelInstanceVfxController), nameof(ModelInstanceVfxController.UpdateBattleSlotId)),
      postfix: new HarmonyMethod(typeof(NecronGlow), nameof(UnitSlot))));
    Try(report, "ModelInstanceVfxController.TryBindTimelines", () => h.Patch(
      AccessTools.Method(typeof(ModelInstanceVfxController), nameof(ModelInstanceVfxController.TryBindTimelines)),
      postfix: new HarmonyMethod(typeof(NecronGlow), nameof(OwnEffect))));
    foreach (var m in AccessTools.GetDeclaredMethods(typeof(MaterialOverrideController))
      .Where(m => m.Name == nameof(MaterialOverrideController.Override)))
    {
      Try(report, "MaterialOverrideController.Override/" + m.GetParameters().Length, () => h.Patch(m,
        prefix: new HarmonyMethod(typeof(NecronGlow), nameof(PhaseMaterial))));
    }
    Try(report, "AbstractPooledParticleEffect.AddUsingEntity", () => h.Patch(
      AccessTools.Method(typeof(AbstractPooledParticleEffect), nameof(AbstractPooledParticleEffect.AddUsingEntity)),
      postfix: new HarmonyMethod(typeof(NecronGlow), nameof(UsedBy))));
    // Every pooled effect type's Activate (the effect starts playing, placed): effects spawned through calls that can't
    // be hooked (Option<int> arguments) are caught here, by their owner (attached to a Necron unit or building) or, for
    // effects only Necrons have, by the one Necron glow colour of the battle.
    Type[] types;
    try
    {
      types = typeof(AbstractPooledVFX).Assembly.GetTypes();
    }
    catch (System.Reflection.ReflectionTypeLoadException e)
    {
      types = e.Types.Where(t => t != null).ToArray()!;
    }
    foreach (var t in types.Where(t => t == typeof(AbstractPooledVFX) || t.IsSubclassOf(typeof(AbstractPooledVFX))))
    {
      var m = AccessTools.GetDeclaredMethods(t).FirstOrDefault(m => m.Name == "Activate" && m.GetParameters().Length == 0);
      if (m != null)
      {
        Try(report, t.Name + ".Activate", () => h.Patch(m, postfix: new HarmonyMethod(typeof(NecronGlow), nameof(Activated))));
      }
    }
  }

  static readonly HashSet<string> Probed = new();

  /// <summary>An entity uses this effect: a Necron unit's or building's effect gets its glow colour.</summary>
  static void UsedBy(AbstractPooledParticleEffect __instance, int id)
  {
    try
    {
      if (__instance == null || !On || !AnyGlow)
      {
        return;
      }
      using var measured = new Measured(Measured.Glow);
      var known = Battle.TryShooter(id, out var faction, out var slot);
      var name = Recolour.NameOf(__instance);
      if (Probed.Count < 60 && Probed.Add(name))
      {
        Host.Logger.LogInfo($"Beam Colours: Necron glow probe: {name} used by entity {id} ({(known ? $"{faction}, slot {slot}" : "unknown")})");
      }
      if (name.Contains("Scarab_Buff") && BuffDumps < 6)
      {
        BuffDumps++;
        BuffPending.Add((__instance.transform, Time.unscaledTime + 1f, id));
      }
      if (known && faction == Faction.Necron && TargetOf(slot) is { } t)
      {
        Recolour.Force(__instance, Faction.Necron, slot, t, "glow");
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void Activated(AbstractPooledVFX __instance)
  {
    try
    {
      // AnyGlow (cached, 2 s) first: every effect of every army passes here. TargetOf checks the switches and multiplayer.
      if (__instance == null || !AnyGlow || Recolour.ByWeapon(__instance))
      {
        return;
      }
      using var measured = new Measured(Measured.Glow);
      var slot = -1;
      var p = __instance.transform.parent;
      for (var i = 0; i < 16 && p != null; i++, p = p.parent)
      {
        if (Owners.TryGetValue(p.Pointer, out var o))
        {
          slot = o.Slot;
          break;
        }
      }
      if (slot < 0 && NecronOnly(Recolour.NameOf(__instance)))
      {
        slot = SoleSlot;
      }
      if (slot >= 0 && TargetOf(slot) is { } t)
      {
        Recolour.Force(__instance, Faction.Necron, slot, t, "glow");
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  /// <summary>Effects only Necrons have (their names): Disintegration_Unit_Nec_Spawn, Sparks_NEC_*, Lightning_*_Necron_*.</summary>
  static bool NecronOnly(string name)
  {
    var n = name.ToLowerInvariant();
    return n.Contains("necron") || n.StartsWith("nec_") || n.Contains("_nec_") || n.EndsWith("_nec");
  }

  static bool _anyGlow;
  static int _soleSlot = -1;
  static float _glowAt = -1f;

  /// <summary>Some Necron army of this battle has a glow colour (checked every 2 s).</summary>
  internal static bool AnyGlow
  {
    get
    {
      Refresh();
      return _anyGlow;
    }
  }

  /// <summary>The battle slot whose glow colour every Necron army of the battle shares, or -1 (none, or they differ).</summary>
  internal static int SoleSlot
  {
    get
    {
      Refresh();
      return _soleSlot;
    }
  }

  /// <summary>The battle slot of the Necron unit or building a transform belongs to (a tracked owner, else its entity);
  /// else the sole glow slot.</summary>
  internal static int SlotOf(Transform? t)
  {
    var start = t;
    for (var i = 0; i < 16 && t != null; i++, t = t.parent)
    {
      if (Owners.TryGetValue(t.Pointer, out var o))
      {
        return o.Slot;
      }
    }
    var info = start != null ? start.GetComponentInParent<EntityInfoComponent>(true) : null;
    if (info != null && Battle.TryShooter(info.EntityId, out var faction, out var slot) && faction == Faction.Necron)
    {
      return slot;
    }
    return SoleSlot;
  }

  /// <summary>The slot whose colour the realm floor takes (one colour for the whole map, the terrain shader has one):
  /// the one every Necron army shares, else the army whose buildings are nearest the middle of the view (Dec 21: the
  /// battlefield is a single terrain, so armies with different colours take turns as the camera moves); an army without
  /// a glow colour gives stock green.</summary>
  static int FloorSlot
  {
    get
    {
      if (SoleSlot >= 0)
      {
        return SoleSlot;
      }
      return AnyGlow ? ViewSlot() : -1;
    }
  }

  static int _viewSlot = -1;

  /// <summary>The Necron army whose nearest building is closest to where the camera looks (the ground under the middle
  /// of the screen). The current army stays until another one's building is clearly nearer, so the floor doesn't flicker
  /// between two bases.</summary>
  static int ViewSlot()
  {
    var cam = Camera.main;
    if (cam == null)
    {
      return _viewSlot;
    }
    var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
    if (ray.direction.y > -1e-3f)
    {
      return _viewSlot;
    }
    var focus = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
    float best = float.MaxValue, current = float.MaxValue;
    var slot = -1;
    foreach (var o in Owners.Values)
    {
      if (!o.Structure || o.Root == null || o.Root.WasCollected)
      {
        continue;
      }
      var p = o.Root.position;
      var d = (p.x - focus.x) * (p.x - focus.x) + (p.z - focus.z) * (p.z - focus.z);
      if (d < best)
      {
        best = d;
        slot = o.Slot;
      }
      if (o.Slot == _viewSlot && d < current)
      {
        current = d;
      }
    }
    // 0.64 = the other army's building 20% nearer than the current army's nearest
    if (slot >= 0 && slot != _viewSlot && (current == float.MaxValue || best < current * 0.64f))
    {
      Host.Logger.LogInfo($"Beam Colours: Necron glow: realm floor follows slot {slot} (view at {focus.x:0},{focus.z:0})");
      _viewSlot = slot;
    }
    return _viewSlot;
  }

  static void Refresh()
  {
    if (Time.unscaledTime < _glowAt)
    {
      return;
    }
    _glowAt = Time.unscaledTime + 2f;
    var slots = Battle.SlotsOf(Faction.Necron);
    var keys = slots.Select(s => (Slot: s, Key: TargetOf(s)?.Key ?? "")).ToList();
    _anyGlow = keys.Any(k => k.Key != "");
    _soleSlot = keys.Count > 0 && keys.All(k => k.Key != "" && k.Key == keys[0].Key) ? keys[0].Slot : -1;
  }

  static void Try(List<string> report, string what, Action patch)
  {
    try
    {
      patch();
      report.Add("ok " + what);
    }
    catch (Exception e)
    {
      report.Add($"failed {what}: {e.Message}");
    }
  }

  // ---- hooks

  static void StructureColours(StructureVisualInstance __instance)
  {
    try
    {
      using var measured = new Measured(Measured.Glow);
      var root = __instance.Root;
      if (root == null)
      {
        return;
      }
      Register(root, (int)__instance.BattleSlotId, true, __instance.Identifier ?? root.name);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void StructureReset(StructureVisualInstance __instance)
  {
    try
    {
      var root = __instance.Root;
      if (root != null && Owners.Remove(root.Pointer, out var o))
      {
        Set(o, null);
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void UnitSlot(ModelInstanceVfxController __instance, int battleSlotId)
  {
    try
    {
      using var measured = new Measured(Measured.Glow);
      var model = __instance._model;
      if (model == null || model.StructureController != null || Battle.FactionOfSlot(battleSlotId) != Faction.Necron)
      {
        return;
      }
      var info = model.EntityInfo;
      if (info != null)
      {
        Register(info.transform, battleSlotId, false, info.Identifier ?? info.name);
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  /// <summary>An effect a unit or building spawned for itself: its owner's glow colour.</summary>
  static void OwnEffect(ModelInstanceVfxController __instance, AbstractPooledVFX pooledEffect)
  {
    try
    {
      if (pooledEffect == null)
      {
        return;
      }
      using var measured = new Measured(Measured.Glow);
      var slot = __instance._battleSlotId;
      if (TargetOf(slot) is { } t)
      {
        Recolour.Force(pooledEffect, Faction.Necron, slot, t, "glow");
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  /// <summary>Phase and teleport materials swapped onto a Necron model: a recoloured copy for its army.</summary>
  static void PhaseMaterial(MaterialOverrideController __instance, ref Material material)
  {
    try
    {
      if (material == null || !On)
      {
        return;
      }
      using var measured = new Measured(Measured.Glow);
      var info = __instance.GetComponentInParent<EntityInfoComponent>(true);
      if (info == null || !Battle.TryShooter(info.EntityId, out var faction, out var slot) || faction != Faction.Necron
        || TargetOf(slot) is not { } t)
      {
        return;
      }
      var copy = Clones.Get(material, t, MinSat);
      if (copy != null && copy != material)
      {
        Note($"phase material {material.name} -> {t.Key}");
        material = copy;
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  // ---- owners

  static void Register(Transform root, int slot, bool structure, string name)
  {
    var p = root.Pointer;
    if (!Owners.TryGetValue(p, out var o) || o.Root == null || o.Root.WasCollected)
    {
      if (o != null)
      {
        Owners.Remove(p);
      }
      if (Battle.FactionOfSlot(slot) != Faction.Necron)
      {
        return;
      }
      o = new Owner { Root = root, Structure = structure };
      Owners[p] = o;
    }
    o.Slot = slot;
    o.Name = name;
    o.Scans = 0;
    o.NextScan = 0f;
    Scan(o);
    Set(o, TargetOf(slot));
  }

  /// <summary>New lights and glow materials under the owner (a building's phases load after its colours are set).</summary>
  static void Scan(Owner o)
  {
    o.Scans++;
    var lights = o.Root.GetComponentsInChildren<Light>(true);
    foreach (var l in lights)
    {
      if (l == null || !o.Seen.Add(l.Pointer))
      {
        continue;
      }
      if (Green(l.color, 0.4f))
      {
        o.Parts.Add(new LightPart(l));
        o.Applied = "?";
      }
    }
    foreach (var r in o.Root.GetComponentsInChildren<Renderer>(true))
    {
      if (r == null || !o.Seen.Add(r.Pointer) || r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<LineRenderer>() != null
        || r.TryCast<TrailRenderer>() != null || r.GetIl2CppType().Name.Contains("VFX"))
      {
        continue;
      }
      var shared = r.sharedMaterials;
      if (shared == null || !shared.Any(Glowing))
      {
        TellGreen(o, r, shared);
        continue;
      }
      // The renderer's own material instances (the game's binders animate through property blocks; these keep the
      // stock assets untouched for other armies).
      var mats = r.materials;
      for (var i = 0; i < mats.Length; i++)
      {
        var m = mats[i];
        if (m == null || i >= shared.Length || !Glowing(shared[i]))
        {
          continue;
        }
        AddMaterial(o, m);
      }
    }
    Effects(o);
  }

  /// <summary>
  /// Effects built into the owner (a building's idle arcs, crystals and portals): pooled ones get the owner's colour
  /// like the effects it spawns; plain particle systems, VFX graphs, lines and trails become parts of the owner.
  /// </summary>
  static void Effects(Owner o)
  {
    var t = TargetOf(o.Slot);
    foreach (var e in o.Root.GetComponentsInChildren<AbstractPooledVFX>(true))
    {
      if (e != null && t != null && !Recolour.ByWeapon(e))
      {
        Recolour.Force(e, Faction.Necron, o.Slot, t, "glow");
      }
    }
    var found = new List<Component>();
    found.AddRange(o.Root.GetComponentsInChildren<ParticleSystem>(true));
    found.AddRange(o.Root.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true));
    found.AddRange(o.Root.GetComponentsInChildren<LineRenderer>(true));
    found.AddRange(o.Root.GetComponentsInChildren<TrailRenderer>(true));
    foreach (var c in found)
    {
      if (c == null || !o.SeenFx.Add(c.Pointer) || c.GetComponentInParent<AbstractPooledVFX>(true) != null)
      {
        continue;
      }
      var top = c.transform;
      for (var p = top.parent; p != null && p.Pointer != o.Root.Pointer; p = p.parent)
      {
        if (p.GetComponent<ParticleSystem>() != null || p.GetComponent<UnityEngine.VFX.VisualEffect>() != null)
        {
          top = p;
        }
      }
      if (!o.Tops.Add(top.Pointer) || Recolour.SkipName(top.name) || Burning(top.name))
      {
        continue;
      }
      var before = o.Parts.Count;
      Recolour.PartsOf(top.gameObject, o.Parts);
      if (o.Parts.Count > before)
      {
        o.Applied = "?";
        Note($"{o.Name}: built-in effect {top.name}, {o.Parts.Count - before} parts");
      }
    }
  }

  /// <summary>Fire and smoke keep their colours (a burning building is not glow).</summary>
  static bool Burning(string? name)
  {
    var n = (name ?? "").ToLowerInvariant();
    return n.Contains("fire") || n.Contains("smoke") || n.Contains("burn") || n.Contains("flame") || n.Contains("dust");
  }

  /// <summary>Green glow on a material this doesn't handle yet: logged once per material, to find it.</summary>
  static void TellGreen(Owner o, Renderer r, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>? mats)
  {
    if (mats == null || Told.Count > 300)
    {
      return;
    }
    foreach (var m in mats)
    {
      if (m == null || m.shader == null || Told.Contains("m " + m.name))
      {
        continue;
      }
      var shader = m.shader;
      var n = shader.GetPropertyCount();
      for (var i = 0; i < n; i++)
      {
        if (shader.GetPropertyType(i) != ShaderPropertyType.Color || ArmyColours.Contains(shader.GetPropertyName(i) ?? ""))
        {
          continue;
        }
        var c = m.GetColor(shader.GetPropertyNameId(i));
        if (Green(c, 0.4f))
        {
          Told.Add("m " + m.name);
          Host.Logger.LogInfo($"Beam Colours: Necron glow: not handled: {o.Name} renderer {r.name} material {m.name} "
            + $"(shader {shader.name}) {shader.GetPropertyName(i)} = #{ColorUtility.ToHtmlStringRGB(c)}");
          break;
        }
      }
    }
  }

  static bool Glowing(Material? m)
  {
    if (m == null || m.shader == null)
    {
      return false;
    }
    var name = m.name ?? "";
    if (name.StartsWith("com_", StringComparison.OrdinalIgnoreCase))
    {
      return false; // materials Necrons share with other armies (power nodes, listening posts)
    }
    var shader = m.shader.name ?? "";
    return Shaders.Any(s => shader.Equals(s, StringComparison.OrdinalIgnoreCase));
  }

  static void AddMaterial(Owner o, Material m)
  {
    var shader = m.shader;
    var n = shader.GetPropertyCount();
    var tintId = -1;
    var tint = Color.white;
    for (var i = 0; i < n; i++)
    {
      var name = shader.GetPropertyName(i) ?? "";
      var id = shader.GetPropertyNameId(i);
      if (shader.GetPropertyType(i) != ShaderPropertyType.Color || ArmyColours.Contains(name))
      {
        continue;
      }
      var c = m.GetColor(id);
      if (name == "_Emission_Tint")
      {
        tintId = id;
        tint = c;
        continue; // with the emission map below
      }
      if (Green(c, MinSat))
      {
        o.Parts.Add(new ColourPart(m, id, c, name));
        o.Applied = "?";
      }
    }
    var emission = Shader.PropertyToID("_Emission");
    if (tintId >= 0 && m.HasTexture(emission) && m.GetTexture(emission) is { } tex)
    {
      var grey = Grey(tex);
      if (grey != null || Green(tint, MinSat))
      {
        o.Parts.Add(new EmissionPart(m, emission, tex, grey, tintId, tint));
        o.Applied = "?";
      }
    }
  }

  static void Set(Owner o, Target? t)
  {
    var key = t?.Key ?? "";
    if (o.Applied == key)
    {
      return;
    }
    foreach (var p in o.Parts)
    {
      try
      {
        if (p.Alive)
        {
          p.Set(t, MinSat);
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }
    o.Applied = key;
    if (t != null && o.Parts.Count > 0)
    {
      Note($"{(o.Structure ? "building" : "unit")} {o.Name} (slot {o.Slot}): "
        + string.Join(", ", o.Parts.GroupBy(p => p.What).Select(g => $"{g.Count()} {g.Key}")) + " -> " + t.Key);
    }
  }

  /// <summary>Every frame (Engine.Tick): new battle, rescans while buildings load their phases, colour changes.</summary>
  internal static void Tick()
  {
    if (Time.unscaledTime < _nextTick || Owners.Count == 0 && Greys.Count == 0)
    {
      return;
    }
    _nextTick = Time.unscaledTime + 1f;
    using var measured = new Measured(Measured.Glow);
    BuffDumpTick();
    var battle = Battle.Current;
    if (battle != _battle)
    {
      _battle = battle;
      if (battle == IntPtr.Zero)
      {
        Clear();
        return;
      }
    }
    foreach (var kv in Owners.ToList())
    {
      var o = kv.Value;
      if (o.Root == null || o.Root.WasCollected)
      {
        Owners.Remove(kv.Key);
        continue;
      }
      // Buildings: every 2 s for their first minute, then every 10 s. Units: three looks.
      if ((o.Structure || o.Scans < 3) && Time.unscaledTime >= o.NextScan)
      {
        o.NextScan = Time.unscaledTime + (o.Structure ? (o.Scans < 30 ? 2f : 10f) : 2f);
        Scan(o);
      }
      Set(o, TargetOf(o.Slot));
    }
    Realm(battle);
  }

  // ---- the scarabified realm (the Necron floor the game draws around Necron buildings, ScarabifiedRealmService)

  // Spawned realm patches are ScarabifiedRealmSpot objects whose look is an effect loaded from an asset reference under
  // their VisualEffectAnchor; a spot knows its army (BattleSlotId), so each patch takes its own army's glow colour. The
  // floor around Necron buildings is not a spot: the terrain draws it from the game's dominion map (RenderFeature
  // DominionMap, global texture _DomonionMap), so the globals and terrain materials are logged 20 s into a battle.

  static IntPtr _realmBattle;
  static float _realmNext;
  static bool _globalsLogged;
  static float _globalsAt;
  static int _spotsLogged;
  static readonly Dictionary<IntPtr, RealmSpot> Spots = new();

  sealed class RealmSpot
  {
    internal GameObject? Root;
    internal int Slot = -1;
    internal readonly List<Part> Parts = new();
    internal string Applied = "";
    internal float NextLook;
    internal int Looks;
  }

  /// <summary>Every 3 s in a battle with a Necron glow colour: new realm spots are found, each looked at a few times
  /// while its effect loads, and kept in its army's colour.</summary>
  static void Realm(IntPtr battle)
  {
    if (_realmBattle != battle)
    {
      RealmStock();
      _realmBattle = battle;
      _globalsLogged = false;
      _globalsAt = Time.unscaledTime + 20f;
      _spotsLogged = 0;
      _effectsLogged = 0;
    }
    if (!_globalsLogged && AnyGlow && Time.unscaledTime >= _globalsAt)
    {
      _globalsLogged = true;
      LogGlobals();
    }
    if (_effectsLogged < 2 && AnyGlow && Time.unscaledTime >= _globalsAt + 10f + _effectsLogged * 60f)
    {
      _effectsLogged++;
      LogGreenEffects();
    }
    try
    {
      FloorTick();
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
    if (Time.unscaledTime < _realmNext)
    {
      return;
    }
    _realmNext = Time.unscaledTime + 3f;
    if (!AnyGlow)
    {
      return;
    }
    try
    {
      FindSpots();
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
    foreach (var kv in Spots.ToList())
    {
      var s = kv.Value;
      if (s.Root == null || s.Root.WasCollected)
      {
        Spots.Remove(kv.Key);
        continue;
      }
      try
      {
        if (s.Looks < 6 && Time.unscaledTime >= s.NextLook)
        {
          s.Looks++;
          s.NextLook = Time.unscaledTime + 5f;
          SetAll(s.Parts, null);
          s.Parts.Clear();
          Recolour.PartsOf(s.Root, s.Parts);
          s.Applied = "?";
          if (s.Looks == 3 && _spotsLogged < 3)
          {
            _spotsLogged++;
            DumpSpot(s);
          }
        }
        var t = TargetOf(s.Slot);
        var key = t?.Key ?? "";
        if (key != s.Applied)
        {
          SetAll(s.Parts, t);
          s.Applied = key;
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }
  }

  static void SetAll(List<Part> parts, Target? t)
  {
    foreach (var p in parts)
    {
      try
      {
        if (p.Alive)
        {
          p.Set(t, MinSat);
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }
  }

  static void RealmStock()
  {
    foreach (var s in Spots.Values)
    {
      if (s.Applied != "")
      {
        SetAll(s.Parts, null);
      }
    }
    Spots.Clear();
    if (_floorApplied != "")
    {
      SetAll(Floor, null);
    }
    Floor.Clear();
    FloorSeen.Clear();
    _floorApplied = "";
    _viewSlot = -1;
    _floorMeshesLooked = false;
  }

  // ---- the floor: the terrain shader (HDRP/DOWTerrain) draws the realm's glow lines with _ScarabEmissiveColor (#49AD33
  // on Cinder's Pit), one material per map, so every Necron army of the battle shares it: their one glow colour
  // (FloorSlot: the shared one, else the army being looked at), else stock green. The material is the map's asset: stock
  // again when the battle ends.

  static readonly int ScarabEmissive = Shader.PropertyToID("_ScarabEmissiveColor");
  static readonly List<Part> Floor = new();
  static readonly HashSet<IntPtr> FloorSeen = new();
  static string _floorApplied = "";
  static bool _floorMeshesLooked;
  static int _effectsLogged;

  static void FloorTick()
  {
    if (AnyGlow)
    {
      foreach (var t in Terrain.activeTerrains)
      {
        AddFloor(t != null ? t.materialTemplate : null, t?.name);
      }
      if (!_floorMeshesLooked && _globalsLogged)
      {
        // Maps drawn with terrain meshes: any material with the realm colour.
        _floorMeshesLooked = true;
        foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<Renderer>(), FindObjectsSortMode.None))
        {
          var mats = obj.TryCast<Renderer>()?.sharedMaterials;
          for (var i = 0; mats != null && i < mats.Length; i++)
          {
            AddFloor(mats[i], obj.name);
          }
        }
      }
    }
    var slot = FloorSlot;
    var target = AnyGlow && slot >= 0 ? TargetOf(slot) : null;
    var key = target?.Key ?? "";
    if (key == _floorApplied)
    {
      return;
    }
    SetAll(Floor, target);
    _floorApplied = key;
    if (target != null && Floor.Count > 0)
    {
      Note($"realm floor: {Floor.Count} terrain material(s) -> {target.Key}");
    }
  }

  static void AddFloor(Material? m, string? where)
  {
    if (m == null || m.WasCollected || !FloorSeen.Add(m.Pointer) || !m.HasProperty(ScarabEmissive))
    {
      return;
    }
    var stock = m.GetColor(ScarabEmissive);
    Floor.Add(new ColourPart(m, ScarabEmissive, stock, "realm floor"));
    _floorApplied = "?";
    Note($"realm floor material {m.name} on {where}: _ScarabEmissiveColor stock {stock}");
  }

  /// <summary>The log, 30 s and 90 s into a battle: green lines, particle systems and every VFX Graph playing, to find
  /// the green crackles around Necron units (Andreas, Dec 20: "still green effects. both crackles and floor").</summary>
  static void LogGreenEffects()
  {
    try
    {
      var lines = new List<string>();
      var seen = new HashSet<string>();
      foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<LineRenderer>(), FindObjectsSortMode.None))
      {
        var l = obj.TryCast<LineRenderer>();
        if (l == null || !l.gameObject.activeInHierarchy)
        {
          continue;
        }
        var prop = GreenProp(l.sharedMaterial);
        if (!Green(l.startColor, MinSat) && !Green(l.endColor, MinSat) && prop == null)
        {
          continue;
        }
        if (seen.Add("line " + l.name) && lines.Count < 40)
        {
          lines.Add($"line {PathOf(l.transform)}: start #{ColorUtility.ToHtmlStringRGBA(l.startColor)} end #{ColorUtility.ToHtmlStringRGBA(l.endColor)}"
            + $" material {l.sharedMaterial?.name} {prop}");
        }
      }
      foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<ParticleSystem>(), FindObjectsSortMode.None))
      {
        var ps = obj.TryCast<ParticleSystem>();
        if (ps == null || !ps.isPlaying)
        {
          continue;
        }
        var start = ps.main.startColor.color;
        var prop = GreenProp(ps.GetComponent<ParticleSystemRenderer>()?.sharedMaterial);
        if (!Green(start, MinSat) && prop == null)
        {
          continue;
        }
        if (seen.Add("ps " + ps.name) && lines.Count < 40)
        {
          lines.Add($"particles {PathOf(ps.transform)}: start #{ColorUtility.ToHtmlStringRGBA(start)} {prop}");
        }
      }
      foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.VFX.VisualEffect>(), FindObjectsSortMode.None))
      {
        var ve = obj.TryCast<UnityEngine.VFX.VisualEffect>();
        if (ve == null || !ve.isActiveAndEnabled || !seen.Add("vfx " + ve.name) || lines.Count >= 40)
        {
          continue;
        }
        var r = ve.GetComponent<Renderer>();
        var full = ve.name.Contains("Scarab_Buff");
        var mats = r != null && r.sharedMaterials != null ? string.Join(", ", r.sharedMaterials.Where(m => m != null)
          .Select(m => full ? $"{m.name} ({m.shader?.name}: {AllProps(m)})" : $"{m.name} {GreenProp(m)}")) : "";
        var comps = "";
        if (full)
        {
          var all = ve.GetComponents<Component>();
          comps = "; components " + string.Join(", ", Enumerable.Range(0, all.Length).Select(i => all[i]?.GetIl2CppType().Name ?? "?"))
            + $"; asset {ve.visualEffectAsset?.name}";
        }
        lines.Add($"VFX {PathOf(ve.transform)} ({ve.aliveParticleCount} alive): {Recolour.VfxDump(ve)}; materials {mats}{comps}");
      }
      Host.Logger.LogInfo($"Beam Colours: Necron glow: green effects now: {(lines.Count > 0 ? string.Join(" | ", lines) : "none")}");
      if (_effectsLogged == 1)
      {
        LogGradients();
      }
    }
    catch (Exception e)
    {
      Host.Logger.LogWarning($"Beam Colours: Necron glow: effects probe failed: {e.Message}");
    }
  }

  // ---- dev: the scarab buff's lightning (bridge "lightning probe|off|ztest|on"): where it is and what feeds it, and
  // whether its output material's render state can switch it off (for a replacement in the army's colour).

  static readonly Dictionary<IntPtr, (Material M, float Src, float Dst, float ZTest)> LightningStock = new();
  static int BuffDumps;
  static readonly List<(Transform T, float At, int Entity)> BuffPending = new();

  /// <summary>A second after a scarab buff effect starts: where it is, what it hangs under and which components feed it.</summary>
  static void BuffDumpTick()
  {
    for (var i = BuffPending.Count - 1; i >= 0; i--)
    {
      var (t, at, entity) = BuffPending[i];
      if (Time.unscaledTime < at)
      {
        continue;
      }
      BuffPending.RemoveAt(i);
      if (t == null || t.WasCollected)
      {
        continue;
      }
      var chain = new List<string>();
      for (var x = t; x != null && chain.Count < 5; x = x.parent)
      {
        var comps = x.GetComponents<Component>();
        chain.Add($"{x.name} at {x.position} [{string.Join(", ", Enumerable.Range(0, comps.Length).Select(k => comps[k]?.GetIl2CppType().Name ?? "?"))}]");
      }
      var effects = t.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true);
      var vfx = string.Join("; ", Enumerable.Range(0, effects.Length).Select(k => effects[k]).Where(v => v != null)
        .Select(v => $"{PathOf(v.transform)} active {v.isActiveAndEnabled} alive {v.aliveParticleCount}: {Recolour.VfxDump(v)}"));
      Host.Logger.LogInfo($"Beam Colours: Necron glow: scarab buff of entity {entity}: chain {string.Join(" < ", chain)}; effects {vfx}");
    }
  }

  internal static string LightningCmd(string what)
  {
    var lines = new List<string>();
    foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.VFX.VisualEffect>(), FindObjectsSortMode.None))
    {
      var ve = obj.TryCast<UnityEngine.VFX.VisualEffect>();
      if (ve == null || !ve.name.Contains("Scarab_Buff") || !ve.isActiveAndEnabled && what != "probe")
      {
        continue;
      }
      var r = ve.GetComponent<Renderer>();
      var mats = r?.sharedMaterials;
      for (var i = 0; mats != null && i < mats.Length; i++)
      {
        var m = mats[i];
        if (m == null || !(m.name ?? "").Contains("Lightning"))
        {
          continue;
        }
        if (!LightningStock.ContainsKey(m.Pointer))
        {
          LightningStock[m.Pointer] = (m, m.GetFloat("_SrcBlend"), m.GetFloat("_DstBlend"), m.GetFloat("_ZTestTransparent"));
        }
        var s = LightningStock[m.Pointer];
        switch (what)
        {
          case "off":
            m.SetFloat("_SrcBlend", 0f);
            m.SetFloat("_DstBlend", 1f);
            break;
          case "ztest":
            m.SetFloat("_ZTestTransparent", 1f);
            break;
          case "on":
            m.SetFloat("_SrcBlend", s.Src);
            m.SetFloat("_DstBlend", s.Dst);
            m.SetFloat("_ZTestTransparent", s.ZTest);
            break;
        }
      }
      var chain = new List<string>();
      for (var t = ve.transform; t != null && chain.Count < 4; t = t.parent)
      {
        var comps = t.GetComponents<Component>();
        chain.Add($"{t.name} [{string.Join(", ", Enumerable.Range(0, comps.Length).Select(i => comps[i]?.GetIl2CppType().Name ?? "?"))}]");
      }
      lines.Add($"{PathOf(ve.transform)} at {ve.transform.position} (active {ve.isActiveAndEnabled}, {ve.aliveParticleCount} alive, {ve.transform.childCount} children): {Recolour.VfxDump(ve)}; chain {string.Join(" < ", chain)}");
    }
    return lines.Count == 0 ? "no scarab buff effect playing" : $"{what}: " + string.Join("\n", lines);
  }

  /// <summary>Once per battle (the first effects probe): VFX Graph samples its gradients from one shared texture
  /// (shader global "bakedTexture", "VFXBakedTexture"), a row per gradient. The rows with green in them go to the log and
  /// the whole texture to vfx-gradients.png, to find the scarab buff's lightning colour.</summary>
  static void LogGradients()
  {
    try
    {
      var t = Shader.GetGlobalTexture("bakedTexture");
      var how = "shader global bakedTexture";
      if (t == null)
      {
        how = "by name";
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Texture>()))
        {
          var x = o.TryCast<Texture>();
          if (x != null && (x.name ?? "").Contains("VFXBaked"))
          {
            t = x;
            break;
          }
        }
      }
      if (t == null)
      {
        Host.Logger.LogInfo("Beam Colours: Necron glow: no VFX gradient texture found");
        return;
      }
      int w = t.width, h = t.height;
      var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      var read = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
      try
      {
        Graphics.Blit(t, rt);
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        read.Apply(false);
      }
      finally
      {
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
      }
      var px = read.GetPixels();
      var rows = new List<string>();
      var greenRows = 0;
      for (var y = 0; y < h; y++)
      {
        var green = false;
        for (var x = 0; x < w && !green; x += Math.Max(1, w / 16))
        {
          green = Green(px[y * w + x], MinSat);
        }
        if (!green)
        {
          continue;
        }
        greenRows++;
        if (rows.Count < 80)
        {
          rows.Add($"row {y}: " + string.Join(" ", new[] { 0, w / 4, w / 2, 3 * w / 4, w - 1 }
            .Select(x => { var c = px[y * w + x]; return $"({c.r:0.##},{c.g:0.##},{c.b:0.##},{c.a:0.##})"; })));
        }
      }
      var png = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
      png.SetPixels(px);
      png.Apply(false);
      Directory.CreateDirectory(Host.Folder);
      File.WriteAllBytes(Path.Combine(Host.Folder, "vfx-gradients.png"), ImageConversion.EncodeToPNG(png));
      Object.Destroy(png);
      Object.Destroy(read);
      Host.Logger.LogInfo($"Beam Colours: Necron glow: VFX gradients ({how}): {t.name} {w}x{h} {t.graphicsFormat} {t.GetIl2CppType().Name},"
        + $" {greenRows} green row(s): {string.Join(" | ", rows)}");
    }
    catch (Exception e)
    {
      Host.Logger.LogWarning($"Beam Colours: Necron glow: gradient probe failed: {e.Message}");
    }
  }

  /// <summary>Every property of a material with its value, for the log.</summary>
  static string AllProps(Material m)
  {
    var shader = m.shader;
    if (shader == null)
    {
      return "no shader";
    }
    var found = new List<string>();
    var n = shader.GetPropertyCount();
    for (var i = 0; i < n && found.Count < 40; i++)
    {
      var name = shader.GetPropertyName(i) ?? "";
      var id = shader.GetPropertyNameId(i);
      found.Add(shader.GetPropertyType(i) switch
      {
        ShaderPropertyType.Color => $"{name}=#{ColorUtility.ToHtmlStringRGBA(m.GetColor(id))}",
        ShaderPropertyType.Vector => $"{name}={m.GetVector(id)}",
        ShaderPropertyType.Float or ShaderPropertyType.Range => $"{name}={m.GetFloat(id):0.###}",
        ShaderPropertyType.Texture => $"{name}={m.GetTexture(id)?.name}",
        _ => name,
      });
    }
    var kw = m.shaderKeywords;
    return string.Join(", ", found) + (kw != null && kw.Length > 0 ? $"; keywords {string.Join(" ", kw)}" : "");
  }

  /// <summary>A material's first green colour property ("_TintColor=#49AD33"), or null.</summary>
  static string? GreenProp(Material? m)
  {
    if (m == null || m.shader == null)
    {
      return null;
    }
    var shader = m.shader;
    var n = shader.GetPropertyCount();
    for (var i = 0; i < n; i++)
    {
      if (shader.GetPropertyType(i) != ShaderPropertyType.Color)
      {
        continue;
      }
      var c = m.GetColor(shader.GetPropertyNameId(i));
      if (Green(c, MinSat))
      {
        return $"{shader.GetPropertyName(i)}=#{ColorUtility.ToHtmlStringRGB(c)}";
      }
    }
    return null;
  }

  static string PathOf(Transform t)
  {
    var names = new List<string>();
    for (var p = t; p != null && names.Count < 4; p = p.parent)
    {
      names.Add(p.name);
    }
    names.Reverse();
    return string.Join("/", names);
  }

  static void FindSpots()
  {
    foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<ScarabifiedRealmSpot>(), FindObjectsSortMode.None))
    {
      var spot = obj.TryCast<ScarabifiedRealmSpot>();
      if (spot == null || Spots.ContainsKey(spot.Pointer))
      {
        continue;
      }
      var anchor = spot.VisualEffectAnchor;
      Spots[spot.Pointer] = new RealmSpot
      {
        Root = anchor != null ? anchor : spot.gameObject,
        Slot = (int)spot.BattleSlotId,
        NextLook = Time.unscaledTime,
      };
      if (!_globalsLogged)
      {
        _globalsLogged = true;
        LogGlobals();
      }
    }
  }

  /// <summary>The log: one realm spot's objects, components, material colours and VFX Graph properties (to find what
  /// draws the floor when no part was found).</summary>
  static void DumpSpot(RealmSpot s)
  {
    var root = s.Root!;
    var lines = new List<string>();
    foreach (var tr in root.GetComponentsInChildren<Transform>(true))
    {
      if (lines.Count >= 25)
      {
        break;
      }
      var comps = tr.GetComponents<Component>();
      var names = new List<string>();
      foreach (var c in comps)
      {
        if (c != null && c.TryCast<Transform>() == null)
        {
          names.Add(c.GetIl2CppType().Name);
        }
      }
      var line = $"{tr.name} [{string.Join(", ", names)}]";
      var r = tr.GetComponent<Renderer>();
      if (r != null && r.sharedMaterials != null)
      {
        foreach (var m in r.sharedMaterials)
        {
          if (m != null && m.shader != null)
          {
            line += $" material {m.name} ({m.shader.name}: {PropsOf(m)})";
          }
        }
      }
      var ve = tr.GetComponent<UnityEngine.VFX.VisualEffect>();
      if (ve != null)
      {
        line += " VFX " + Recolour.VfxDump(ve);
      }
      lines.Add(line);
    }
    Host.Logger.LogInfo($"Beam Colours: Necron glow: realm spot (slot {s.Slot}) {root.name}: {s.Parts.Count} parts"
      + (s.Parts.Count > 0 ? $" ({string.Join(", ", s.Parts.Select(p => p.What))})" : "") + ": " + string.Join(" | ", lines));
  }

  /// <summary>A material's colour properties and texture names, for the log.</summary>
  static string PropsOf(Material m)
  {
    var found = new List<string>();
    var shader = m.shader;
    var n = shader.GetPropertyCount();
    for (var i = 0; i < n && found.Count < 16; i++)
    {
      var name = shader.GetPropertyName(i) ?? "";
      var id = shader.GetPropertyNameId(i);
      var type = shader.GetPropertyType(i);
      if (type == ShaderPropertyType.Color)
      {
        found.Add($"{name}=#{ColorUtility.ToHtmlStringRGB(m.GetColor(id))}");
      }
      else if (type == ShaderPropertyType.Texture && m.GetTexture(id) is { } tex)
      {
        found.Add($"{name}={tex.name}");
      }
    }
    return found.Count > 0 ? string.Join(", ", found) : "none";
  }

  /// <summary>The log, once per battle when the first realm spot shows: the game's global shader colours, colour lookup
  /// textures and terrain materials (the floor may read its glow from one of them).</summary>
  static void LogGlobals()
  {
    try
    {
      foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<KingArt.Shaders.Global.GlobalShaderVariables>(), FindObjectsSortMode.None))
      {
        var g = obj.TryCast<KingArt.Shaders.Global.GlobalShaderVariables>();
        var vars = g?._variables;
        if (g == null || vars == null)
        {
          continue;
        }
        var list = new List<string>();
        foreach (var v in vars)
        {
          var c = v?.TryCast<KingArt.Shaders.Global.GlobalColorVariable>();
          list.Add(c != null ? $"{v!._name}=#{ColorUtility.ToHtmlStringRGBA(c._color)}" : $"{v?._name} ({v?.GetIl2CppType().Name})");
        }
        Host.Logger.LogInfo($"Beam Colours: Necron glow: global shader variables on {g.name}: {string.Join(", ", list)}");
      }
      foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<KingArt.Shaders.Global.LookupTextureBinder>(), FindObjectsSortMode.None))
      {
        var b = obj.TryCast<KingArt.Shaders.Global.LookupTextureBinder>();
        if (b == null)
        {
          continue;
        }
        var tex = b._lookupTexture;
        var px = "";
        if (tex != null && tex.isReadable)
        {
          var all = tex.GetPixels();
          px = string.Join(" ", all.Take(32).Select(c => ColorUtility.ToHtmlStringRGB(c)));
        }
        Host.Logger.LogInfo($"Beam Colours: Necron glow: lookup texture {b._property} on {b.name}: {b._resolution.x}x{b._resolution.y}"
          + (px != "" ? $", first pixels {px}" : tex != null ? " (not readable)" : " (none)"));
      }
      foreach (var t in Terrain.activeTerrains)
      {
        var m = t != null ? t.materialTemplate : null;
        Host.Logger.LogInfo($"Beam Colours: Necron glow: terrain {t?.name}: "
          + (m != null && m.shader != null ? $"material {m.name} ({m.shader.name}: {PropsOf(m)})" : "no material"));
      }
      // Terrain drawn as meshes: every material whose shader is a terrain shader (not The Vegetation Engine's elements).
      var seen = new HashSet<IntPtr>();
      var logged = 0;
      foreach (var obj in Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<Renderer>(), FindObjectsSortMode.None))
      {
        var r = obj.TryCast<Renderer>();
        var mats = r != null ? r.sharedMaterials : null;
        for (var i = 0; mats != null && i < mats.Length && logged < 12; i++)
        {
          var m = mats[i];
          var sn = m != null && m.shader != null ? m.shader.name ?? "" : "";
          if (m == null || !seen.Add(m.Pointer) || sn.Contains("Vegetation Engine")
            || (sn.IndexOf("terrain", StringComparison.OrdinalIgnoreCase) < 0 && sn.IndexOf("ground", StringComparison.OrdinalIgnoreCase) < 0))
          {
            continue;
          }
          logged++;
          Host.Logger.LogInfo($"Beam Colours: Necron glow: terrain mesh {r!.name}: material {m.name} ({sn}: {PropsOf(m)})");
        }
      }
      var dom = Shader.GetGlobalTexture("_DomonionMap");
      var guesses = new List<string>();
      foreach (var g in new[] { "_DominionColor", "_DomonionColor", "_DominionColour", "_DominionEmission", "_DomonionEmission",
        "_ScarabColor", "_ScarabifiedColor", "_RealmColor", "_NecronColor", "_DominionTint", "_DomonionTint" })
      {
        var c = Shader.GetGlobalColor(g);
        if (c.r + c.g + c.b > 0.001f)
        {
          guesses.Add($"{g}=#{ColorUtility.ToHtmlStringRGBA(c)}");
        }
      }
      Host.Logger.LogInfo($"Beam Colours: Necron glow: dominion map {(dom != null ? $"{dom.name} {dom.width}x{dom.height}" : "none")}; "
        + $"global colours: {(guesses.Count > 0 ? string.Join(", ", guesses) : "none of the guessed names")}");
    }
    catch (Exception e)
    {
      Host.Logger.LogWarning($"Beam Colours: Necron glow: globals probe failed: {e.Message}");
    }
  }

  /// <summary>After colours.json or a scheme's colour changed: every owner shows its colour now.</summary>
  internal static void ReapplyAll()
  {
    foreach (var o in Owners.Values)
    {
      if (o.Root != null && !o.Root.WasCollected)
      {
        o.Applied = "?";
        Set(o, TargetOf(o.Slot));
      }
    }
  }

  /// <summary>Battle over: owners forgotten, grey copies freed.</summary>
  internal static void Clear()
  {
    foreach (var o in Owners.Values)
    {
      if (o.Root != null && !o.Root.WasCollected)
      {
        Set(o, null);
      }
    }
    Owners.Clear();
    foreach (var m in Made)
    {
      if (m != null && !m.WasCollected)
      {
        Object.Destroy(m);
      }
    }
    Made.Clear();
    Greys.Clear();
    RealmStock();
    _realmBattle = IntPtr.Zero;
    _anyGlow = false;
    _soleSlot = -1;
    _glowAt = -1f;
  }

  internal static string Status() =>
    $"Necron glow {(On ? "on" : "off")}: {Owners.Count} Necron units and buildings tracked "
    + $"({Owners.Values.Count(o => o.Applied != "")} recoloured), {Made.Count} grey emission maps; realm floor: slot "
    + $"{(Owners.Count > 0 ? FloorSlot : -1)} (in view {_viewSlot}) applied '{_floorApplied}', buildings by army: "
    + string.Join(", ", Owners.Values.Where(o => o.Structure && o.Root != null && !o.Root.WasCollected).GroupBy(o => o.Slot)
      .Select(g => $"slot {g.Key} {g.Count()} near {g.First().Root.position}"));

  static void Note(string line)
  {
    if (Told.Count < 400 && Told.Add(line))
    {
      Host.Logger.LogInfo("Beam Colours: Necron glow: " + line);
    }
  }

  /// <summary>Green glow: hue 70 to 170 degrees, saturated, not black.</summary>
  static bool Green(Color c, float minSat)
  {
    if (Math.Max(c.r, Math.Max(c.g, c.b)) <= 1e-3f || Hue.Saturation(c) < minSat)
    {
      return false;
    }
    Hue.ToHsv(c, out var h, out _, out _);
    var deg = h * 360f;
    return deg >= 70f && deg <= 170f;
  }

  /// <summary>A grey copy of a green emission map (its brightest channel), at most 2048 px; null when the map is not
  /// green. Once per map per battle.</summary>
  static Texture2D? Grey(Texture tex)
  {
    if (Greys.TryGetValue(tex.Pointer, out var known) && (known == null || !known.WasCollected))
    {
      return known;
    }
    Greys[tex.Pointer] = null;
    var scale = Math.Max(1, Math.Max(tex.width, tex.height) / MaxGrey);
    int w = Math.Max(1, tex.width / scale), h = Math.Max(1, tex.height / scale);
    var srgb = tex.isDataSRGB;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    Texture2D? read = null;
    try
    {
      Graphics.Blit(tex, rt);
      RenderTexture.active = rt;
      read = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      var px = read.GetPixels32();
      long lit = 0, green = 0;
      var outPx = new Color32[px.Length];
      for (var i = 0; i < px.Length; i++)
      {
        var c = px[i];
        var m = Math.Max(c.r, Math.Max(c.g, c.b));
        if (m >= 40)
        {
          lit++;
          if (c.g == m && c.g - Math.Min(c.r, c.b) > m * 0.35f)
          {
            green++;
          }
        }
        outPx[i] = new Color32(m, m, m, c.a);
      }
      if (lit == 0 || green < lit * 0.6)
      {
        return null;
      }
      var grey = new Texture2D(w, h, TextureFormat.RGBA32, true, !srgb)
      {
        name = $"{tex.name} (Beam Colours Necron glow, grey)",
        wrapMode = tex.wrapMode,
        filterMode = tex.filterMode,
        anisoLevel = tex.anisoLevel,
      };
      grey.hideFlags = HideFlags.DontUnloadUnusedAsset;
      grey.SetPixels32(outPx);
      grey.Apply(true, true);
      Made.Add(grey);
      Greys[tex.Pointer] = grey;
      Note($"grey copy of emission map {tex.name} ({tex.width}x{tex.height} -> {w}x{h}, {green * 100 / lit}% of its lit pixels green)");
      return grey;
    }
    catch (Exception e)
    {
      Host.Logger.LogWarning($"Beam Colours: Necron glow: could not read emission map {tex.name}: {e.Message}");
      return null;
    }
    finally
    {
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
      if (read != null)
      {
        Object.Destroy(read);
      }
    }
  }

  /// <summary>A green colour property on a building's own material instance.</summary>
  sealed class ColourPart : Part
  {
    readonly Material _m;
    readonly int _id;
    readonly Color _stock;
    readonly string _name;

    internal ColourPart(Material m, int id, Color stock, string name)
    {
      _m = m;
      _id = id;
      _stock = stock;
      _name = name;
    }

    internal override bool Alive => Live(_m);

    internal override string What => _name;

    internal override void Set(Target? t, float minSat) => _m.SetColor(_id, t == null ? _stock : Hue.Apply(_stock, t, minSat));
  }

  /// <summary>A building's green emission map: a grey copy tinted with the glow colour (the tint keeps its brightness).</summary>
  sealed class EmissionPart : Part
  {
    readonly Material _m;
    readonly int _tex, _tint;
    readonly Texture _stockTex;
    readonly Texture2D? _grey;
    readonly Color _stockTint;

    internal EmissionPart(Material m, int tex, Texture stockTex, Texture2D? grey, int tint, Color stockTint)
    {
      _m = m;
      _tex = tex;
      _stockTex = stockTex;
      _grey = grey;
      _tint = tint;
      _stockTint = stockTint;
    }

    internal override bool Alive => Live(_m);

    internal override string What => _grey != null ? "emission map" : "emission tint";

    internal override void Set(Target? t, float minSat)
    {
      if (t == null || _grey == null || _grey.WasCollected)
      {
        _m.SetTexture(_tex, _stockTex);
        _m.SetColor(_tint, t == null ? _stockTint : Hue.Apply(_stockTint, t, minSat));
        return;
      }
      _m.SetTexture(_tex, _grey);
      var bright = Math.Max(_stockTint.r, Math.Max(_stockTint.g, _stockTint.b));
      var c = Hue.FromHsv(t.H, t.S, 1f);
      var v = bright * t.Intensity;
      _m.SetColor(_tint, new Color(c.r * v, c.g * v, c.b * v, _stockTint.a));
    }
  }
}
