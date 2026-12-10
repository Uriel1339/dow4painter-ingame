using System.Collections.Concurrent;
using System.Text.Json;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainter;
using HarmonyLib;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Decal changes travel with scheme codes through dow4painter.com (Andreas, Dec 9: "save them to the website and load
  /// them from the website when the scheme code is loaded with the mod enabled"). The code is the key: creating a code
  /// uploads the scheme's decal record (DecalStore) to POST /dow4/v1/extras with this install's owner key (only that key
  /// may update it later); redeeming a code asks GET /dow4/v1/extras/&lt;code&gt; and lays the decals on the new scheme. No
  /// device token or account is sent. Players without the mod get the game's scheme as before.
  /// </summary>
  [HarmonyPatch]
  internal static class DecalShare
  {
    static readonly string KeyFile = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "owner-key.txt");
    static readonly ConcurrentQueue<Action> MainThread = new();
    static string? _key;
    static string? _redeeming;

    static bool Enabled => Plugin.Cfg.ShareDecals.Value;

    /// <summary>This install's owner key for its uploads (random, kept in the config folder).</summary>
    static string Key
    {
      get
      {
        if (_key != null)
        {
          return _key;
        }
        try
        {
          if (File.Exists(KeyFile) && File.ReadAllText(KeyFile).Trim() is { Length: >= 32 } k)
          {
            return _key = k;
          }
        }
        catch (Exception)
        {
        }
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(40);
        _key = new string(bytes.Select(b => chars[b % chars.Length]).ToArray());
        try
        {
          Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
          File.WriteAllText(KeyFile, _key);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning("Decals: owner key not saved: " + e.Message);
        }
        return _key;
      }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.TryRedeemCode))]
    static void Redeeming(ArmyPainterSchemeSharingModuleViewModel __instance) => _redeeming = (__instance.CodeToRedeem ?? "").Trim();

    /// <summary>A redeemed scheme arrived: its code's decals, if the site has any, go on it.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.OnSchemeDownloaded))]
    static void Downloaded(ArmyPainterSchemeData __0)
    {
      var code = _redeeming;
      _redeeming = null;
      if (!Enabled || string.IsNullOrEmpty(code) || __0 == null || string.IsNullOrEmpty(__0.Identifier))
      {
        return;
      }
      Fetch(code, __0.Identifier);
    }

    /// <summary>The site's decals for a code, laid on a scheme (also the dev bridge's extrasget).</summary>
    internal static void Fetch(string code, string id)
    {
      Task.Run(async () =>
      {
        try
        {
          var json = await SiteApi.GetExtras(code).ConfigureAwait(false);
          if (json == null)
          {
            Plugin.Logger.LogInfo($"Decals: none on the site for {code}");
            return;
          }
          MainThread.Enqueue(() => Apply(code, id, json));
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Decals: couldn't ask the site about {code}: {e.Message}");
        }
      });
    }

    static void Apply(string code, string id, string json)
    {
      using var doc = JsonDocument.Parse(json);
      if (!doc.RootElement.TryGetProperty("decals", out var decals) || !decals.TryGetProperty("data", out var data))
      {
        return;
      }
      var units = DecalStore.Import(id, data.GetRawText());
      if (units > 0)
      {
        StudioPanel.Say($"Decals for {code} loaded from dow4painter.com ({units} unit type{(units == 1 ? "" : "s")})");
      }
    }

    /// <summary>A new scheme code: the scheme's decal record goes to the site under it (nothing when there is none).</summary>
    internal static void Created(string code, string schemeId)
    {
      if (!Enabled || string.IsNullOrEmpty(code) || DecalStore.Export(schemeId) is not { } data)
      {
        return;
      }
      var key = Key;
      Task.Run(async () =>
      {
        try
        {
          var answer = await SiteApi.PutExtras(code, key, "decals", data).ConfigureAwait(false);
          Plugin.Logger.LogInfo($"Decals: uploaded for {code}: {answer}");
          MainThread.Enqueue(() => StudioPanel.Say(answer.StartsWith("200") ? $"Decals saved with code {code} on dow4painter.com" : $"Decals not saved with {code}: {answer}"));
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Decals: upload for {code} failed: {e.Message}");
        }
      });
    }

    /// <summary>Twice a second with the Studio: site answers applied on the game's thread.</summary>
    internal static void Tick()
    {
      while (MainThread.TryDequeue(out var a))
      {
        try
        {
          a();
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo("Decals: " + e.Message);
        }
      }
    }
  }
}
