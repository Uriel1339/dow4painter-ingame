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
  public const string Version = "0.3.0";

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
      harmony.PatchAll(typeof(SteamOverlay));
    }
    catch (Exception e)
    {
      // Optional: without it, a panel hidden for the Steam overlay stays hidden until the tab or F9.
      Logger.LogWarning("Steam overlay hook unavailable: " + e.Message);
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
    OpenUploadOnNewCode = c.Bind("Sharing", "OpenUploadOnNewCode", true, "After you create a scheme code, open Upload with it filled in.");
    AutoRedeem = c.Bind("Sharing", "AutoRedeem", false, "Press Redeem automatically after a code from the site is put in the Redeem box.");
  }

  internal string Base => Site.Value.TrimEnd('/');
  internal bool OnRight => PanelSide.Value.Trim().Equals("Right", StringComparison.OrdinalIgnoreCase);
  internal string HomeUrl => Base + "/?ingame=1";
  internal string SteamLoginUrl => Base + "/account/?ingame=1&steam_login=1";
  internal string ShareUrl(string code) => Base + "/share/?ingame=1&code=" + Uri.EscapeDataString(code);
}
