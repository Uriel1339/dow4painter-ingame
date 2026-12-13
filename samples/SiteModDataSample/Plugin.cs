using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainter;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace SiteModDataSample;

/// <summary>
/// Sample: a mod's per-scheme data saved with each scheme code on dow4painter.com and restored on redeem, with no other
/// mod needed. The hooks are the Army Painter's own, as DoW4 Painter uses them:
/// - "Create scheme code": OnGenerateCodeClicked, then the new code shows up in GeneratedCode a few frames later.
/// - "Redeem": TryRedeemCode holds the code typed in; ArmyPainterViewModel.OnSchemeDownloaded gets the new scheme.
/// Replace Collect and Apply with your mod's own settings.
/// </summary>
[BepInPlugin("dow4painter.sample.sitemoddata", "Site mod data sample", "1.0.0")]
public class Plugin : BasePlugin
{
  internal static BepInEx.Logging.ManualLogSource Logger = null!;

  public override void Load()
  {
    Logger = Log;
    SiteModData.Log = s => Logger.LogInfo(s);
    new Harmony("dow4painter.sample.sitemoddata").PatchAll(typeof(Hooks));
  }

  /// <summary>What your mod stores for a scheme (Rem-Forge: Mark VII on, models left out). Null: nothing to store.</summary>
  internal static JsonNode? Collect(string schemeId) =>
    new JsonObject { ["v"] = 1, ["on"] = true, ["off"] = new JsonArray() };

  /// <summary>A redeemed code's data on its new scheme (another player's data: check every field).</summary>
  internal static void Apply(string schemeId, JsonNode data)
  {
    var on = data["on"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    Logger.LogInfo($"Scheme {schemeId} from a code: Mark VII {(on ? "on" : "off")}");
  }
}

[HarmonyPatch]
static class Hooks
{
  static bool _generating;
  static string _lastCode = "";
  static string? _redeeming;
  static readonly ConcurrentQueue<Action> MainThread = new();

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.OnGenerateCodeClicked))]
  static void GenerateClicked() => _generating = true;

  /// <summary>Every frame while the sharing panel lives: a new code after "Create scheme code" goes to the site, and
  /// fetched data is applied here (on the game's thread).</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Update))]
  static void Update(ArmyPainterSchemeSharingModuleViewModel __instance)
  {
    while (MainThread.TryDequeue(out var a))
    {
      try
      {
        a();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning(e.Message);
      }
    }
    var code = (__instance.GeneratedCode ?? "").Trim();
    if (code == _lastCode)
    {
      return;
    }
    _lastCode = code;
    if (!_generating || code.Length < 4)
    {
      return;
    }
    _generating = false;
    var scheme = __instance._getScheme?.Invoke();
    if (scheme == null || string.IsNullOrEmpty(scheme.Identifier) || Plugin.Collect(scheme.Identifier) is not { } data)
    {
      return;
    }
    // Title and army: the site lists a code it doesn't know yet as "Screenshots wanted". Leave the author out unless the
    // player chose to show a name.
    SiteModData.Upload(code, data, scheme.Title, scheme.Faction.ToString());
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.TryRedeemCode))]
  static void Redeeming(ArmyPainterSchemeSharingModuleViewModel __instance) => _redeeming = (__instance.CodeToRedeem ?? "").Trim();

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.OnSchemeDownloaded))]
  static void Downloaded(ArmyPainterSchemeData __0)
  {
    var code = _redeeming;
    _redeeming = null;
    if (string.IsNullOrEmpty(code) || __0 == null || string.IsNullOrEmpty(__0.Identifier))
    {
      return;
    }
    var id = __0.Identifier;
    SiteModData.Fetch(code, data =>
    {
      if (data != null)
      {
        MainThread.Enqueue(() => Plugin.Apply(id, data));
      }
    });
  }
}
