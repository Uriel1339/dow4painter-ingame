using Assets.Code.Entities;
using KingArt.BattleLib.Config;
using KingArt.GameLib;

namespace DoW4.BeamColours;

/// <summary>
/// Shooter entity -> battle slot -> army, read from the presentation side (BattleView actors and the battle setup).
/// Read only and cached per battle; nothing here calls into the simulation or changes it.
/// </summary>
internal static class Battle
{
  static IntPtr _game;
  static IntPtr _setup;
  static long _serial;
  static bool _online;
  static readonly Dictionary<int, (Faction Faction, int Slot)> Shooters = new();
  static readonly Dictionary<int, Faction> Slots = new();
  internal static readonly HashSet<string> SeenSlots = new();

  internal static Game? Game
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

  /// <summary>
  /// True when colours must stay stock: a multiplayer battle (Andreas, Dec 19, "all painter customization stuff in
  /// multiplayer should be turned off and turned to default"; Dec 22: unless the player turns the host's [Multiplayer]
  /// switch on in the Mods in multiplayer menu; the dev bridges' "pretend" makes any battle count as multiplayer), or the
  /// battle is not known (then nothing would be coloured anyway).
  /// </summary>
  internal static bool Blocked
  {
    get
    {
      var g = Game;
      if (g == null)
      {
        return true;
      }
      if (g.Pointer != _game)
      {
        Tick();
      }
      return (_online || DoW4.Shared.MultiplayerMenu.Pretend) && !Host.Multiplayer();
    }
  }

  /// <summary>
  /// This battle's identity for the per-battle caches here, in NecronGlow and in Lightning (Zero outside a battle).
  /// A new battle can get the old Game object's address back (Dec 20: the third skirmish of a session kept the second
  /// one's slot armies, so the enemy Necron counted as the Ork of the battle before), so a counter is used instead.
  /// </summary>
  internal static IntPtr Current
  {
    get
    {
      Tick();
      return _game == IntPtr.Zero ? IntPtr.Zero : new IntPtr(_serial);
    }
  }

  /// <summary>Drops the caches when a new battle starts: a new Game object or a new battle setup, also when the game
  /// reuses the old address (Engine calls this several times a second, so the menu between battles is seen).</summary>
  internal static void Tick()
  {
    var g = Game;
    var p = g?.Pointer ?? IntPtr.Zero;
    var s = IntPtr.Zero;
    try
    {
      s = g?.BattleSetup?.Pointer ?? IntPtr.Zero;
    }
    catch (Exception)
    {
    }
    if (p != _game || s != _setup)
    {
      _game = p;
      _setup = s;
      _serial++;
      Shooters.Clear();
      Slots.Clear();
      SeenSlots.Clear();
      _online = g != null && g.IsMultiplayerGame;
      if (_online)
      {
        Host.Logger.LogInfo(Host.Multiplayer() ? "Beam Colours: multiplayer battle, colours on (Mods in multiplayer)" : "Beam Colours: multiplayer battle, effects stay stock");
      }
    }
    if (Shooters.Count > 50000)
    {
      Shooters.Clear();
    }
  }

  /// <summary>The army and battle slot of a shooting entity (a model, vehicle, unit or building).</summary>
  internal static bool TryShooter(int entityId, out Faction faction, out int slot)
  {
    faction = Faction.Neutral;
    slot = -1;
    if (entityId <= 0)
    {
      return false;
    }
    var g = Game;
    if (g == null)
    {
      return false;
    }
    if (g.Pointer != _game)
    {
      Tick();
    }
    if (Shooters.TryGetValue(entityId, out var known))
    {
      (faction, slot) = known;
      return faction != Faction.Neutral;
    }
    var view = g.BattleView;
    var es = view?.EntitySystemActor;
    if (es == null)
    {
      return false;
    }
    KingArt.BattleLib.Actors.EntityInfoActor? actor = null;
    if (!es.TryGetActor(entityId, out actor) || actor == null)
    {
      // A model's own id may have no info actor: try its unit.
      var us = view!.UnitSystemActor;
      if (us != null && us.TryGetUnitEntityId(entityId, out var unit) && unit > 0)
      {
        es.TryGetActor(unit, out actor);
      }
    }
    if (actor == null)
    {
      return false;
    }
    slot = (int)actor.BattleSlotId;
    faction = SlotFaction(g, slot);
    Shooters[entityId] = (faction, slot);
    return faction != Faction.Neutral;
  }

  /// <summary>The battle slot of the unit standing at a point of the world (its nearest model or vehicle within reach
  /// metres), or -1.</summary>
  internal static int SlotAt(UnityEngine.Vector3 at, float reach)
  {
    try
    {
      var view = Game?.BattleView;
      var units = view?.UnitSystemActor;
      var space = view?.SpatialSystemActor;
      if (units == null || space == null)
      {
        return -1;
      }
      var best = reach * reach;
      var unit = -1;
      float Away(int id)
      {
        if (!space.HasSpatialModel(id, out var sid))
        {
          return float.MaxValue;
        }
        var p = space.GetSpatialModelActor(sid).Position;
        var (dx, dy) = ((float)p.X - at.x, (float)p.Y - at.z);
        return dx * dx + dy * dy;
      }
      foreach (var id in units.GetAllUnitEntityIDs())
      {
        if (!units.IsUnit(id, out var uid) || units.GetUnitActor(uid)?.MemberIds is not { } members)
        {
          continue;
        }
        foreach (var m in members)
        {
          var d = Away(m);
          if (d < best)
          {
            (best, unit) = (d, id);
          }
          if (d > 1600f)
          {
            break; // the squad is more than 40 m away
          }
        }
      }
      return unit > 0 && TryShooter(unit, out _, out var slot) ? slot : -1;
    }
    catch (Exception e)
    {
      Engine.Told(e);
      return -1;
    }
  }

  /// <summary>The army in a battle slot of this battle (Neutral when unknown).</summary>
  internal static Faction FactionOfSlot(int slot)
  {
    var g = Game;
    if (g == null || slot < 0)
    {
      return Faction.Neutral;
    }
    if (g.Pointer != _game)
    {
      Tick();
    }
    return SlotFaction(g, slot);
  }

  /// <summary>The battle slots of this battle that play an army.</summary>
  internal static List<int> SlotsOf(Faction faction)
  {
    var list = new List<int>();
    var g = Game;
    var slots = g?.BattleSetup?.Slots;
    if (slots == null)
    {
      return list;
    }
    if (g!.Pointer != _game)
    {
      Tick();
    }
    foreach (var s in slots)
    {
      if (s != null && s.ChosenFaction == faction)
      {
        list.Add((int)s.BattleSlotId);
      }
    }
    return list;
  }

  static Faction SlotFaction(Game g, int slot)
  {
    if (Slots.TryGetValue(slot, out var f))
    {
      return f;
    }
    f = Faction.Neutral;
    var setup = g.BattleSetup;
    if (setup?.Slots != null)
    {
      foreach (var s in setup.Slots)
      {
        if (s != null && (int)s.BattleSlotId == slot)
        {
          f = s.ChosenFaction;
          break;
        }
      }
    }
    Slots[slot] = f;
    if (SeenSlots.Add($"slot {slot}: {f}"))
    {
      Host.Logger.LogInfo($"Beam Colours: battle slot {slot} is {f}");
    }
    return f;
  }
}
