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
  public const string Version = "0.4.3";

  internal static ManualLogSource Logger = null!;
  internal static Settings Cfg = null!;
  internal static string Folder => Path.Combine(Paths.ConfigPath, "DoW4Painter.Freehand");

  public override void Load()
  {
    Logger = Log;
    Cfg = new Settings(Config);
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
  internal readonly ConfigEntry<string> Colors;
  internal readonly ConfigEntry<int> MaskSize;
  internal readonly ConfigEntry<int> UvChannel;
  internal readonly ConfigEntry<string> Channel;
  internal readonly ConfigEntry<bool> AutoSave;
  internal readonly ConfigEntry<float> RebakesPerSecond;
  internal readonly ConfigEntry<bool> PartBakes;
  internal readonly ConfigEntry<string> Rebake;
  internal readonly ConfigEntry<bool> Hud;
  internal readonly ConfigEntry<bool> Folded;
  internal readonly ConfigEntry<bool> DevBridge;
  internal readonly ConfigEntry<bool> BattlePaint;
  internal readonly ConfigEntry<bool> BattleAi;
  internal readonly ConfigEntry<bool> DecalsOnTop;

  internal Settings(ConfigFile c)
  {
    Enabled = c.Bind("General", "Enabled", true, "Freehand painting in the Army Painter. false: the mod does nothing (no hooks).");
    ToggleVk = c.Bind("Brush", "ToggleKey", 0x79, "Windows virtual-key code that turns the brush on and off in the Painter (0x79 = F10).");
    Size = c.Bind("Brush", "Size", 24f, "Brush radius in screen pixels at the start ([ and ] change it).");
    Opacity = c.Bind("Brush", "Opacity", 1f, "Brush opacity at the start, 0.05 to 1 (- and = change it).");
    Hardness = c.Bind("Brush", "Hardness", 0.6f, "Share of the brush radius at full strength before the soft edge, 0 to 1.");
    Colors = c.Bind("Brush", "Colors",
      "Red=#9A1115,Blue=#0D407F,Yellow=#DDA20B,Green=#2E6B2A,Black=#141414,White=#EDEDE6,Silver=#8E9497,Gold=#B4892B",
      "The recent colours at the start (keys 1 to 8 while the brush is on): Name=#RRGGBB, comma separated.");
    Hud = c.Bind("Brush", "Panel", true, "Show the brush bar, the colour picker and the brush ring while the Painter is open.");
    Folded = c.Bind("Brush", "Folded", false, "The brush bar folded to a small Freehand tab (its - button; the tab or F10 unfolds it).");
    MaskSize = c.Bind("Paint", "MaskSize", 2048, "Paint resolution per model (texels per side, 256 to 4096). Saved paint keeps the size it was made at.");
    AutoSave = c.Bind("Paint", "AutoSave", true, "Save the paint to disk after every stroke.");
    RebakesPerSecond = c.Bind("Paint", "RebakesPerSecond", 10f, "Most re-bakes per second while a stroke is painted (one more when it ends).");
    PartBakes = c.Bind("Paint", "PartBakes", true, "On units of 4 or more parts (big vehicles, God Machines' Warlord Titan), only the parts under the brush bake again while a stroke is painted; the whole unit when it ends.");
    BattlePaint = c.Bind("Battle", "Paint", true, "Show your paint on your units in single-player skirmish battles (never in multiplayer). Battles use each unit's far-view model with its own texture layout: the paint is carried over through the surface (LodMap).");
    DecalsOnTop = c.Bind("Paint", "DecalsOnTop", true, "Decals go over your paint, as transfers go on after painting. false: the paint covers decals too, to paint over or around them by hand.");
    BattleAi = c.Bind("Battle", "AiArmies", false, "Also on AI armies that use one of your painted schemes.");
    DevBridge = c.Bind("Dev", "Bridge", false, "For testing: run commands from BepInEx/config/DoW4Painter.Freehand/dev-cmd.txt (see DevBridge.cs).");
    UvChannel = c.Bind("Dev", "UvChannel", 0, "Mesh UV channel the hit test reads (0 = uv0, the one the Painter's bake uses).");
    Channel = c.Bind("Dev", "MaskChannel", "RGBA", "Phase 0 only (route layer): how the mask texture holds coverage: RGBA, R, G, B, A, R8 or A8.");
    Rebake = c.Bind("Dev", "RebakeWay", "dirty", "How the model is re-baked after a stroke: dirty (ArmyPainterSceneManager.SetBakerDirty, next frame), direct, refresh, preview, apply, base, load.");
  }
}
