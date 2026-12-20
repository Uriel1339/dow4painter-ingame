using System.Reflection;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using KingArt.Effects;
using KingArt.Events;
using KingArt.VFX;
using KingArt.VFX.Pooling;
using KingArt.VisualWeapon;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace DoW4.BeamColours;

/// <summary>What the game is spawning right now: whose weapon, which visual weapon, what kind of effect.</summary>
internal struct Ctx
{
  /// <summary>Leave stock (melee effects).</summary>
  internal bool Suppress;

  internal Faction Faction;
  internal int Slot;
  internal WeaponInfo? Weapon;

  /// <summary>The kind of effect the current spawn call makes (muzzle, projectile, beam, impact), if known.</summary>
  internal Category? Hint;
}

/// <summary>
/// A stack of spawn contexts, pushed by the prefixes below and popped by their postfixes, so the pool hook knows who
/// fired the effect it is handing out. Main thread only. Engine.Tick clears anything a throwing handler left behind.
/// </summary>
internal static class Context
{
  [ThreadStatic]
  static List<Ctx>? _stack;

  static List<Ctx> Stack => _stack ??= new List<Ctx>();

  internal static int Depth => Stack.Count;

  internal static Ctx Current => Stack.Count > 0 ? Stack[^1] : default;

  internal static int Push(Ctx c)
  {
    var depth = Stack.Count;
    if (depth < 64)
    {
      Stack.Add(c);
    }
    return depth;
  }

  internal static void PopTo(int depth)
  {
    if (depth >= 0 && depth < Stack.Count)
    {
      Stack.RemoveRange(depth, Stack.Count - depth);
    }
  }

  internal static void Reset() => Stack.Clear();
}

/// <summary>
/// Harmony patches. Every patch only reads its arguments and the result; none changes an argument, skips the original
/// or touches simulation, damage or network code. Each method is patched on its own so one missing method does not
/// stop the rest (the bridge "status" command lists what was patched).
/// </summary>
internal static class Hooks
{
  internal static readonly List<string> Report = new();

  internal static void Install(Harmony h)
  {
    var em = typeof(EffectManager);
    // Events with a shooter (owner entity) and a visual weapon.
    Patch(h, em, nameof(EffectManager.HandleHitRangedAttack), nameof(HitRanged));
    Patch(h, em, nameof(EffectManager.HandleRangedAttackImpact), nameof(RangedImpact));
    Patch(h, em, nameof(EffectManager.HandleMissedRangeAttackImpact), nameof(MissedImpact));
    Patch(h, em, nameof(EffectManager.HandleAreaOfEffectImpact), nameof(AreaImpact));
    Patch(h, em, nameof(EffectManager.HandlePersistentWeaponAttackStarted), nameof(PersistentStarted));
    Patch(h, em, nameof(EffectManager.HandleWeaponStartedCoolingDown), nameof(CoolingDown));
    // Events with only the visual weapon: the army comes from what that weapon was seen with.
    Patch(h, em, nameof(EffectManager.HandleProjectileStarted), nameof(ProjectileStarted));
    Patch(h, em, nameof(EffectManager.HandleMissedProjectileHitAttack), nameof(MissedHit));
    Patch(h, em, nameof(EffectManager.HandleMissedProjectileMissAttack), nameof(MissedMiss));
    Patch(h, em, nameof(EffectManager.HandleChargingAttack), nameof(Charging));
    Patch(h, em, nameof(EffectManager.TriggerProjectileWeapon), nameof(TriggerProjectile));
    // Melee keeps its stock look.
    Patch(h, em, nameof(EffectManager.HandleHitMeleeAttack), nameof(Melee));
    Patch(h, em, nameof(EffectManager.HandleMeleeAttackImpact), nameof(Melee));

    // What kind of effect each spawn call makes.
    var eb = typeof(EffectManagerBase);
    Patch(h, eb, nameof(EffectManagerBase.SpawnMuzzleFlash), nameof(HintMuzzle));
    Patch(h, eb, nameof(EffectManagerBase.SpawnBeamMuzzleFlash), nameof(HintMuzzle), nameof(PopParticle));
    Patch(h, eb, nameof(EffectManagerBase.SpawnChargingEffect), nameof(HintMuzzle));
    Patch(h, eb, nameof(EffectManagerBase.SpawnCoolingDownEffect), nameof(HintMuzzle));
    Patch(h, eb, nameof(EffectManagerBase.SpawnProjectile), nameof(HintProjectile));
    Patch(h, eb, nameof(EffectManagerBase.SpawnProjectileEffect), nameof(HintProjectile));
    Patch(h, eb, nameof(EffectManagerBase.SpawnBeamProjectile), nameof(HintBeam), nameof(PopParticle));
    Patch(h, eb, nameof(EffectManagerBase.SpawnImpactEffect), nameof(HintImpact), nameof(PopVfx));
    Patch(h, eb, nameof(EffectManagerBase.SpawnMeleeEffect), nameof(Melee));

    // The pool hands out an instance: recolour it (or put it back to stock) before it plays. Only the 4-argument
    // RetrieveInstance: the overloads that also take an effect source id (Option<int>, a generic struct) crash the game
    // natively in Il2CppInterop's argument boxing (il2cpp_value_box, AccessViolationException) the first time a battle
    // spawns such an effect (Andreas's skirmish vs Orks, Dec 19 22:26: RetrieveExisitingTexturebindingInstance). Never
    // hook a method with an Option<int> argument; those effects stay stock.
    var pool = typeof(ParticleEffectPoolVFX);
    Patch(h, pool, nameof(ParticleEffectPoolVFX.RetrieveInstance), null, nameof(Retrieved), m => m.GetParameters().Length == 4);
    // Dec 19 (Andreas: "please fix beam colors ... especially for crons"): the effects the pool hands out through the
    // Option<int> overloads (texture-bound beams among them) are caught one level up, where the game's spawn call
    // returns the instance; only the overloads without an Option<int> argument.
    Patch(h, eb, nameof(EffectManagerBase.SpawnVisualEffect), null, nameof(TakeVfx));
    Patch(h, eb, nameof(EffectManagerBase.SpawnVisualEffectAtLocalPosition), null, nameof(TakeVfx));
    Patch(h, eb, nameof(EffectManagerBase.SpawnVisualEffectAtWorldPosition), null, nameof(TakeVfx));
    // Necron glow (buildings, units' own effects, phase materials): none of these take an Option<int>.
    NecronGlow.Install(h, Report);

    var ok = Report.Count(r => r.StartsWith("ok"));
    var skipped = Report.Count(r => r.StartsWith("skipped"));
    Host.Logger.LogInfo($"Beam Colours: {ok} of {Report.Count - skipped} patches in, {skipped} overloads skipped");
    foreach (var r in Report.Where(r => !r.StartsWith("ok")))
    {
      if (r.StartsWith("skipped"))
      {
        Host.Logger.LogInfo("Beam Colours: " + r);
      }
      else
      {
        Host.Logger.LogWarning("Beam Colours: " + r);
      }
    }
  }

  static bool GenericStruct(Type t) =>
    t.IsGenericType && (t.IsValueType || typeof(Il2CppSystem.ValueType).IsAssignableFrom(t) || t.Name.StartsWith("Option`", StringComparison.Ordinal));

  static void Patch(Harmony h, Type type, string method, string? prefix, string? postfix = null, Func<MethodInfo, bool>? which = null)
  {
    // Never a method with a generic struct argument (Option<int>): Il2CppInterop's boxing of it crashes the game natively.
    // Its wrapper is a class deriving from Il2CppSystem.ValueType, not a .NET value type (Dec 19 23:21: the first filter
    // checked IsValueType, let SpawnVisualEffect(..., Option<int>, ...) through, and Andreas's Necron skirmish crashed).
    var all = AccessTools.GetDeclaredMethods(type).Where(m => m.Name == method && (which == null || which(m))).ToList();
    var found = all.Where(m => !m.GetParameters().Any(p => GenericStruct(p.ParameterType))).ToList();
    foreach (var m in all.Except(found))
    {
      Report.Add($"skipped {type.Name}.{method}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))}): generic struct argument");
    }
    if (found.Count == 0)
    {
      Report.Add($"missing {type.Name}.{method}");
      return;
    }
    // Every prefix pushes a context; the shared postfix pops it.
    postfix ??= prefix != null ? nameof(Pop) : null;
    foreach (var m in found)
    {
      var sig = $"{type.Name}.{method}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})";
      try
      {
        h.Patch(m,
          prefix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(Hooks), prefix)),
          postfix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(Hooks), postfix)));
        Report.Add("ok " + sig);
      }
      catch (Exception e)
      {
        Report.Add($"FAILED {sig}: {e.GetType().Name}: {e.Message}");
      }
    }
  }

  // ---- context from a shooter entity and a visual weapon

  static void Shooter(int entity, AbstractVisualWeapon? weapon, Category? hint, ref int state)
  {
    var f = Faction.Neutral;
    var slot = -1;
    if (entity > 0)
    {
      Battle.TryShooter(entity, out f, out slot);
    }
    var info = Weapons.Register(weapon, f);
    if (f <= Faction.Neutral)
    {
      f = Weapons.OnlyFaction(info);
    }
    state = Context.Push(new Ctx { Suppress = info?.Melee ?? false, Faction = f, Slot = slot, Weapon = info, Hint = hint });
  }

  /// <summary>Only a visual weapon: keep the outer context's army when it is the same weapon, else the weapon's one known army.</summary>
  static void WeaponOnly(AbstractVisualWeapon? weapon, Category? hint, ref int state)
  {
    var outer = Context.Current;
    var info = Weapons.Register(weapon, Faction.Neutral);
    var c = new Ctx { Suppress = info?.Melee ?? false, Weapon = info ?? outer.Weapon, Hint = hint ?? outer.Hint, Slot = -1 };
    if (outer.Faction > Faction.Neutral && (info == null || outer.Weapon == info))
    {
      c.Faction = outer.Faction;
      c.Slot = outer.Slot;
    }
    else
    {
      c.Faction = Weapons.OnlyFaction(info);
    }
    state = Context.Push(c);
  }

  static int Owner(VisualWeaponSourceId id) => id.OwnerEntityId;

  static void HitRanged(HitRangedAttackEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      var owner = Owner(__0.WeaponSourceId);
      Shooter(owner > 0 ? owner : __0.OriginEntityId, __0.VisualWeapon, null, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void RangedImpact(RangedAttackImpactEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      Shooter(Owner(__0.WeaponSourceId), __0.VisualWeapon, Category.Impact, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void MissedImpact(MissedRangeAttackImpactEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      Shooter(Owner(__0.WeaponSourceId), __0.VisualWeapon, Category.Impact, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void AreaImpact(AreaOfEffectImpactEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      Shooter(Owner(__0.WeaponSourceId), __0.VisualWeapon, Category.Impact, ref __state);
      var c = Context.Current;
      Weapons.RegisterImpacts(__0.ImpactVFX, c.Weapon, c.Faction);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void PersistentStarted(PersistentWeaponAttackStartedEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      Shooter(Owner(__0.WeaponSourceId), __0.VisualWeapon, null, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void CoolingDown(WeaponStartedCoolingDownEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      Shooter(__0.EntityId, __0.VisualWeapon, Category.Muzzle, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void ProjectileStarted(ProjectileStartedEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      WeaponOnly(__0.VisualWeapon, null, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void MissedHit(MissedProjectileHitEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      WeaponOnly(__0.VisualWeapon, null, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void MissedMiss(MissedProjectileMissEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      WeaponOnly(__0.VisualWeapon, null, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void Charging(WeaponChargeStartedEvent __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      WeaponOnly(__0.VisualWeapon, Category.Muzzle, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void TriggerProjectile(VisualWeaponProjectile __0, out int __state)
  {
    __state = Context.Depth;
    try
    {
      WeaponOnly(__0, null, ref __state);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  static void Melee(out int __state)
  {
    __state = Context.Push(new Ctx { Suppress = true, Slot = -1 });
  }

  // ---- what kind of effect a spawn call makes

  static void Hint(Category c, out int state)
  {
    var outer = Context.Current;
    outer.Hint = c;
    state = Context.Push(outer);
  }

  static void HintMuzzle(out int __state) => Hint(Category.Muzzle, out __state);

  static void HintProjectile(out int __state) => Hint(Category.Projectile, out __state);

  static void HintBeam(out int __state) => Hint(Category.Beam, out __state);

  static void HintImpact(out int __state) => Hint(Category.Impact, out __state);

  static void Pop(int __state) => Context.PopTo(__state);

  /// <summary>A spawn call's instance, recoloured in its own context (idempotent: an instance the pool hook coloured
  /// already keeps its colour), then the context goes.</summary>
  static void PopParticle(int __state, AbstractPooledParticleEffect __result)
  {
    try
    {
      Take(__result);
    }
    finally
    {
      Context.PopTo(__state);
    }
  }

  static void PopVfx(int __state, AbstractPooledVFX __result)
  {
    try
    {
      Take(__result);
    }
    finally
    {
      Context.PopTo(__state);
    }
  }

  // Any pooled effect: particle effects and VFX Graph ones (Dec 20: Necron lightning, scarabs and portals are VFX Graph).
  static void TakeVfx(AbstractPooledVFX __result) => Take(__result);

  static void Take(AbstractPooledVFX? effect)
  {
    if (effect == null)
    {
      return;
    }
    try
    {
      Recolour.OnRetrieved(null, effect);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }

  // ---- the pool

  static void Retrieved(AssetReferenceGameObject __0, AbstractPooledParticleEffect __result)
  {
    try
    {
      Recolour.OnRetrieved(__0, __result);
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
  }
}
