using DoW4.Shared;

namespace DoW4Painter.InGame;

/// <summary>
/// The Painter's sections of the shared "Mods in multiplayer" menu (mod/Shared/MultiplayerMenu.cs): [Multiplayer] Painter
/// (its battle features: scheme extras, Freehand's battle paint, building colours, squad looks, roll cages,
/// the anime look, scarab paint) and [Multiplayer] BeamColours (the built-in Beam Colours, only while it runs here). Both
/// off by default. The guards read them here; a yes in a multiplayer battle goes into the crash notes, and a session that
/// ended unexpectedly after one turns that switch off for the next session (Session.SwitchSafe).
/// Schemes packed for other players: [Multiplayer] Decals, a switch of its own and ON by default (Andreas, Dec 26: "default
/// on - let ppl turn it off manually"). On, they go out as the game packs them, decal places included; off, without the
/// mod's decal changes (StudioDecalStore: Packed, FullPack). A new key, so a config from before gets the new default once
/// and a later off stays. Outside private lobbies DecalNotice says so. Everything else the mod adds stays on this PC.
/// </summary>
internal static class MultiplayerSwitch
{
  internal const string PainterName = "Painter";
  internal const string BeamsName = "Beam Colours";

  /// <summary>DecalNotice's text (multiplayer screens outside private lobbies).</summary>
  internal const string DecalNoticeText = "Other players see the decals you moved. The game's makers haven't said whether that is allowed. "
    + "To turn it off: Settings > Game > Multiplayer & Co-op, before you join a lobby.";

  /// <summary>[Multiplayer] Painter for the guards, asked only in a multiplayer battle (or the dev "pretend").</summary>
  internal static bool Painter => Use(Plugin.Cfg.MultiplayerPainter.Value, PainterName);

  /// <summary>[Multiplayer] Decals: schemes go to other players with their decal places, as without the mod. Packing a
  /// scheme asks it in single player too.</summary>
  internal static bool DecalsOn => Plugin.Cfg.MultiplayerDecals.Value;

  /// <summary>[Multiplayer] Painter is on and not held back after a crash, without a crash note.</summary>
  internal static bool PainterOn => Plugin.Cfg.MultiplayerPainter.Value && !Session.SwitchSafe(PainterName);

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
      "DoW4 Painter in battles: scheme extras, Freehand paint, building colours, squad looks, roll cages, the anime look and "
      + "scarab paint. Only you see these. Moved decals have their own box. "
      + "Switch it on before you join a lobby. Untested in real multiplayer games.",
      () => c.Value, v => c.Value = v, () => PainterOn, () => Painter,
      () => c.Value && Session.SwitchSafe(PainterName) ? MultiplayerMenu.SafeNote : "");
  }

  /// <summary>Moved decals for other players: on by default, so no confirm pop-up and none of the menu's "only you see it".</summary>
  internal static void AddDecals()
  {
    var c = Plugin.Cfg.MultiplayerDecals;
    MultiplayerMenu.Add(Plugin.Logger, "decals", 5, "Moved decals",
      "Decals you moved, resized or added in the Painter. On: other players see them too, as they do without the mod. "
      + "Off: nobody sees them in multiplayer, you included; your units carry the game's own places. "
      + "The game's makers haven't said whether moved decals are allowed. Choose before you join a lobby."
      // No decal hooks this session (after a multiplayer crash, or [Studio features] Decals off): the game packs alone.
      + (Plugin.DecalsOn ? "" : "\n\nThe mod's decal tools are off this session, so the game sends your schemes as they were saved, whatever this box says."),
      () => c.Value, v => c.Value = v, () => DecalsOn, () => DecalsOn, () => "",
      name: "Other players see your moved decals", warning: "", ask: false);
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
