using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

[assembly: System.Reflection.AssemblyMetadata("Author", "Uriel1339 (dow4painter.com)")]

namespace DoW4Painter.InGame;

/// <summary>
/// DoW4 Painter inside Dawn of War IV's Army Painter: a "DoW4Painter.com" tab next to Basic / Advanced opens the
/// site in a browser panel (WebView2) to browse schemes and upload your own. A code picked on the site goes straight
/// into the game's Redeem box; a code you create in the game opens Upload with it filled in.
/// Works only while the Painter's scheme sharing module is open: nothing runs in battles or multiplayer.
/// 0.15.2 (Dec 22): no auto-update. Nexus Mods allows no files that connect to the internet unless the mod needs them, and
/// an auto-updater doesn't count; dow4painter.com (codes, login, the panel) is what the mod is for
/// and stays. RetireUpdater switches off and deletes the updater (DoW4Painter.Updater) of 0.4.0 to 0.15.1 installs.
/// 0.16.0 (Dec 23): Freehand 0.8.0 stencils; Mods in multiplayer rows in the game's Settings (MultiplayerSwitch, Shared/);
/// God Machines 0.1.95 units and paint additions; Armoury pieces on squad looks; the CollectionDelete hook removed.
/// 0.16.1 (Dec 23): patterns show in battles and fresh sessions (PatternPresent: the bake puts a used pattern in its library).
/// </summary>
[BepInPlugin(Guid, "DoW4 Painter In-Game", Version)]
public partial class Plugin : BasePlugin
{
  public const string Guid = "com.dow4painter.ingame";
  public const string Version = "0.19.5";

  internal static ManualLogSource Logger = null!;
  /// <summary>The decal tools this session: the setting, unless safe mode after a crash in multiplayer (Session).</summary>
  internal static bool DecalsOn => Cfg.FeatureDecals.Value && !Session.SafeDecals;
  internal static Settings Cfg = null!;
  internal static BepInEx.Configuration.ConfigFile ConfigFile = null!;
  /// <summary>Folder of this DLL (BepInEx/plugins/DoW4Painter): WebView2Loader.dll lives here.</summary>
  internal static string Folder = "";

  public override void Load()
  {
    Logger = Log;
    var retired = RetireUpdater.Run(Paths.BepInExRootPath);
    if (retired.Count > 0)
    {
      Logger.LogInfo("Old auto-updater retired (updates come from Nexus Mods now): " + string.Join("; ", retired));
    }
    Folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? Paths.PluginPath;
    ConfigFile = Config;
    Cfg = new Settings(Config);
    RollCage.Retire(Config);
    // Crash notes first: the last session's steps are read before this one starts writing its own.
    Session.Start();
    ClassInjector.RegisterTypeInIl2Cpp<Driver>();
    var harmony = new Harmony(Guid);
    if (!Cfg.Bare.Value)
    {
      // The Painter's sections of the shared "Mods in multiplayer" rows (Settings, Game, Multiplayer & Co-op).
      MultiplayerSwitch.AddDecals();
      MultiplayerSwitch.AddPainter();
    }
    if (Cfg.Bare.Value)
    {
      // Dev A/B (performance): only the game-screen hooks (two loading steps) and the per-frame report + bridge.
      harmony.PatchAll(typeof(SchemeExtras.BattleHook));
      Perf.Publish();
      AddComponent<Driver>();
      Logger.LogWarning($"DoW4 Painter In-Game {Version} loaded BARE ([Dev] Bare = true): no features, no hooks.");
      return;
    }
    harmony.PatchAll(typeof(SharingHooks));
    harmony.PatchAll(typeof(SchemeIds));
    try
    {
      harmony.PatchAll(typeof(Palette));
    }
    catch (Exception e)
    {
      // Optional: without it there is no My Palette; the rest of the mod works.
      Logger.LogWarning("Palette hooks unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(DecalNames));
    }
    catch (Exception e)
    {
      // Optional: without it the Painter's decal pictures show no names on hover.
      Logger.LogWarning("Decal name hooks unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(PopUps));
    }
    catch (Exception e)
    {
      // Optional: without it a screenshot run can't answer the game's pop-ups.
      Logger.LogWarning("Pop-up hooks unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(PatternUnlock));
      harmony.PatchAll(typeof(PatternSize));
    }
    catch (Exception e)
    {
      // Optional: without it the style editor keeps its own surface types.
      Logger.LogWarning("Pattern surface hook unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(PatternPresent));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Pattern bake hook unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(PatternSharp));
    }
    catch (Exception e)
    {
      // Optional: without it the patterns bake from their usual textures.
      Logger.LogWarning("Sharp pattern hook unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(ColorLibrary));
    }
    catch (Exception e)
    {
      // Optional: without it the Citadel colours show only in grids built after the Painter opened.
      Logger.LogWarning("Colour hooks unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(SteamOverlay));
    }
    catch (Exception e)
    {
      // Optional: without it, a panel hidden for the Steam overlay stays hidden until the tab or F9.
      Logger.LogWarning("Steam overlay hook unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(SceneBackdrop));
    }
    catch (Exception e)
    {
      // Optional: without it, the Painter keeps its own scene.
      Logger.LogWarning("Backdrop hook unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(Bake));
      harmony.PatchAll(typeof(Studio.Parts));
      if (DecalsOn)
      {
        harmony.PatchAll(typeof(Studio.DecalStore));
        harmony.PatchAll(typeof(Studio.DecalShare));
        harmony.PatchAll(typeof(Studio.DecalFinish));
      }
      harmony.PatchAll(typeof(SchemeExtras.BattleHook));
      harmony.PatchAll(typeof(MaskClean));
      harmony.PatchAll(typeof(Studio.MarkVII));
      harmony.PatchAll(typeof(Units));
      harmony.PatchAll(typeof(AutoParts));
    }
    catch (Exception e)
    {
      // Optional: without it, the Painter bakes at the game's size.
      Logger.LogWarning("Close-up detail hook unavailable: " + e.Message);
    }
    try
    {
      // Discard Changes takes back what the mods keep beside the scheme (decal In/Out, mod extras, Armoury pieces).
      harmony.PatchAll(typeof(Studio.EditWatch));
      harmony.PatchAll(typeof(Studio.History));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Edit watch unavailable (Discard Changes takes back the game's scheme only): " + e.Message);
    }
    try
    {
      // The Armoury's pieces as Painter parts (click, hover, slots): its own hooks, so a game update that breaks one
      // leaves the rest of the Painter's hooks alone. Without the Armoury they do nothing.
      harmony.PatchAll(typeof(Studio.ArmouryPieces));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Armoury piece hooks unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(ArmyColours));
    }
    catch (Exception e)
    {
      // Optional: without it, battles keep the game's choice of schemes.
      Logger.LogWarning("Army colours hooks unavailable: " + e.Message);
    }
    try
    {
      // Squad looks: after Armies in your colours' own RefreshID prefix (Priority.Low).
      harmony.PatchAll(typeof(SquadLooks));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Squad looks hooks unavailable (every model wears its army's scheme): " + e.Message);
    }
    try
    {
      // Roll cages off per scheme (Warsuit, Sentinel): battle units get their copy through these; the Painter's unit
      // gets it from RollCage.Tick without them.
      harmony.PatchAll(typeof(RollCage));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Roll cage hooks unavailable (the cage goes in the Painter only): " + e.Message);
    }
    try
    {
      // A click on a mod panel keeps the parts selected on the model.
      harmony.PatchAll(typeof(PanelClicks));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Panel click hook unavailable (a click on a panel clears the part selection): " + e.Message);
    }
    try
    {
      // Faction mods' copies of the game's units stay out of the Painter's model list.
      harmony.PatchAll(typeof(PackCopies));
    }
    catch (Exception e)
    {
      Logger.LogWarning("Model list hook unavailable (units of faction mods can show up among the game's after a battle): " + e.Message);
    }
    // The loading screen's diary is for testing: without the dev bridge nothing of it is hooked.
    try
    {
      if (Cfg.DevBridge.Value)
      {
        harmony.PatchAll(typeof(LoadSteps));
      }
    }
    catch (Exception e)
    {
      Logger.LogWarning("Load steps unavailable: " + e.Message);
    }
    SeeThrough.Start();
    try
    {
      harmony.PatchAll(typeof(SeeThrough));
    }
    catch (Exception e)
    {
      Logger.LogWarning("See-through hooks unavailable (see-through parts show in the Painter only): " + e.Message);
    }
    if (Cfg.BuildingColours.Value)
    {
      try
      {
        // Building colours per scheme (body and details): after the game sets a building's colours.
        harmony.PatchAll(typeof(BuildingColours));
      }
      catch (Exception e)
      {
        Logger.LogWarning("Building colour hooks unavailable (buildings keep the game's colours): " + e.Message);
      }
    }
    if (Cfg.DevBridge.Value)
    {
      try
      {
        harmony.PatchAll(typeof(SetupProbe));
      }
      catch (Exception e)
      {
        Logger.LogWarning("Probe hooks unavailable: " + e.Message);
      }
    }
    Perf.Publish();
    if (Cfg.PerfSearches.Value)
    {
      try
      {
        Searches.Patch(harmony);
      }
      catch (Exception e)
      {
        Logger.LogWarning("Search trace unavailable: " + e.Message);
      }
    }
    StartBeamColours();
    AddComponent<Driver>();
    // The edge smoothing shader loads in the background long before the Painter's first bake needs it.
    Driver.RunLater(20f, Bake.Preload);
    Logger.LogInfo($"DoW4 Painter In-Game {Version} loaded. Site: {Cfg.Site.Value}");
  }
}

/// <summary>Beam Colours built in (Andreas, Dec 19: "standalone AND baked into the painter mod ... in the painter by
/// default so ppl don't need both"): the shared source in mod/BeamColours. With the standalone DoW4 Beam Colours
/// installed, it runs there and not here.</summary>
public partial class Plugin
{
  static void StartBeamColours()
  {
    if (DoW4.BeamColours.Host.StandaloneInstalled)
    {
      Logger.LogInfo("Beam Colours: the standalone DoW4 Beam Colours is installed and runs them; the built-in copy stays off");
      return;
    }
    DoW4.BeamColours.Host.Logger = Logger;
    DoW4.BeamColours.Host.Enabled = () => Cfg.BeamColours.Value;
    DoW4.BeamColours.Host.Bridge = () => Cfg.BeamBridge.Value;
    DoW4.BeamColours.Host.Version = Version;
    DoW4.BeamColours.Host.Name = "DoW4 Painter";
    DoW4.BeamColours.Host.NecronGlow = () => Cfg.NecronGlow.Value;
    DoW4.BeamColours.Host.PerfId = Perf.Id;
    DoW4.BeamColours.Host.PerfBegin = Perf.Begin;
    DoW4.BeamColours.Host.PerfEnd = Perf.End;
    DoW4.BeamColours.Host.Multiplayer = () => MultiplayerSwitch.Beams;
    if (Cfg.BeamColours.Value)
    {
      MultiplayerSwitch.AddBeams();
    }
    try
    {
      DoW4.BeamColours.Engine.Start(Guid + ".beamcolours");
    }
    catch (Exception e)
    {
      Logger.LogWarning("Beam Colours unavailable: " + e.Message);
    }
  }
}

/// <summary>BepInEx/config/com.dow4painter.ingame.cfg</summary>
internal sealed class Settings
{
  internal readonly ConfigEntry<string> Site;
  internal readonly ConfigEntry<int> HotkeyVk;
  internal readonly ConfigEntry<string> TabAnchor;
  internal readonly ConfigEntry<string> TabSibling;
  internal readonly ConfigEntry<string> TabLabel;
  internal readonly ConfigEntry<string> PanelSide;
  internal readonly ConfigEntry<float> PanelLeft;
  internal readonly ConfigEntry<float> PanelTop;
  internal readonly ConfigEntry<float> PanelWidth;
  internal readonly ConfigEntry<float> PanelHeight;
  internal readonly ConfigEntry<float> ShotRight;
  internal readonly ConfigEntry<float> ShotTop;
  internal readonly ConfigEntry<float> ShotBottom;
  internal readonly ConfigEntry<bool> OpenUploadOnNewCode;
  internal readonly ConfigEntry<bool> AutoRedeem;
  internal readonly ConfigEntry<bool> NativePanel;
  internal readonly ConfigEntry<bool> RunTab;
  internal readonly ConfigEntry<bool> RunCleanup;
  internal readonly ConfigEntry<int> RunMemoryLimitMb;
  internal readonly ConfigEntry<bool> StudioEnabled;
  internal readonly ConfigEntry<bool> WideScreen;
  internal readonly ConfigEntry<float> StudioRight;
  internal readonly ConfigEntry<float> StudioTop;
  internal readonly ConfigEntry<float> StudioWidth;
  internal readonly ConfigEntry<int> MenuSize;
  internal readonly ConfigEntry<int> ParadeMemoryMb;
  internal readonly ConfigEntry<float> CloseUpDetail;
  internal readonly ConfigEntry<bool> SharpBake;
  internal readonly ConfigEntry<string> SharpBakeMaps;
  internal readonly ConfigEntry<bool> BakeMipmaps;
  internal readonly ConfigEntry<bool> CleanGameMasks;
  internal readonly ConfigEntry<bool> SmoothPaintEdges;
  internal readonly ConfigEntry<bool> SharedUndo;
  internal readonly ConfigEntry<bool> UndoSelectedPart;
  internal readonly ConfigEntry<bool> NoBlur;
  internal readonly ConfigEntry<bool> SharpPatterns;
  internal readonly ConfigEntry<bool> DecalRing;
  internal readonly ConfigEntry<bool> DecalArrows;
  internal readonly ConfigEntry<bool> DeselectAfterPaint;
  internal readonly ConfigEntry<bool> StructuresOnBattlefield;
#if DESK
  internal readonly ConfigEntry<bool> Desk;
#endif
  internal readonly ConfigEntry<bool> MoveRemForgePanel;
  internal readonly ConfigEntry<string> StudioOpenSections;
  internal readonly ConfigEntry<string> StudioHiddenSections;
  internal readonly ConfigEntry<bool> FeatureDecals;
  internal readonly ConfigEntry<bool> SafeModeAfterCrash;
  internal readonly ConfigEntry<bool> FeatureRiders;
  internal readonly ConfigEntry<bool> FeatureDropPodDoors;
  internal readonly ConfigEntry<bool> CleanModMasks;
  internal readonly ConfigEntry<string> ModModelNames;
  internal readonly ConfigEntry<bool> TitanFullSize;
  internal readonly ConfigEntry<bool> ExtraUnits;
  internal readonly ConfigEntry<bool> DecalNames;
  internal readonly ConfigEntry<bool> ShareDecals;
  internal readonly ConfigEntry<string> Backdrop;
  internal readonly ConfigEntry<int> FreeCamVk;
  internal readonly ConfigEntry<int> HideUiVk;
  internal readonly ConfigEntry<int> UiOffVk;
  internal readonly ConfigEntry<bool> HideModUi;
  internal readonly ConfigEntry<bool> CitadelColors;
  internal readonly ConfigEntry<bool> CommunityPalette;
  internal readonly ConfigEntry<bool> PatternSurface;
  internal readonly ConfigEntry<bool> DevBridge;
  internal readonly ConfigEntry<bool> PerfReport;
  internal readonly ConfigEntry<bool> PerfSearches;
  internal readonly ConfigEntry<bool> Bare;
  internal readonly ConfigEntry<bool> CampaignOwnScheme;
  internal readonly ConfigEntry<bool> CampaignOtherArmies;
  internal readonly ConfigEntry<bool> AiRandomSchemes;
  internal readonly ConfigEntry<bool> GuardVehicles;
  internal readonly ConfigEntry<float> RimLight;
  internal readonly ConfigEntry<bool> BeamColours;
  internal readonly ConfigEntry<bool> NecronGlow;
  internal readonly ConfigEntry<bool> BuildingColours;
  internal readonly ConfigEntry<bool> BeamBridge;
  internal readonly ConfigEntry<bool> MultiplayerDecals;
  internal readonly ConfigEntry<bool> MultiplayerPainter;
  internal readonly ConfigEntry<bool> MultiplayerBeams;
  internal readonly ConfigEntry<string> BattleAnime;
  internal readonly ConfigEntry<bool> BattleAnimeComic;
  internal readonly ConfigEntry<bool> BattleAnimeRim;
  internal readonly ConfigEntry<bool> SquadLooks;
  internal readonly ConfigEntry<bool> StyleLabel;
  internal readonly ConfigEntry<int> EditStyleVk;
  internal readonly ConfigEntry<bool> StyleCopyKeys;
  internal readonly ConfigEntry<bool> OtherFactionUnits;
  internal readonly ConfigEntry<int> DirtUpVk;
  internal readonly ConfigEntry<int> DirtDownVk;
  internal readonly ConfigEntry<float> AdjustStep;
  internal readonly ConfigEntry<string> DirtLayer;

  // DoW4 MCM (in-game settings menu, Nexus mod 32) reads these tags: "Advanced" starts a setting collapsed,
  // RequiresRestart says the game must restart for a change. Ranges show as sliders there.
  const string Adv = "Advanced";
  const string Restart = "DoW4.MCM.RequiresRestart";

  static ConfigDescription D(string text, AcceptableValueBase? values = null, params object[] tags) => new(text, values, tags);

  static AcceptableValueRange<float> Fraction => new(0f, 1f);

  internal Settings(ConfigFile c)
  {
    Site = c.Bind("Site", "Url", "https://dow4painter.com/", D("DoW4 Painter address.", null, Adv, Restart));
    HotkeyVk = c.Bind("Panel", "HotkeyVirtualKey", 0x78, "Windows virtual-key code that opens and closes the panel in the Painter (0x78 = F9).");
    TabAnchor = c.Bind("Tab", "AnchorLabels", "advanced|erweitert|avancé|avanzado|avanzate|zaawansowany|расширенный",
      D("Text of the Painter tab the DoW4 Painter tab is placed after (any of these, any case).", null, Adv));
    TabSibling = c.Bind("Tab", "SiblingLabels", "basic|einfach|basique|básico|base|podstawowy|базовый",
      D("Text of the Painter tab that sits in the same tab bar (used to find the bar).", null, Adv));
    TabLabel = c.Bind("Tab", "Label", "DoW4Painter.com", D("Label of the tab.", null, Adv));
    PanelSide = c.Bind("Panel", "Side", "Left", D("Left: the panel opens over the Painter's menus. Right: it opens on the right, so the Styles stay in view. The panel's swap button switches it.", new AcceptableValueList<string>("Left", "Right")));
    PanelLeft = c.Bind("Panel", "Left", 0.004f, D("Panel position and size as fractions of the game window (Left is the gap to the window edge, on either side).", Fraction, Adv));
    PanelTop = c.Bind("Panel", "Top", 0.148f, D("The panel's top edge, as a fraction of the game window's height.", Fraction, Adv));
    PanelWidth = c.Bind("Panel", "Width", 0.34f, D("The panel's width, as a fraction of the game window's width.", Fraction, Adv));
    PanelHeight = c.Bind("Panel", "Height", 0.832f, D("The panel's height, as a fraction of the game window's height.", Fraction, Adv));
    ShotRight = c.Bind("Screenshot", "Right", 0.885f, D("Screenshot area for \"Take screenshot from the game\": starts at the panel's right edge, ends at these fractions of the game window (right, top, bottom).", Fraction, Adv));
    ShotTop = c.Bind("Screenshot", "Top", 0.22f, D("The screenshot area's top edge, as a fraction of the game window's height.", Fraction, Adv));
    ShotBottom = c.Bind("Screenshot", "Bottom", 0.94f, D("The screenshot area's bottom edge, as a fraction of the game window's height.", Fraction, Adv));
    RunCleanup = c.Bind("Screenshot", "DeleteRedeemedSchemes", true, D("Screenshot run (site staff): delete the schemes the run redeemed from your Army Painter list once their screenshot is taken. Never schemes you had before the run, never an army's active scheme; the run's last scheme stays.", null, Adv));
    RunMemoryLimitMb = c.Bind("Screenshot", "MemoryLimitMB", 26000, D("Screenshot run (site staff): the page pauses the run when the game uses more memory than this (MB) or the PC's memory is 90% full, so you can restart the game before it runs out.", new AcceptableValueRange<int>(4000, 65536), Adv));
    StudioEnabled = c.Bind("Studio", "Enabled", true, "The Studio on the right of the Painter: free camera, poses, lighting, parade, hide UI.");
    StudioRight = c.Bind("Studio", "Right", 0.995f, D("The Studio panel's right edge, top and width as fractions of the game window.", Fraction, Adv));
    StudioTop = c.Bind("Studio", "Top", 0.27f, D("The Studio panel's top edge, as a fraction of the game window's height.", Fraction, Adv));
    StudioWidth = c.Bind("Studio", "Width", 0.22f, D("The Studio panel's width, as a fraction of the game window's width.", Fraction, Adv));
    MenuSize = c.Bind("Studio", "MenuSize", 100, D("Size of the text, buttons and rows in the mod's panels, in percent. Smaller fits more on screen and leaves long labels more room. Also at the bottom of the Studio panel.", new AcceptableValueRange<int>(60, 100)));
    WideScreen = c.Bind("Studio", "WideScreen", true, "On screens wider than 16:9 the Painter shows the whole unit, as big as on a 16:9 screen. Off: the game's own view, which zooms in and cuts off head and feet.");
    MenuSize.SettingChanged += (_, _) => StudioPanel.MenuSizeChanged();
    Backdrop = c.Bind("Studio", "Backdrop", "Highland", D("The Painter's scene, loaded when the game starts: Highland (the game's), Iceland or Wasteland.", new AcceptableValueList<string>("Highland", "Iceland", "Wasteland"), Restart));
    ShareDecals = c.Bind("Studio", "ShareDecals", true, "Your decal changes and freehand paint go to dow4painter.com with each scheme code you create, and codes you redeem bring theirs (only the decal data, the paint masks and a random key of this install are sent).");
    ExtraUnits = c.Bind("Painter", "ExtraUnits", true, "Units the game has but doesn't list in the Painter: The Lion with the Space Marines, the Canoptek Scarabs with the Necrons, the Astra Militarum (Imperial Guard) as a fifth army with a Cadian army base, and the campaign's Nulpherus-1 (Adeptus Mechanicus) and Alpha Squig (Orks).");
    DecalNames = c.Bind("Painter", "DecalNames", true, "Show decal names: with the mouse on a decal picture in the Painter (its decal grid and the Studio's symbol grid), a label next to the cursor names it, as dow4painter.com's decal guide does (Salamanders Skull, White Scars, Gear Numeral 14). The Decal names button at the bottom of the Studio panel switches it too.");
    CleanModMasks = c.Bind("Studio", "CleanModMasks", true, "Part masks of mod models (not the game's own, e.g. God Machines' Titans): one-texel specks and holes take the part around them when the Painter loads the model, so the selection outline and the paint follow the parts.");
    ModModelNames = c.Bind("Studio", "ModModelNames", "warlord_", "Model names (start of the name, comma-separated) that are mod models even though they're named like the game's (..._LOD0): their part masks are cleaned too. God Machines names its Titans' parts after their unit type (warlord_..._LOD0); every Titan it lists counts without being named here.");
    TitanFullSize = c.Bind("Studio", "TitanFullSize", false, "God Machines' Titans (Warlord, Reaver, Warhound) and its other units at full size in the Painter (true) or smaller, as God Machines shows them (false: Warlord a quarter, Gargant 28 %, Reaver 38 %, Warhound 70 %). Also the Studio's Mods section.");
#if DESK
    Desk = c.Bind("Studio", "CommissionDesk", true, "Commission desk (work in progress, dev builds only). Opened from the Studio panel's Mods section.");
#endif
    StructuresOnBattlefield = c.Bind("Studio", "StructuresOnBattlefield", true, "The Thunderhawk and the Drop Pod stand on the battlefield with the other units. Off: the game's own stage for them, 120 m away in the sky.");
    MoveRemForgePanel = c.Bind("Studio", "MoveRemForgePanel", true, "With Rem-Forge Mark VII installed: its helmet panel moves to the left of the Studio panel while the two would overlap. Off: it stays where Rem-Forge puts it.");
    StudioOpenSections = c.Bind("Studio", "OpenSections", "", D("The Studio sections that are open (by title, comma separated); the panel remembers what you open. Empty: all closed.", null, Adv));
    StudioHiddenSections = c.Bind("Studio", "HiddenSections", "", D("Studio sections you hid with Show sections (by title, comma separated).", null, Adv));
    FeatureDecals = c.Bind("Studio features", "Decals", true, D("The Studio's decal tools and the decal changes they save into schemes. Off (after a restart): no decal hooks at all, your schemes keep the game's own decals (Dan, Dec 10: switches in case the game gets its own version).", null, Restart));
    FeatureRiders = c.Bind("Studio features", "Riders", true, "Riders seated on their bikes and mounts in the Painter. Off: the game's own Painter pose.");
    FeatureDropPodDoors = c.Bind("Studio features", "DropPodDoors", true, "The Drop Pod's doors in the Painter (open or closed with the Studio). Off: the game's own model.");
    DeselectAfterPaint = c.Bind("Studio", "DeselectAfterPaint", true, "After a style paints the selected parts, the selection and its highlight clear, so the paint shows. Off: the parts stay selected for the next style.");
    DecalArrows = c.Bind("Studio", "DecalArrows", true, "Handles on the picked decal while the Studio's Decals section is open: squares move it, bars tilt it, tips stretch it, the dot on the ring turns it (the Arrows button there switches them).");
    DecalRing = c.Bind("Studio", "DecalRing", true, "The gold ring on the picked decal while the Studio's Decals section is open (the Ring button there switches it).");
    CloseUpDetail = c.Bind("Studio", "CloseUpDetail", 1f, D("Texture size of the unit on show in the Painter, times the game's (1 = the game's 4096 x 2048). 2 is an experiment: it bakes at 8192 x 4096 but currently breaks the textures (faceted shading, blotches), so leave it at 1.", new AcceptableValueRange<float>(1f, 2f), Adv));
    // Pixel bleed fixes (research 2026-12-20_pixel-bleed): Painter only, battles and multiplayer keep the game's bake.
    SharpBake = c.Bind("Studio", "SharpBake", true, D("The unit on show in the Painter keeps its painted colours uncompressed at the game's size: no 4 x 4 blocks of mixed colour on lenses, trims and small parts. About 24 MB more graphics memory per model on show (35 MB with BakeMipmaps). Battles keep the game's textures. Turn off on weaker graphics cards; reaches units opened after the change."));
    SharpBakeMaps = c.Bind("Studio", "SharpBakeMaps", "Colour", D("With SharpBake: Colour keeps the colour map uncompressed (+24 MB per model), All also the normal and metal/gloss maps (+72 MB per model).", new AcceptableValueList<string>("Colour", "All"), Adv));
    BakeMipmaps = c.Bind("Studio", "BakeMipmaps", true, D("With SharpBake: mipmaps for the uncompressed Painter maps, so specks and edges don't shimmer when the camera is far from the unit (a third more memory for those maps, +11 MB per model with Colour). Turn off if units in the Painter look dark or blotchy from afar.", null, Adv));
    CleanGameMasks = c.Bind("Studio", "CleanGameMasks", true, D("The game's own part masks are cleaned in the Painter: stray texels, dithered bands and one-texel lines of other materials (the red pixels on a bolt rifle) take the part around them. Each model is cleaned once in the background (about a second, then cached in BepInEx/config/DoW4Painter/mask-cache) and the game's masks come back when the Painter closes. About 24 MB more graphics memory per model on show."));
    NoBlur = c.Bind("Studio", "NoBlur", true, "No blur in the Painter: the game softens everything a little further from the camera, big units included. Off: the game's look, sharp only with the free camera.");
    SharedUndo = c.Bind("Studio", "SharedUndo", true, D("Ctrl+Z steps back and Ctrl+Y (or Ctrl+Shift+Z) forward over every change to the scheme being edited: paint, styles, decals, freehand paint, text and stencils, and Armoury pieces. Off: the game's own Ctrl+Z, which doesn't know the mods' changes, and the freehand brush's own while it is on."));
    UndoSelectedPart = c.Bind("Studio", "UndoSelectedPart", true, D("With parts selected, Ctrl+Z takes back only the last change on those parts, with nothing selected the last change in the whole scheme. Off: Ctrl+Z always steps back over the whole scheme and Ctrl+Alt+Z is for the selected parts."));
    SmoothPaintEdges = c.Bind("Studio", "SmoothPaintEdges", true, D("Smooths the one-texel stairs on the borders between colours of the unit on show in the Painter (needs dow4painter-shaders next to the mod's DLL). A few milliseconds of graphics card time per repaint, no extra memory kept. Works with or without SharpBake, looks best with it."));
    SharpPatterns = c.Bind("Studio", "SharpPatterns", false, D("The mod's patterns (checks, hazard, stripes, dots, diamonds, camo) drawn for the unit on show in the Painter at its texture's own detail, with smooth edges, like Freehand's stencils. Only the picture changes: schemes keep the same pattern names, and battles keep the usual textures. Up to 384 MB of graphics memory while the Painter is open (most units: 16 MB per pattern and size in use)."));
    ParadeMemoryMb = c.Bind("Studio", "ParadeMemoryMB", 0, D("Graphics memory the parade's copies may use, in MB (each copy has full-size textures, about 50 to 250 MB). 0: a quarter of the graphics card's memory.", new AcceptableValueRange<int>(0, 32768), Adv));
    FreeCamVk = c.Bind("Studio", "FreeCameraKey", 0x77, "Virtual-key code that turns the free camera on and off (0x77 = F8).");
    HideUiVk = c.Bind("Studio", "PictureKey", 0x76, "Virtual-key code that saves a picture without the UI to Pictures\\DoW4 Painter (0x76 = F7).");
    UiOffVk = c.Bind("Studio", "UiOffKey", 0x75, "Virtual-key code that turns all UI off and on for taking pictures (0x75 = F6).");
    HideModUi = c.Bind("Studio", "HideModUi", false, "Hides the mods' panels in the Painter: the Studio, DoW4 Painter Freehand's brush bar, the Armoury and Rem-Forge's helmet panel. The eye button right of the Painter's screenshot and animation buttons switches it; it stays as you left it after a restart.");
    // Armies in your colours (ArmyColours).
    BattleAnime = c.Bind("Battle", "AnimeLook", "Off", D("Experimental: the Studio's anime look (bands of light and outlines) in single-player battles. Models: on the units only (some units can miss it, some ground around them gets it). WholePicture: the whole battlefield. Multiplayer: only with [Multiplayer] Painter on. Your screen only.", new AcceptableValueList<string>("Off", "Models", "WholePicture")));
    BattleAnimeComic = c.Bind("Battle", "AnimeComicDots", false, D("With AnimeLook: comic dots in the shadows."));
    BattleAnimeRim = c.Bind("Battle", "AnimeRimLight", false, D("With AnimeLook: a rim of light along the units' outlines."));
    SquadLooks = c.Bind("Battle", "SquadLooks", true, D("Squad looks (the Studio panel's Squad looks section): models of a unit type with looks wear them in single-player battles, in order or at random as the scheme says. Off: every model wears its army's scheme. Multiplayer: only with [Multiplayer] Painter on. Your screen only."));
    RimLight = c.Bind("Battle", "RimLight", 1f, D("Strength of the game's rim light on units (the glow along their edges that makes them look lit from behind): 1 = the game's, 0 = off, up to 2. Applies at once, on your screen only.", new AcceptableValueRange<float>(0f, 2f)));
    BeamColours = c.Bind("Beam Colours", "Enabled", true, D("Weapon effect colours: per army in BepInEx/config/DoW4.BeamColours/colours.json, and per scheme with the Beam colour and Shot colour rows in the Studio panel's Mods section. Single-player battles; multiplayer stays stock unless [Multiplayer] BeamColours is on. Off: no hooks. With the standalone DoW4 Beam Colours installed, that one runs them instead. Takes effect at the next start."));
    NecronGlow = c.Bind("Beam Colours", "NecronGlow", true, D("Necron armies with a beam colour glow in it: buildings (lights, glowing parts, the Monolith's and pylons' glow), the effects their units and buildings make (scarabs, portals, lightning, materialising) and phase and teleport effects. Off: stock green. Single-player battles (multiplayer with [Multiplayer] BeamColours on)."));
    BeamBridge = c.Bind("Beam Colours", "Bridge", false, new ConfigDescription("For testing: run Beam Colours commands from BepInEx/config/DoW4.BeamColours/dev-cmd.txt.", null, "Advanced"));
    // Mods in multiplayer (MultiplayerSwitch, the shared rows in Settings, Game, Multiplayer & Co-op): off by default,
    // moved decals on (Andreas, Dec 26). A key of its own, so old configs start at the new default.
    MultiplayerDecals = c.Bind("Multiplayer", "Decals", true, "Other players see the decals you moved, resized or added in the Painter, as they do without the mod. The game's makers haven't said whether moved decals are allowed. Off: your schemes go out with the game's own decal places, so nobody sees yours in multiplayer, you included. Choose before you join a lobby. Also a tick box in the game's Settings, Game, Multiplayer & Co-op. Works while [Studio features] Decals is on.");
    MultiplayerPainter = c.Bind("Multiplayer", "Painter", false, "At your own risk: the Painter's battle features in multiplayer battles too (scheme extras, Freehand paint, building colours, squad looks, roll cages, the anime look, scarab paint). It may crash the game. Only you see them; moved decals have their own setting (Decals). Switch it on before you join a lobby. Also a tick box in the game's Settings, Game, Multiplayer & Co-op. Off: multiplayer stays stock.");
    MultiplayerBeams = c.Bind("Multiplayer", "BeamColours", false, "At your own risk: the built-in Beam Colours (weapon effect colours, Necron glow) in multiplayer battles too. Only you see it. With the standalone DoW4 Beam Colours installed, its own setting counts instead. Off: multiplayer stays stock.");
    CampaignOwnScheme = c.Bind("Armies", "CampaignOwnScheme", false, "Campaign battles: your army wears your scheme (your active scheme for its faction) instead of the story colours. Also a checkbox on the campaign screens.");
    CampaignOtherArmies = c.Bind("Armies", "CampaignOtherArmies", false, "Campaign battles: armies of the other factions wear your active scheme for their faction too (armies of your own faction keep the story colours). Also a checkbox on the campaign screens.");
    AiRandomSchemes = c.Bind("Armies", "AiRandomSchemes", false, "AI armies with no scheme chosen (skirmish, battles started by other mods such as conquest campaigns, and campaign enemies with CampaignOtherArmies) wear a random one of your schemes for their faction, the same for the whole battle.");
    // Style tools (Studio.StyleTools): off by themselves while Painter Pivots is installed (same keys, its own label).
    StyleLabel = c.Bind("Style tools", "Label", true, "In the Advanced painter, a label at the cursor names the style of the part under it: swatch, name, surface, where it comes from and how many parts use it. Off while Painter Pivots is installed.");
    EditStyleVk = c.Bind("Style tools", "EditKey", 0x46, "Virtual-key code that opens the editor of the style under the cursor (0x46 = F).");
    OtherFactionUnits = c.Bind("Armies", "OtherFactionUnits", false, D("Experimental: units of another faction in your army (e.g. Astra Militarum trained at the Astra Field HQ mod's Space Marine or Mechanicus HQ) drawn in your active scheme for their faction, with paint parts made for their battle models.", null, Adv));
    StyleCopyKeys = c.Bind("Style tools", "CopyPasteKeys", true, "Ctrl+C over a part copies its style; Ctrl+V over another part paints it with that style (that part only); Ctrl+Shift+V gives the style under the cursor the copied values (every part with it).");
    DirtUpVk = c.Bind("Style tools", "DirtUpKey", 0x21, "Virtual-key code that adds dirt to all styles (0x21 = Page Up).");
    DirtDownVk = c.Bind("Style tools", "DirtDownKey", 0x22, "Virtual-key code that takes dirt off all styles (0x22 = Page Down).");
    AdjustStep = c.Bind("Style tools", "Step", 0.1f, D("Change per click or key press in Adjust all styles (0.1 = 10%).", new AcceptableValueRange<float>(0.01f, 1f)));
    DirtLayer = c.Bind("Style tools", "DirtLayer", "Dirt", D("The effect layer the Dirt row moves: its title in the style editor, or its number 1-4.", null, Adv));
    GuardVehicles = c.Bind("Painter", "GuardVehicles", false, D("Experimental: the Imperial Guard's Sentinels, Rogal Dorn and Field Ordnance Battery in the Painter's Astra Militarum list (with ExtraUnits). Off until painting them is verified.", null, Adv));
    CitadelColors = c.Bind("Painter", "CitadelColors", true, "Adds the Citadel paint colours at the end of the Painter's colour list, and the Citadel Palette (a ready-made style per paint) above My Palette.");
    PatternSurface = c.Bind("Painter", "PatternSurface", true, "Adds the game's hidden Pattern surface type (a texture pattern in two colours) to the style editor's surface types. Experimental.");
    CommunityPalette = c.Bind("Painter", "CommunityPalette", true, "Shows the Community Palette (ready-made styles from dow4painter.com) above My Palette.");
    BuildingColours = c.Bind("Painter", "BuildingColours", true, "Building colours per scheme: the Studio panel's Building colours section (shown with a building on display) gives a building's body and details their own colours (Stock: the game's), saved with the scheme and its code. In the Painter and single-player battles; multiplayer stays stock unless [Multiplayer] Painter is on. Off: no rows, buildings keep the game's colours (the hooks go at the next start).");
    SafeModeAfterCrash = c.Bind("Diagnostics", "SafeModeAfterCrash", true, D("After the game closed unexpectedly in multiplayer, the next start runs one session with decals off (as with [Studio features] Decals = false) and notes how it went in LogOutput.log; a [Multiplayer] switch that was on then stays off for that session too. Crash notes (what the last session reached and what Windows recorded) are written either way."));
    PerfReport = c.Bind("Performance", "Report", true, "Writes BepInEx/DoW4Painter-performance.txt (next to LogOutput.log): frame times per game screen (campaign battle, skirmish, menus, Painter) and what the mod's own work costs there. Updated once a minute and after each battle; send it with FPS reports.");
    Bare = c.Bind("Dev", "Bare", false, D("For testing the mod's cost: true loads nothing but the dev bridge and the performance report (no features, no hooks).", null, Adv, Restart));
    PerfSearches = c.Bind("Performance", "TraceSearches", false, D("Also times every scene-wide search (FindObjectsByType, GameObject.Find, ...) of every plugin and the game, and names who asked, in the performance report. Finds a mod that stutters on a timer. Costs a little itself: on only to look for a stutter.", null, Restart));
    DevBridge = c.Bind("Dev", "Bridge", false, D("For testing the mod: run commands from BepInEx/config/DoW4Painter/dev-cmd.txt (see DevBridge.cs).", null, Adv, Restart));
    OpenUploadOnNewCode = c.Bind("Sharing", "OpenUploadOnNewCode", true, "After you create a scheme code, open Upload with it filled in.");
    AutoRedeem = c.Bind("Sharing", "AutoRedeem", false, "Press Redeem automatically after a code from the site is put in the Redeem box.");
    RunTab = c.Bind("Panel", "ScreenshotRunTab", false, D("Site staff: a Screenshot run tab in the native panel (opens the run in the browser panel, where you are logged in as staff).", null, Adv));
    NativePanel = c.Bind("Panel", "Native", true, "true: the tab and F9 open the panel drawn by the game (works in exclusive fullscreen). false: the browser panel (the whole website). The native panel's Website button opens the browser panel either way.");
  }

  internal string Base => Site.Value.TrimEnd('/');
  internal bool OnRight => PanelSide.Value.Trim().Equals("Right", StringComparison.OrdinalIgnoreCase);
  internal string HomeUrl => Base + "/?ingame=1";

  /// <summary>The tab and F9: the native panel or the browser panel.</summary>
  internal void TogglePanel()
  {
    if (NativePanel.Value)
    {
      InGame.NativePanel.Toggle();
    }
    else
    {
      BrowserPanel.Toggle(HomeUrl);
    }
  }

  internal string SteamLoginUrl => Base + "/account/?ingame=1&steam_login=1";
  internal string ShareUrl(string code) => Base + "/share/?ingame=1&code=" + Uri.EscapeDataString(code);
}
