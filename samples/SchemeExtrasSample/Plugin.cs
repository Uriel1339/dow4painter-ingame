using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace SchemeExtrasSample;

/// <summary>
/// A per-scheme on/off switch kept by DoW4 Painter (the shape of an Imperial Red Beams integration). With the Painter
/// installed, its Studio panel gets a "Red beams" row in a Mods section; the switch is saved per scheme, goes to
/// dow4painter.com with each scheme code the player creates and comes back with every code redeemed. Without the
/// Painter this plugin runs as before: PainterExtras.Ready is false and IsOn returns the default.
/// </summary>
[BepInPlugin(Id, "Scheme extras sample (beams toggle)", "0.1.0")]
[BepInDependency("com.dow4painter.ingame", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BasePlugin
{
  // Your own plugin GUID: the key your settings are stored under (letters, digits, _ . -; at most 64).
  public const string Id = "dow4painter.sample.beamstoggle";

  public override void Load()
  {
    if (!PainterExtras.Ready)
    {
      Log.LogInfo("DoW4 Painter isn't installed: beams keep their default");
      return;
    }
    PainterExtras.AddToggle(Id, "Red beams");
    PainterExtras.OnChanged(Id, scheme => Log.LogInfo($"Red beams {(PainterExtras.IsOn(Id, scheme) ? "on" : "off")} for scheme {scheme}"));
    // In battle: which armies want red beams. A real beams mod would switch its effects here, per army or per battle.
    PainterExtras.OnBattle(() =>
    {
      foreach (var line in PainterExtras.BattleArmies())
      {
        var p = line.Split('|');
        Log.LogInfo($"Battle: slot {p[0]} ({p[1]}, {p[2]}) scheme {p[3]}: red beams {(p[3] != "" && PainterExtras.IsOn(Id, p[3]) ? "ON" : "off")}");
      }
    });
    Log.LogInfo("Red beams switch added to DoW4 Painter's Studio panel");
  }

  /// <summary>Whether a scheme wants red beams (false without the Painter or for a scheme without the switch on).</summary>
  public static bool RedBeams(string? schemeId) => schemeId != null && PainterExtras.IsOn(Id, schemeId);
}

/// <summary>
/// DoW4 Painter's SchemeExtras API by reflection: no reference to the Painter's DLL, so this plugin loads with or
/// without it. Copy this class into your mod as it is.
/// </summary>
internal static class PainterExtras
{
  static readonly Type? Api = AppDomain.CurrentDomain.GetAssemblies()
    .Select(a => a.GetType("DoW4Painter.InGame.SchemeExtras"))
    .FirstOrDefault(t => t != null);

  static MethodInfo? M(string name) => Api?.GetMethod(name, BindingFlags.Public | BindingFlags.Static);

  /// <summary>The Painter is loaded and speaks API version 1.</summary>
  public static bool Ready => Api?.GetField("ApiVersion")?.GetValue(null) is 1;

  /// <summary>Your text for a scheme, or null.</summary>
  public static string? Get(string mod, string scheme) => M("Get")?.Invoke(null, new object[] { mod, scheme }) as string;

  /// <summary>Stores your text for a scheme (null removes it); false when not stored (the reason is in the log).</summary>
  public static bool Set(string mod, string scheme, string? text) => M("Set")?.Invoke(null, new object?[] { mod, scheme, text }) is true;

  /// <summary>Whether your on/off row is on for a scheme.</summary>
  public static bool IsOn(string mod, string scheme) => M("IsOn")?.Invoke(null, new object[] { mod, scheme }) is true;

  /// <summary>The player's saved scheme the Painter shows, or null.</summary>
  public static string? Current => Api?.GetProperty("Current")?.GetValue(null) as string;

  /// <summary>An on/off row in the Painter's Studio panel (Mods section) for the scheme on show.</summary>
  public static void AddToggle(string mod, string label) => M("AddToggle")?.Invoke(null, new object[] { mod, label });

  /// <summary>Called with the scheme id whenever your text for a scheme changes (your row clicked, a code redeemed, Set).</summary>
  public static void OnChanged(string mod, Action<string> changed) => M("OnChanged")?.Invoke(null, new object[] { mod, changed });

  /// <summary>The scheme id of the army in a battle slot (a unit's EntityInfoActor.BattleSlotId, or its ToString()).</summary>
  public static string? SchemeOfSlot(object battleSlotId) => M("SchemeOfSlot")?.Invoke(null, new[] { battleSlotId }) as string;

  /// <summary>The battle's armies: "slot|faction|ai or player|scheme id" each.</summary>
  public static string[] BattleArmies() => M("BattleArmies")?.Invoke(null, null) as string[] ?? Array.Empty<string>();

  /// <summary>Called once a battle's armies and schemes are known, before it loads.</summary>
  public static void OnBattle(Action ready) => M("OnBattle")?.Invoke(null, new object[] { ready });
}
