using System.Reflection;
using UnityEngine;

namespace DoW4.BeamColours;

/// <summary>
/// A beam colour per Army Painter scheme (Andreas, Dec 19: "it can be changed per scheme not just game wide. e.g. purple
/// beam necrons vs. red beam necrons"). DoW4 Painter keeps the colour with the scheme (its SchemeExtras store: a colour
/// row in the Studio panel's Mods section, saved with the scheme code on dow4painter.com and handed to a redeemed code)
/// and tells which scheme each army of a single-player battle wears. An army whose scheme has a colour fires beams in it,
/// over colours.json; the rest follow colours.json. Read by reflection: without the Painter this does nothing.
/// </summary>
internal static class SchemeColours
{
  internal const string Mod = "dow4.beamcolours";
  /// <summary>Shots (bolts, las and plasma bolts, bullets, tracers; Dec 19, Andreas: also the Imperial and other
  /// armies' weapons, as Imperial Red Beams did).</summary>
  internal const string ShotMod = "dow4.beamcolours.shot";
  /// <summary>Flamers (Dec 25, Discord via Andreas: flamers were taking the beam colour): own colour, else stock.</summary>
  internal const string FlameMod = "dow4.beamcolours.flame";

  /// <summary>The swatches the Painter offers (Stock is its own button).</summary>
  static readonly string[] Swatches = { "#A020F0", "#FF2020", "#FF8010", "#FFE020", "#30FF40", "#20E0FF", "#2060FF", "#FF40C0", "#FFFFFF" };

  static Type? _api;
  static float _lookAgain;
  static bool _registered;
  // (slot, row) -> the colour its scheme has ("" none); refreshed when the battle changes or a scheme's colour does.
  static readonly Dictionary<(int, string), string> BySlot = new();
  static IntPtr _battle;
  static float _refreshAt;

  /// <summary>The Painter loaded and its row added (every 10 s until then: the Painter may load after this mod).</summary>
  internal static void Tick()
  {
    if (_registered || Time.unscaledTime < _lookAgain)
    {
      return;
    }
    _lookAgain = Time.unscaledTime + 10f;
    _api ??= AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4Painter.InGame.SchemeExtras")).FirstOrDefault(t => t != null);
    if (_api == null || _api.GetField("ApiVersion")?.GetValue(null) is not 1)
    {
      return;
    }
    var add = M("AddColours");
    if (add == null)
    {
      Host.Logger.LogInfo("Beam Colours: this DoW4 Painter has no colour rows (AddColours); per-scheme beam colours need a newer one");
      _registered = true;
      return;
    }
    add.Invoke(null, new object[] { Mod, "Beam colour", Swatches });
    add.Invoke(null, new object[] { ShotMod, "Shot colour", Swatches });
    add.Invoke(null, new object[] { FlameMod, "Flamer colour", Swatches });
    foreach (var mod in new[] { Mod, ShotMod, FlameMod })
    {
      M("OnChanged")?.Invoke(null, new object[] { mod, (Action<string>)(_ =>
      {
        BySlot.Clear();
        _activeAt = -1f;
        Recolour.ReapplyAll();
        NecronGlow.ReapplyAll();
      }) });
    }
    M("OnBattle")?.Invoke(null, new object[] { (Action)(() => { BySlot.Clear(); _activeAt = -1f; }) });
    _registered = true;
    Host.Logger.LogInfo("Beam Colours: per-scheme beam and shot colour rows added to DoW4 Painter's Mods section");
  }

  static MethodInfo? M(string name) => _api?.GetMethod(name, BindingFlags.Public | BindingFlags.Static);

  /// <summary>The beam colour the army in a battle slot wears with its scheme ("#RRGGBB"), or null.</summary>
  internal static string? BeamOf(int slot) => ColourOf(slot, Mod);

  /// <summary>The shot colour the army in a battle slot wears with its scheme ("#RRGGBB"), or null.</summary>
  internal static string? ShotOf(int slot) => ColourOf(slot, ShotMod);

  /// <summary>The flamer colour the army in a battle slot wears with its scheme ("#RRGGBB"), or null (stock flames).</summary>
  internal static string? FlameOf(int slot) => ColourOf(slot, FlameMod);

  static string? ColourOf(int slot, string mod)
  {
    if (slot < 0 || _api == null || !_registered)
    {
      return null;
    }
    var now = Battle.Current;
    if (now != _battle || Time.unscaledTime > _refreshAt)
    {
      _battle = now;
      _refreshAt = Time.unscaledTime + 30f;
      BySlot.Clear();
    }
    if (!BySlot.TryGetValue((slot, mod), out var hex))
    {
      hex = "";
      try
      {
        if (M("SchemeOfSlot")?.Invoke(null, new object[] { slot }) is string scheme && scheme != ""
          && M("Get")?.Invoke(null, new object[] { mod, scheme }) is string text && Colours.Parse(text) != null)
        {
          hex = text.Trim();
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
      BySlot[(slot, mod)] = hex;
      if (hex != "")
      {
        Host.Logger.LogInfo($"Beam Colours: slot {slot} fires its scheme's {(mod == ShotMod ? "shot" : mod == FlameMod ? "flamer" : "beam")} colour {hex}");
      }
    }
    return hex == "" ? null : hex;
  }

  static bool _active;
  static float _activeAt = -1f;

  /// <summary>AnyInBattle, looked at most every 2 s (the pool hooks ask on every effect).</summary>
  internal static bool Active
  {
    get
    {
      if (Time.unscaledTime >= _activeAt)
      {
        _activeAt = Time.unscaledTime + 2f;
        _active = AnyInBattle();
      }
      return _active;
    }
  }

  /// <summary>Any army of this battle has a scheme beam colour (so the pool hooks recolour even with colours.json empty).</summary>
  internal static bool AnyInBattle()
  {
    if (_api == null || !_registered || Battle.Game == null)
    {
      return false;
    }
    try
    {
      if (M("BattleArmies")?.Invoke(null, null) is not string[] armies)
      {
        return false;
      }
      foreach (var a in armies)
      {
        var parts = a.Split('|');
        if (parts.Length >= 1 && int.TryParse(parts[0], out var slot) && (BeamOf(slot) != null || ShotOf(slot) != null || FlameOf(slot) != null))
        {
          return true;
        }
      }
    }
    catch (Exception e)
    {
      Engine.Told(e);
    }
    return false;
  }
}
