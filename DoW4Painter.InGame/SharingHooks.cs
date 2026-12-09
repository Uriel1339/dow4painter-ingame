using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainter;
using HarmonyLib;

namespace DoW4Painter.InGame;

/// <summary>
/// The Painter's scheme sharing module (Create Scheme Code / Redeem). Its view model is captured whenever the game
/// updates it, so the mod can read a newly created code and fill the Redeem box. Only the Painter uses it.
/// </summary>
[HarmonyPatch]
internal static class SharingHooks
{
  internal static ArmyPainterSchemeSharingModuleViewModel? Current;
  /// <summary>Set when the player clicks Create Scheme Code, so a code that is merely shown again isn't offered twice.</summary>
  internal static volatile bool GenerateClicked;
  static readonly HashSet<string> Seen = new();

  static void Capture(ArmyPainterSchemeSharingModuleViewModel vm, string hook)
  {
    if (Current == null || Current.Pointer != vm.Pointer)
    {
      Current = vm;
    }
    if (Seen.Add(hook))
    {
      Plugin.Logger.LogInfo("Sharing module seen via " + hook);
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Update))]
  static void Updated(ArmyPainterSchemeSharingModuleViewModel __instance) => Capture(__instance, "Update");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.RefreshButtons))]
  static void Refreshed(ArmyPainterSchemeSharingModuleViewModel __instance) => Capture(__instance, "RefreshButtons");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Prepare))]
  static void Prepared(ArmyPainterSchemeSharingModuleViewModel __instance) => Capture(__instance, "Prepare");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Cleanup))]
  static void CleanedUp(ArmyPainterSchemeSharingModuleViewModel __instance)
  {
    if (Current != null && Current.Pointer == __instance.Pointer)
    {
      Current = null;
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.OnGenerateCodeClicked))]
  static void GenerateCodeClicked(ArmyPainterSchemeSharingModuleViewModel __instance)
  {
    Capture(__instance, "OnGenerateCodeClicked");
    GenerateClicked = true;
  }

  internal static ArmyPainterSchemeSharingModuleViewModel? Live => Current != null && !Current.WasCollected ? Current : null;

  /// <summary>A screenshot run's code that arrived while the Painter was busy (Driver applies it once it's free).</summary>
  internal static string? Waiting;

  /// <summary>The Painter, for the name and army of the scheme it shows (the screenshot run sends them with each picture).</summary>
  static ArmyPainterViewModel? _painter;

  /// <summary>The Painter view model, while it lives (the Studio and the colour library use it).</summary>
  internal static ArmyPainterViewModel? Painter => _painter != null && !_painter.WasCollected ? _painter : null;

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.Prepare))]
  static void PainterPrepared(ArmyPainterViewModel __instance) => _painter = __instance;

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.OnSchemeDownloaded))]
  static void SchemeDownloaded(ArmyPainterViewModel __instance) => _painter = __instance;

  // --- Screenshot run clean-up (Andreas, Dec 8): schemes the run redeems only to photograph them don't stay in the
  // player's Army Painter list. Never one the player had before the run, never an army's active scheme, never the one
  // on screen: each is deleted after the next scheme's screenshot, so the run's last scheme stays. ---

  static HashSet<string>? _ownBefore;
  static bool _listFailLogged;
  static string? _runScheme;
  static readonly Queue<string> ToDelete = new();

  /// <summary>The IDs of every scheme the player has, taken when a run starts. Unity thread.</summary>
  /// <summary>A run is on but the player's schemes aren't known yet (nothing is deleted until they are).</summary>
  internal static bool OwnSchemesMissing => _ownBefore == null && _painter != null && !_painter.WasCollected;

  internal static void RememberOwnSchemes()
  {
    var svc = _painter != null && !_painter.WasCollected ? _painter.ArmyPainterSchemeService : null;
    if (svc == null)
    {
      _ownBefore = null;
      return;
    }
    // The service's own list, read by index: enumerating GetLocalSchemes() threw on every try during a whole run
    // (Dec 8), so nothing was ever cleaned up and the game ran out of memory.
    var ids = new HashSet<string>();
    try
    {
      var list = svc._customSchemes;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        var id = list[i]?.Identifier;
        if (!string.IsNullOrEmpty(id))
        {
          ids.Add(id);
        }
      }
    }
    catch (Exception ex)
    {
      _ownBefore = null;
      if (!_listFailLogged)
      {
        _listFailLogged = true;
        Plugin.Logger.LogWarning("Screenshot run: your schemes couldn't be listed, so nothing is cleaned up: " + ex.Message);
      }
      return;
    }
    _ownBefore = ids;
    _runScheme = null;
    ToDelete.Clear();
    Plugin.Logger.LogInfo($"Screenshot run: {ids.Count} schemes of yours are kept");
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.OnSchemeDownloaded))]
  static void Downloading(ArmyPainterSchemeData __0)
  {
    if (!BrowserPanel.RunActive || !Plugin.Cfg.RunCleanup.Value || _ownBefore == null || __0 == null)
    {
      return;
    }
    var id = __0.Identifier;
    if (string.IsNullOrEmpty(id) || _ownBefore.Contains(id))
    {
      return;
    }
    if (_runScheme != null && _runScheme != id)
    {
      ToDelete.Enqueue(_runScheme);
    }
    _runScheme = id;
  }

  /// <summary>After a run's screenshot: deletes the run's earlier schemes. Unity thread.</summary>
  internal static void CleanUpRun()
  {
    var vm = _painter != null && !_painter.WasCollected ? _painter : null;
    if (vm == null || _ownBefore == null)
    {
      return;
    }
    var svc = vm.ArmyPainterSchemeService;
    var shown = vm.SelectedPreset?.SchemeData?.Identifier;
    while (ToDelete.TryDequeue(out var id))
    {
      var data = svc?.GetCustomScheme(id);
      if (data == null || _ownBefore.Contains(id) || id == shown)
      {
        continue;
      }
      if (svc!.IsActiveScheme(data.Faction, id))
      {
        Plugin.Logger.LogInfo($"Screenshot run: kept {data.Title} ({id}): it's an active scheme");
        continue;
      }
      vm.SchemesManager.DeleteScheme(id);
      Plugin.Logger.LogInfo($"Screenshot run: deleted {data.Title} ({id}) from the Army Painter list");
    }
    Memory.Tidy("after a screenshot");
  }

  /// <summary>One of a scheme's main colours (primary, secondary, tertiary) and how metallic its material is (0 to 1).</summary>
  internal record Paint(string Hex, float Metal);

  /// <summary>Name, army and main colours of the scheme the Painter shows; empty when there is none. Game thread only.</summary>
  internal static (string Name, string Army, Paint[] Paints) Shown()
  {
    try
    {
      var vm = _painter != null && !_painter.WasCollected ? _painter : null;
      var data = vm?.SelectedPreset?.SchemeData;
      if (vm == null || data == null)
      {
        return ("", "", Array.Empty<Paint>());
      }
      var b = data.BaseValues;
      var paints = new List<Paint>();
      foreach (var type in new[] { SimpleColorType.Primary, SimpleColorType.Secondary, SimpleColorType.Tertiary })
      {
        var link = b.GetStructureColorData(type)?.MaterialLink;
        var m = string.IsNullOrEmpty(link) ? null : b.GetBaseMaterial(link);
        paints.Add(new Paint(Palette.Hex(b.GetSimpleColor(type)), m?.MetallicValue ?? 0f));
      }
      return (data.Title ?? "", data.Faction.ToString(), paints.ToArray());
    }
    catch (Exception ex)
    {
      Plugin.Logger.LogWarning("Scheme name and colours: " + ex.Message);
      return ("", "", Array.Empty<Paint>());
    }
  }

  /// <summary>
  /// Puts a code from the site into the game's Redeem box (and presses Redeem if configured). Not while one of the
  /// game's pop-ups is open: a screenshot run answers it first and tries again; otherwise the player closes it.
  /// </summary>
  /// <returns>false when the code wasn't put in (no sharing module, or a pop-up in the way).</returns>
  internal static bool ApplyCode(string code)
  {
    var vm = Live;
    if (vm == null)
    {
      Plugin.Logger.LogWarning("Apply: the Painter's sharing module hasn't been seen yet");
      return false;
    }
    if (PopUps.Open || PopUps.Busy)
    {
      if (!BrowserPanel.RunActive)
      {
        Plugin.Logger.LogInfo($"Code {code} waits: " + (PopUps.Open ? "one of the game's pop-ups is open" : "the Painter is loading"));
        return false;
      }
      // A run's code waits until the Painter is free; only the latest one is kept, so codes can't pile up.
      Waiting = code;
      Plugin.Logger.LogInfo($"Screenshot run: code {code} waits for the Painter");
      return true;
    }
    vm.SwitchToRedeemCode();
    vm.CodeToRedeem = code;
    Plugin.Logger.LogInfo($"Code {code} put in the Redeem box");
    if (Plugin.Cfg.AutoRedeem.Value)
    {
      vm.TryRedeemCode();
    }
    return true;
  }
}
