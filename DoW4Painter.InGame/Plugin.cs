using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

namespace DoW4Painter.InGame;

/// <summary>
/// DoW4 Painter inside Dawn of War IV's Army Painter: a "DoW4Painter.com" tab next to Basic / Advanced opens the
/// site in a browser panel (WebView2) to browse schemes and upload your own. A code picked on the site goes straight
/// into the game's Redeem box; a code you create in the game opens Upload with it filled in.
/// Works only while the Painter's scheme sharing module is open: nothing runs in battles or multiplayer.
/// </summary>
[BepInPlugin(Guid, "DoW4 Painter In-Game", Version)]
public class Plugin : BasePlugin
{
  public const string Guid = "com.dow4painter.ingame";
  public const string Version = "0.8.0";

  internal static ManualLogSource Logger = null!;
  internal static Settings Cfg = null!;
  /// <summary>Folder of this DLL (BepInEx/plugins/DoW4Painter): WebView2Loader.dll lives here.</summary>
  internal static string Folder = "";

  public override void Load()
  {
    Logger = Log;
    Folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? Paths.PluginPath;
    Cfg = new Settings(Config);
    ClassInjector.RegisterTypeInIl2Cpp<Driver>();
    var harmony = new Harmony(Guid);
    harmony.PatchAll(typeof(SharingHooks));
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
      harmony.PatchAll(typeof(Studio.DecalStore));
      harmony.PatchAll(typeof(Studio.DecalShare));
      harmony.PatchAll(typeof(MaskClean));
    }
    catch (Exception e)
    {
      // Optional: without it, the Painter bakes at the game's size.
      Logger.LogWarning("Close-up detail hook unavailable: " + e.Message);
    }
    try
    {
      harmony.PatchAll(typeof(AiSchemes));
    }
    catch (Exception e)
    {
      // Optional: without it, skirmish AI armies keep the game's colours.
      Logger.LogWarning("AI scheme hooks unavailable: " + e.Message);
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
    AddComponent<Driver>();
    Logger.LogInfo($"DoW4 Painter In-Game {Version} loaded. Site: {Cfg.Site.Value}");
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
  internal readonly ConfigEntry<float> StudioRight;
  internal readonly ConfigEntry<float> StudioTop;
  internal readonly ConfigEntry<float> StudioWidth;
  internal readonly ConfigEntry<int> ParadeMemoryMb;
  internal readonly ConfigEntry<float> CloseUpDetail;
  internal readonly ConfigEntry<bool> DecalRing;
  internal readonly ConfigEntry<bool> CleanModMasks;
  internal readonly ConfigEntry<bool> ShareDecals;
  internal readonly ConfigEntry<string> Backdrop;
  internal readonly ConfigEntry<int> FreeCamVk;
  internal readonly ConfigEntry<int> HideUiVk;
  internal readonly ConfigEntry<int> UiOffVk;
  internal readonly ConfigEntry<bool> CitadelColors;
  internal readonly ConfigEntry<bool> CommunityPalette;
  internal readonly ConfigEntry<bool> PatternSurface;
  internal readonly ConfigEntry<bool> DevBridge;

  internal Settings(ConfigFile c)
  {
    Site = c.Bind("Site", "Url", "https://dow4painter.com/", "DoW4 Painter address.");
    HotkeyVk = c.Bind("Panel", "HotkeyVirtualKey", 0x78, "Windows virtual-key code that opens and closes the panel in the Painter (0x78 = F9).");
    TabAnchor = c.Bind("Tab", "AnchorLabels", "advanced|erweitert|avancé|avanzado|avanzate|zaawansowany|расширенный",
      "Text of the Painter tab the DoW4 Painter tab is placed after (any of these, any case).");
    TabSibling = c.Bind("Tab", "SiblingLabels", "basic|einfach|basique|básico|base|podstawowy|базовый",
      "Text of the Painter tab that sits in the same tab bar (used to find the bar).");
    TabLabel = c.Bind("Tab", "Label", "DoW4Painter.com", "Label of the tab.");
    PanelSide = c.Bind("Panel", "Side", "Left", "Left: the panel opens over the Painter's menus. Right: it opens on the right, so the Styles stay in view. The panel's swap button switches it.");
    PanelLeft = c.Bind("Panel", "Left", 0.004f, "Panel position and size as fractions of the game window (Left is the gap to the window edge, on either side).");
    PanelTop = c.Bind("Panel", "Top", 0.148f, "");
    PanelWidth = c.Bind("Panel", "Width", 0.34f, "");
    PanelHeight = c.Bind("Panel", "Height", 0.832f, "");
    ShotRight = c.Bind("Screenshot", "Right", 0.885f, "Screenshot area for \"Take screenshot from the game\": starts at the panel's right edge, ends at these fractions of the game window (right, top, bottom).");
    ShotTop = c.Bind("Screenshot", "Top", 0.22f, "");
    ShotBottom = c.Bind("Screenshot", "Bottom", 0.94f, "");
    RunCleanup = c.Bind("Screenshot", "DeleteRedeemedSchemes", true, "Screenshot run: delete the schemes the run redeemed from your Army Painter list once their screenshot is taken. Never schemes you had before the run, never an army's active scheme; the run's last scheme stays.");
    RunMemoryLimitMb = c.Bind("Screenshot", "MemoryLimitMB", 26000, "Screenshot run: the page pauses the run when the game uses more memory than this (MB) or the PC's memory is 90% full, so you can restart the game before it runs out.");
    StudioEnabled = c.Bind("Studio", "Enabled", true, "The Studio on the right of the Painter: free camera, poses, lighting, parade, hide UI.");
    StudioRight = c.Bind("Studio", "Right", 0.88f, "The Studio panel's right edge, top and width as fractions of the game window.");
    StudioTop = c.Bind("Studio", "Top", 0.27f, "");
    StudioWidth = c.Bind("Studio", "Width", 0.155f, "");
    Backdrop = c.Bind("Studio", "Backdrop", "Highland", new ConfigDescription("The Painter's scene, loaded when the game starts: Highland (the game's), Iceland or Wasteland.", new AcceptableValueList<string>("Highland", "Iceland", "Wasteland")));
    ShareDecals = c.Bind("Studio", "ShareDecals", true, "Your decal changes and freehand paint go to dow4painter.com with each scheme code you create, and codes you redeem bring theirs (only the decal data, the paint masks and a random key of this install are sent).");
    CleanModMasks = c.Bind("Studio", "CleanModMasks", true, "Part masks of mod models (not the game's own, e.g. God Machines' Warlord Titan): one-texel specks and holes take the part around them when the Painter loads the model, so the selection outline and the paint follow the parts.");
    DecalRing = c.Bind("Studio", "DecalRing", true, "The gold ring on the picked decal while the Studio's Decals section is open (the Ring button there switches it).");
    CloseUpDetail = c.Bind("Studio", "CloseUpDetail", 1f, new ConfigDescription("Texture size of the unit on show in the Painter, times the game's (1 = the game's 4096 x 2048). 2 is an experiment: it bakes at 8192 x 4096 but currently breaks the textures (faceted shading, blotches), so leave it at 1.", new AcceptableValueRange<float>(1f, 2f)));
    ParadeMemoryMb = c.Bind("Studio", "ParadeMemoryMB", 0, "Graphics memory the parade's copies may use, in MB (each copy has full-size textures, about 50 to 250 MB). 0: a quarter of the graphics card's memory.");
    FreeCamVk = c.Bind("Studio", "FreeCameraKey", 0x77, "Virtual-key code that turns the free camera on and off (0x77 = F8).");
    HideUiVk = c.Bind("Studio", "PictureKey", 0x76, "Virtual-key code that saves a picture without the UI to Pictures\\DoW4 Painter (0x76 = F7).");
    UiOffVk = c.Bind("Studio", "UiOffKey", 0x75, "Virtual-key code that turns all UI off and on for taking pictures (0x75 = F6).");
    CitadelColors = c.Bind("Painter", "CitadelColors", true, "Adds the Citadel paint colours at the end of the Painter's colour list, and the Citadel Palette (a ready-made style per paint) above My Palette.");
    PatternSurface = c.Bind("Painter", "PatternSurface", true, "Adds the game's hidden Pattern surface type (a texture pattern in two colours) to the style editor's surface types. Experimental.");
    CommunityPalette = c.Bind("Painter", "CommunityPalette", true, "Shows the Community Palette (ready-made styles from dow4painter.com) above My Palette.");
    DevBridge = c.Bind("Dev", "Bridge", false, "For testing the mod: run commands from BepInEx/config/DoW4Painter/dev-cmd.txt (see DevBridge.cs).");
    OpenUploadOnNewCode = c.Bind("Sharing", "OpenUploadOnNewCode", true, "After you create a scheme code, open Upload with it filled in.");
    AutoRedeem = c.Bind("Sharing", "AutoRedeem", false, "Press Redeem automatically after a code from the site is put in the Redeem box.");
    RunTab = c.Bind("Panel", "ScreenshotRunTab", false, "Site staff: a Screenshot run tab in the native panel (opens the run in the browser panel, where you are logged in as staff).");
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
