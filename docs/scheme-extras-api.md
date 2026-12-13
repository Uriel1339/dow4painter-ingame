# DoW4 Painter: per-scheme settings for other mods (SchemeExtras API v1)

DoW4 Painter can keep your mod's settings with an Army Painter scheme. When a player creates a scheme code, the settings go up to dow4painter.com along with it. When someone with the Painter redeems that code, the settings arrive on their copy of the scheme. Neither mod needs the other: without the Painter, your mod runs exactly as it does now.

This is a prototype. Please tell us what's missing.

**Availability:** the API ships in the next DoW4 Painter release after 0.8.0. Until then, Andreas can send you a test build of the Painter.

## What the player sees

The Painter's Studio panel gets a **Mods** section with one row per mod that asked for one (e.g. "Red beams: off"). Clicking a row flips the switch for the scheme on show. Switches only work on the player's own saved schemes. On a game scheme or an unsaved one, the row reads "your saved schemes only".

## Using it from your plugin

1. Add a soft dependency, so the Painter loads first when it is installed:
   ```csharp
   [BepInDependency("com.dow4painter.ingame", BepInDependency.DependencyFlags.SoftDependency)]
   ```
2. Copy the `PainterExtras` class (below, under "Copy this class") into your mod. It calls the API by reflection, so you don't reference the Painter's DLL.
3. In `Load()`:
   ```csharp
   if (PainterExtras.Ready)
   {
     PainterExtras.AddToggle(MyGuid, "Red beams");
     PainterExtras.OnChanged(MyGuid, scheme => Refresh(scheme));
   }
   ```
4. Wherever you need the setting: `PainterExtras.IsOn(MyGuid, schemeId)` for a switch, or `PainterExtras.Get(MyGuid, schemeId)` for your own text.

Call everything from the game's main thread.

## API

| Member | Does |
|---|---|
| `int ApiVersion` | `1`. It changes only when a member changes or goes away. |
| `string? Get(mod, scheme)` | Returns your text for a scheme, or null. |
| `bool Set(mod, scheme, text)` | Stores your text (null or "" removes it). Returns false when the text is refused; the reason goes to the BepInEx log. |
| `bool IsOn(mod, scheme)` | True when your text is `"1"`, which is what a toggle row stores for on. |
| `void AddToggle(mod, label)` | Adds an on/off row to the Studio panel. Labels are cut at 40 characters. |
| `void OnChanged(mod, Action<string>)` | Your callback gets the scheme id whenever your text changes: a row click, `Set`, a redeemed code, or a scheme copy. |
| `string? Current` | The id of the player's saved scheme the Painter is showing, or null. |
| `void OnBattle(Action)` | Your callback runs once a single-player battle's armies and schemes are known, while the battle loads. |
| `string[] BattleArmies()` | The battle's armies, one line each: `slot|faction|player or ai|scheme id`. |
| `string? SchemeOfSlot(object battleSlotId)` | The scheme id of the army in a battle slot: pass the slot's `BattleSlotId` (or its number), e.g. from a unit's `KingArt.BattleLib.Actors.EntityInfoActor.BattleSlotId`. |

Limits:
- The mod id is your plugin GUID: letters, digits, `_` `.` `-`, at most 64 characters.
- Each text is at most 4,096 bytes.
- A scheme holds at most 16 mods.

Anything beyond on/off (a colour, a beam width, several values) goes into your text in whatever format you like. JSON is a good choice. Only your mod reads it.

Treat the text as untrusted input: a redeemed code brings text another player's PC wrote. Parse it defensively (catch parse errors, clamp numbers to sane ranges, ignore unknown fields) and never execute it or use it as a file path.

## Where the data lives

- On the player's PC: `BepInEx/config/DoW4Painter/mod-extras.json`, keyed by scheme id. A scheme deleted in the game loses its entries at the next start.
- On dow4painter.com:
  - Creating a scheme code uploads every mod's text for that scheme to `POST /wp-json/dow4/v1/extras` with kind `mods`, data `{ "your.guid": "text" }`. This happens only while the Painter's `ShareDecals` setting is on, which is the default.
  - `GET /wp-json/dow4/v1/extras/<code>` returns them under `mods.data`.
  - Only the install that created a code can change what is stored under it.
- Without DoW4 Painter: your mod can store its data with a code on the site itself, see `site-mod-api.md`.

## In battle

The Painter works out which scheme each army in a single-player battle wears, so you don't have to:
- It reads the loading manager's current battle setup (`LoadingManager.SetupBattleSlots` doesn't run for a skirmish).
- The player is the game's default player slot. Its scheme is the one chosen in the lobby, or else the army's active scheme in the Army Painter.
- An AI slot without a chosen scheme wears the game's default for its army and is reported with an empty scheme id.
- Map objects (Neutral, Destructibles) are left out.

Tested in a skirmish (Space Marines against Orks) with Red Beams 2.9.2 installed. The sample's `OnBattle` callback logged `slot 1 (SpaceMarine, player) scheme JtdIFKWzOkcP94D3giGDA: red beams ON` and `slot 2 (Ork, ai) scheme : red beams off`.

Multiplayer battles are left alone on purpose. The scheme id is the file name of the scheme under `Documents/DawnOfWar4/Schemes/<id>.scheme`, so settings only exist on the PC that has the scheme.

## Copy this class

```csharp
using System.Reflection;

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
```

## Full example

A complete plugin with a "Red beams" switch. Drop its DLL into `BepInEx/plugins` next to DoW4 Painter: the Studio panel shows "Red beams", and the BepInEx log prints the switch state whenever it changes.

```csharp
using BepInEx;
using BepInEx.Unity.IL2CPP;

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
```
