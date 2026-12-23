using DoW4.Shared;

namespace DoW4Painter.InGame;

/// <summary>
/// The Painter's sections of the shared "Mods in multiplayer" menu (mod/Shared/MultiplayerMenu.cs): [Multiplayer] Painter
/// (its battle features: scheme extras, its decals, Freehand's battle paint, building colours, squad looks, roll cages,
/// the anime look, scarab paint) and [Multiplayer] BeamColours (the built-in Beam Colours, only while it runs here). Both
/// off by default. The guards read them here; a yes in a multiplayer battle goes into the crash notes, and a session that
/// ended unexpectedly after one turns that switch off for the next session (Session.SwitchSafe).
/// Schemes packed for other players stay stripped of the mod's data whatever these say (StudioDecalStore: Packed, _foreign).
/// </summary>
internal static class MultiplayerSwitch
{
  internal const string PainterName = "Painter";
  internal const string BeamsName = "Beam Colours";

  /// <summary>[Multiplayer] Painter for the guards, asked only in a multiplayer battle (or the dev "pretend").</summary>
  internal static bool Painter => Use(Plugin.Cfg.MultiplayerPainter.Value, PainterName);

  /// <summary>[Multiplayer] BeamColours for the built-in Beam Colours (Host.Multiplayer), asked only in a multiplayer battle.</summary>
  internal static bool Beams => Use(Plugin.Cfg.MultiplayerBeams.Value, BeamsName);

  static bool Use(bool setting, string name)
  {
    if (!setting || Session.SwitchSafe(name))
    {
      return false;
    }
    Session.MarkOnce("mpswitch " + name, "multiplayer switch on: " + name);
    return true;
  }

  internal static void AddPainter()
  {
    var c = Plugin.Cfg.MultiplayerPainter;
    MultiplayerMenu.Add(Plugin.Logger, "painter", 10, "Painter",
      "DoW4 Painter in battles: scheme extras, its decals, Freehand paint, building colours, squad looks, roll cages, the anime look and "
      + "scarab paint. Your schemes reach other players stripped of all of it, as always. Untested in real multiplayer games.",
      () => c.Value, v => c.Value = v, () => c.Value && !Session.SwitchSafe(PainterName), () => Painter,
      () => c.Value && Session.SwitchSafe(PainterName) ? MultiplayerMenu.SafeNote : "");
  }

  /// <summary>Only while the built-in Beam Colours runs (the standalone DoW4 Beam Colours adds its own section).</summary>
  internal static void AddBeams()
  {
    var c = Plugin.Cfg.MultiplayerBeams;
    MultiplayerMenu.Add(Plugin.Logger, "beams", 20, "Beam Effects",
      "Beam Colours, built into DoW4 Painter: weapon effect colours and the Necron glow. Colours per scheme also need the Painter section.",
      () => c.Value, v => c.Value = v, () => c.Value && !Session.SwitchSafe(BeamsName), () => Beams,
      () => c.Value && Session.SwitchSafe(BeamsName) ? MultiplayerMenu.SafeNote : "");
  }
}
