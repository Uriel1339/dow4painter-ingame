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
    /// <summary>The Freehand DLL's paint packs (DoW4Painter.Freehand.Share), reached through reflection: the two DLLs
    /// ship together but don't reference each other.</summary>
    internal static class Freehand
    {
      static System.Reflection.MethodInfo? _export, _import;
      static bool _looked;

      static void Look()
      {
        if (_looked)
        {
          return;
        }
        _looked = true;
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4Painter.Freehand.Share")).FirstOrDefault(t => t != null);
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        _export = type?.GetMethod("Export", any);
        _import = type?.GetMethod("Import", any);
        Plugin.Logger.LogInfo($"Freehand paint sharing {(_export != null && _import != null ? "on" : "unavailable (Freehand not loaded)")}");
      }

      static System.Reflection.PropertyInfo? _brushOn;
      static bool _lookedBrush;

      /// <summary>The freehand brush is on (DoW4Painter.Freehand.Brush.On).</summary>
      internal static bool BrushOn
      {
        get
        {
          if (!_lookedBrush)
          {
            _lookedBrush = true;
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4Painter.Freehand.Brush")).FirstOrDefault(t => t != null);
            _brushOn = type?.GetProperty("On", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
          }
          try
          {
            return _brushOn?.GetValue(null) is true;
          }
          catch
          {
            return false;
          }
        }
      }

      internal static bool Available
      {
        get
        {
          Look();
          return _export != null && _import != null;
        }
      }

      internal static byte[]? Export(string scheme)
      {
        try
        {
          return Available ? _export!.Invoke(null, new object[] { scheme }) as byte[] : null;
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo("Freehand paint: export: " + (e.InnerException ?? e).Message);
          return null;
        }
      }

      internal static string Import(string scheme, byte[] zip)
      {
        try
        {
          return Available ? _import!.Invoke(null, new object[] { scheme, zip }) as string ?? "" : "Freehand isn't loaded";
        }
        catch (Exception e)
        {
          return "couldn't unpack: " + (e.InnerException ?? e).Message;
        }
      }
    }

    static readonly string KeyFile = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "owner-key.txt");
    static readonly ConcurrentQueue<Action> MainThread = new();
    static string? _key;
    static string? _redeeming;

    static bool Enabled => Plugin.Cfg.ShareDecals.Value;

    /// <summary>Runs an action on the game's thread at the next tick (site answers).</summary>
    internal static void Post(Action a) => MainThread.Enqueue(a);

    /// <summary>This install's owner key for its uploads (random, kept in the config folder).</summary>
    internal static string Key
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

    // A redeem that fails (unknown code, no connection) never reaches OnSchemeDownloaded, so its code used to wait there
    // for the next scheme that did: a copy (SchemeCopy) or a squad look (SquadLooks) then got that code's decals and mod
    // settings from the site. Now the code is good for RedeemWait only, and the mod's own OnSchemeDownloaded calls drop
    // it first (ForgetRedeem).
    const float RedeemWait = 120f;
    static float _redeemingAt;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.TryRedeemCode))]
    static void Redeeming(ArmyPainterSchemeSharingModuleViewModel __instance)
    {
      _redeeming = (__instance.CodeToRedeem ?? "").Trim();
      _redeemingAt = UnityEngine.Time.unscaledTime;
    }

    /// <summary>No redeem waits any more: for the mod's own OnSchemeDownloaded calls (copies, squad looks), which are
    /// not redeems.</summary>
    internal static void ForgetRedeem() => _redeeming = null;

    /// <summary>A redeemed scheme arrived: its code's decals, if the site has any, go on it.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.OnSchemeDownloaded))]
    static void Downloaded(ArmyPainterSchemeData __0)
    {
      var code = _redeeming;
      _redeeming = null;
      if (!string.IsNullOrEmpty(code) && UnityEngine.Time.unscaledTime - _redeemingAt > RedeemWait)
      {
        Plugin.Logger.LogInfo($"Decals: code {code} was redeemed over {RedeemWait:0} s ago (failed?): not laid on {__0?.Title}");
        return;
      }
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
          if (json.Contains("\"paint\"") && Freehand.Available)
          {
            var zip = await SiteApi.GetPaint(code).ConfigureAwait(false);
            if (zip != null)
            {
              MainThread.Enqueue(() => StudioPanel.Say($"Freehand paint for {code} from dow4painter.com: {SquadLooks.ImportPaint(id, zip)}"));
            }
          }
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
      if (Data(doc, "mods") is { } mods && SchemeExtras.Import(id, mods) is var n and > 0)
      {
        StudioPanel.Say($"Mod settings for {code} loaded from dow4painter.com ({n} mod{(n == 1 ? "" : "s")})");
      }
      if (Data(doc, "studio") is { } studio && studio.TryGetProperty("setup", out var setup) && setup.ValueKind == JsonValueKind.String
        && Setup.CodeIn(setup.GetString() ?? "") is { Length: 5 } setupCode)
      {
        Setup.Offered = setupCode;
        StudioPanel.Say($"{code} comes with studio setup {setupCode}: Studio Room > Load studio setup code puts it up.");
      }
      if (Data(doc, "squad") is { } squad)
      {
        StudioPanel.Say($"Squad looks for {code} from dow4painter.com: {SquadLooks.Import(id, squad)}");
      }
      if (Data(doc, "decals") is not { } data)
      {
        return;
      }
      var units = DecalStore.Import(id, data.GetRawText());
      if (units > 0)
      {
        StudioPanel.Say($"Decals for {code} loaded from dow4painter.com ({units} unit type{(units == 1 ? "" : "s")})");
      }
    }

    static JsonElement? Data(JsonDocument doc, string kind) =>
      doc.RootElement.TryGetProperty(kind, out var row) && row.ValueKind == JsonValueKind.Object && row.TryGetProperty("data", out var data) ? data : null;

    /// <summary>A new scheme code: the scheme's decal record goes to the site under it (nothing when there is none).</summary>
    internal static void Created(string code, string schemeId)
    {
      if (!Enabled || string.IsNullOrEmpty(code))
      {
        return;
      }
      var key = Key;
      // The scheme's game data as the code holds it, for "Update dow4painter.com scheme" (SiteUpdate).
      try
      {
        SiteUpdate.CodeMade(code, schemeId);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Site update: code not recorded: " + e.Message);
      }
      // Squad looks' paint rides along (look<k>/ folders), Dec 22.
      if (SquadLooks.PaintPack(schemeId, Freehand.Export(schemeId)) is { } zip)
      {
        Task.Run(async () =>
        {
          try
          {
            var answer = await SiteApi.PutPaint(code, key, zip).ConfigureAwait(false);
            Plugin.Logger.LogInfo($"Freehand paint: uploaded for {code} ({zip.Length / 1024} KB): {answer}");
            MainThread.Enqueue(() => StudioPanel.Say(answer.StartsWith("200") ? $"Freehand paint saved with code {code} on dow4painter.com" : $"Freehand paint not saved with {code}: {answer}"));
          }
          catch (Exception e)
          {
            Plugin.Logger.LogInfo($"Freehand paint: upload for {code} failed: {e.Message}");
          }
        });
      }
      Put(code, key, "decals", DecalStore.Export(schemeId), "Decals");
      Put(code, key, "mods", SchemeExtras.Export(schemeId), "Mod settings");
      Put(code, key, "studio", Setup.ExtrasFor(schemeId), "Studio setup");
      Put(code, key, "squad", SquadLooks.Export(schemeId), "Squad looks");
    }

    static void Put(string code, string key, string kind, string? data, string what)
    {
      if (data == null)
      {
        return;
      }
      Task.Run(async () =>
      {
        try
        {
          var answer = await SiteApi.PutExtras(code, key, kind, data).ConfigureAwait(false);
          Plugin.Logger.LogInfo($"{what}: uploaded for {code}: {answer}");
          MainThread.Enqueue(() => StudioPanel.Say(answer.StartsWith("200") ? $"{what} saved with code {code} on dow4painter.com" : $"{what} not saved with {code}: {answer}"));
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"{what}: upload for {code} failed: {e.Message}");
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
