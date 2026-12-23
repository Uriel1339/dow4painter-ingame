using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

namespace DoW4Painter.Freehand;

/// <summary>
/// Freehand painting in the Army Painter (ships next to the DoW4 Painter mod, to be merged into it): a brush paints on
/// the model on show. The paint is a set of masks in the model's texture space (UV), one per colour, drawn over the
/// Painter's own bake before the game's dilation, mipmaps and compression (BakeHook, Overlay). Paint is stored per
/// scheme and model in BepInEx/config/DoW4Painter.Freehand/paint and shows on the player's units in local single-player
/// battles (BattlePaint). Nothing here reaches the simulation or other players.
/// </summary>
[BepInPlugin(Guid, "DoW4 Painter Freehand", Version)]
public class Plugin : BasePlugin
{
  public const string Guid = "com.uriel1339.dow4painter.freehand";
  public const string Version = "0.8.0";

  internal static ManualLogSource Logger = null!;
  internal static Settings Cfg = null!;
  /// <summary>Texels per side for new paint: the dev bridge's "masksize" for the session, else the config's.</summary>
  internal static int? PaintSizeOverride;
  internal static int PaintSize => PaintSizeOverride ?? Math.Clamp(Cfg.MaskSize.Value, 256, 4096);
  internal static string Folder => Path.Combine(Paths.ConfigPath, "DoW4Painter.Freehand");

  public override void Load()
  {
    Logger = Log;
    Cfg = new Settings(Config);
    Fonts.Log = s => Logger.LogWarning(s);
    // Paint from an edit the game never saved (it crashed or closed mid-edit) goes back first, even with Freehand off:
    // scheme codes read the paint folder.
    EditGuard.Recover();
    Perf.PublishSettings();
    if (!Cfg.Enabled.Value)
    {
      // Off: no hooks at all, so other tests run on an unmodified game.
      Logger.LogInfo("Freehand is off ([General] Enabled = false).");
      return;
    }
    ClassInjector.RegisterTypeInIl2Cpp<Driver>();
    var harmony = new Harmony(Guid);
    // Battle paint off (the default until it is checked by eye): its hooks aren't patched at all.
    var hooks = new List<Type> { typeof(GameHooks), typeof(BakeHook), typeof(InputBlock) };
    if (Cfg.BattlePaint.Value)
    {
      hooks.Add(typeof(BattlePaint));
    }
    foreach (var t in hooks)
    {
      try
      {
        harmony.PatchAll(t);
      }
      catch (Exception e)
      {
        Logger.LogWarning($"Hooks {t.Name} unavailable: {e.Message}");
      }
    }
    AddComponent<Driver>();
    Logger.LogInfo($"DoW4 Painter Freehand {Version} loaded. Brush key 0x{Cfg.ToggleVk.Value:X2}.");
  }
}

/// <summary>BepInEx/config/com.uriel1339.dow4painter.freehand.cfg</summary>
internal sealed class Settings
{
  internal readonly ConfigEntry<bool> Enabled;
  internal readonly ConfigEntry<int> ToggleVk;
  internal readonly ConfigEntry<float> Size;
  internal readonly ConfigEntry<float> Opacity;
  internal readonly ConfigEntry<float> Hardness;
  internal readonly ConfigEntry<string> PenUp, PenDown, PenReset;
  internal readonly ConfigEntry<bool> PenLog;
  internal readonly ConfigEntry<string> Colors;
  internal readonly ConfigEntry<int> MaskSize;
  internal readonly ConfigEntry<int> TextPaintSize;
  internal readonly ConfigEntry<int> UvChannel;
  internal readonly ConfigEntry<string> Channel;
  internal readonly ConfigEntry<bool> AutoSave;
  internal readonly ConfigEntry<float> RebakesPerSecond;
  internal readonly ConfigEntry<bool> PartBakes;
  internal readonly ConfigEntry<string> Rebake;
  internal readonly ConfigEntry<bool> Hud;
  internal readonly ConfigEntry<bool> Folded;
  internal readonly ConfigEntry<string> HudMode;
  internal readonly ConfigEntry<bool> DevBridge;
  internal readonly ConfigEntry<bool> BattlePaint;
  internal readonly ConfigEntry<bool> BattleAi;
  internal readonly ConfigEntry<bool> DecalsOnTop;
  internal readonly ConfigEntry<bool> TextBlocksKeys;

  // DoW4 MCM (in-game settings menu, Nexus mod 32) reads these: ranges show as sliders, "Advanced" starts a setting
  // collapsed, RequiresRestart says the game must restart for a change (as in the In-Game plugin, Dec 11).
  const string Adv = "Advanced";
  const string Restart = "DoW4.MCM.RequiresRestart";

  static ConfigDescription D(string text, AcceptableValueBase? values = null, params object[] tags) => new(text, values, tags);

  internal Settings(ConfigFile c)
  {
    Enabled = c.Bind("General", "Enabled", true, D("Freehand painting in the Army Painter. false: the mod does nothing (no hooks).", null, Restart));
    ToggleVk = c.Bind("Brush", "ToggleKey", 0x79, "Windows virtual-key code that turns the brush on and off in the Painter (0x79 = F10).");
    Size = c.Bind("Brush", "Size", 24f, D("Brush radius in screen pixels at the start ([ and ] change it).", new AcceptableValueRange<float>(2f, 300f)));
    Opacity = c.Bind("Brush", "Opacity", 1f, D("Brush opacity at the start, 0.05 to 1 (- and = change it).", new AcceptableValueRange<float>(0.05f, 1f)));
    Hardness = c.Bind("Brush", "Hardness", 0.6f, D("Share of the brush radius at full strength before the soft edge, 0 to 1.", new AcceptableValueRange<float>(0f, 1f)));
    const string penNames = "Names: Back, Forward, Middle, Right (mouse buttons; tablet drivers often send pen buttons as these), Pen1 to Pen4 (the pen's barrel buttons), Eraser (the pen's eraser end); several with commas, empty = none.";
    PenUp = c.Bind("Pen", "UpButtons", "Forward, Pen2", "Buttons that raise the brush value: with Ctrl the size, with Alt the opacity, with Shift the hardness. " + penNames);
    PenDown = c.Bind("Pen", "DownButtons", "Back, Pen1", "Buttons that lower it (same modifiers). " + penNames);
    PenReset = c.Bind("Pen", "ResetButtons", "Pen3", "Buttons that put the value back to the start value above: with Ctrl the size, Alt the opacity, Shift the hardness, alone all three (so a mouse button here resets on a plain click too). " + penNames);
    PenLog = c.Bind("Pen", "LogButtons", true, "Write each press of these buttons while the brush is on to the BepInEx log (which name your button has; at most 60 lines a session).");
    Colors = c.Bind("Brush", "Colors",
      "Red=#9A1115,Blue=#0D407F,Yellow=#DDA20B,Green=#2E6B2A,Black=#141414,White=#EDEDE6,Silver=#8E9497,Gold=#B4892B",
      "The recent colours at the start (keys 1 to 8 while the brush is on): Name=#RRGGBB, comma separated.");
    Hud = c.Bind("Brush", "Panel", true, "Show the brush bar, the colour picker and the brush ring while the Painter is open.");
    Folded = c.Bind("Brush", "Folded", false, "The brush bar folded to a small Freehand tab (its - button; the tab or F10 unfolds it).");
    // Basic for new installs (Andreas, Dec 16: the bar was "WAAAY too huge"); the bar's Mode button switches.
    HudMode = c.Bind("Hud", "Mode", "Basic", D("The brush bar. Basic: colours, Pick, Eraser, Fill, Text, Undo, Redo, size, opacity, Stay in part, Mirror (two rows). Advanced: also techniques, varnish, weathering, metal, sheen, hardness, flow, Protect, primer, decals, Steady, Paints, Painter style, Hide paint, Clear unit. Every key works in both.", new AcceptableValueList<string>("Basic", "Advanced")));
    MaskSize = c.Bind("Paint", "MaskSize", 2048, D("Paint resolution per model (texels per side, 256 to 4096). Saved paint keeps the size it was made at.", new AcceptableValueList<int>(256, 512, 1024, 2048, 4096)));
    // Andreas, Dec 16: stamped text was "super pixely". The game's texture is 4096 texels across; 2048 paint gives half.
    TextPaintSize = c.Bind("Paint", "TextPaintSize", 4096, D("Lettering needs finer paint: the first Text stamp on a model whose paint is coarser makes that model's paint this fine (texels per side; its earlier strokes can't be undone after that). 4096 matches the game's own texture; each colour on such a model then takes 16 MB of memory instead of 4. Set it to MaskSize to keep the paint as it is.", new AcceptableValueList<int>(256, 512, 1024, 2048, 4096)));
    AutoSave = c.Bind("Paint", "AutoSave", true, "Save the paint to disk after every stroke.");
    RebakesPerSecond = c.Bind("Paint", "RebakesPerSecond", 10f, D("Most re-bakes per second while a stroke is painted (one more when it ends).", new AcceptableValueRange<float>(1f, 30f), Adv));
    PartBakes = c.Bind("Paint", "PartBakes", true, "On units of 4 or more parts (big vehicles, God Machines' Warlord Titan), only the parts under the brush bake again while a stroke is painted, and only the painted parts when it ends.");
    BattlePaint = c.Bind("Battle", "Paint", true, "Show your paint on your units in single-player skirmish battles (multiplayer only with DoW4 Painter's [Multiplayer] Painter on). Battles use each unit's far-view model with its own texture layout: the paint is carried over through the surface (LodMap).");
    DecalsOnTop = c.Bind("Paint", "DecalsOnTop", true, "Decals go over your paint, as transfers go on after painting. false: the paint covers decals too, to paint over or around them by hand.");
    BattleAi = c.Bind("Battle", "AiArmies", false, "Also on AI armies that use one of your painted schemes.");
    TextBlocksKeys = c.Bind("Text", "BlockGameKeys", true, D("While the Text tool's box has the keyboard, the game's keyboard input (camera keys, hotkeys, Esc) is switched off; it comes back when the box lets go and every key is up.", null, Adv));
    DevBridge = c.Bind("Dev", "Bridge", false, D("For testing: run commands from BepInEx/config/DoW4Painter.Freehand/dev-cmd.txt (see DevBridge.cs).", null, Adv, Restart));
    UvChannel = c.Bind("Dev", "UvChannel", 0, D("Mesh UV channel the hit test reads (0 = uv0, the one the Painter's bake uses).", new AcceptableValueRange<int>(0, 7), Adv));
    Channel = c.Bind("Dev", "MaskChannel", "RGBA", D("Phase 0 only (route layer): how the mask texture holds coverage: RGBA, R, G, B, A, R8 or A8.", null, Adv));
    Rebake = c.Bind("Dev", "RebakeWay", "dirty", D("How the model is re-baked after a stroke: dirty (ArmyPainterSceneManager.SetBakerDirty, next frame), direct, refresh, preview, apply, base, load.", null, Adv));
  }
}
