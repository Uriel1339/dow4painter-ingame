using System.Text.Json;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// "Update DoW4Painter.com scheme" (plan dev_docs/plans/2026-12-14_scheme-metadata-versions.md; site 0.64.0): a
  /// scheme with a code whose extras are on the site sends its mod data again, on purpose, with the same calls as at
  /// "Create scheme code" (DecalShare.Created): decals, mod settings, studio setup and Freehand paint. The site keeps
  /// each push as a version (V1 | V2 | V3 on the scheme page). Paint colours live in the game's code, not in the extras:
  /// at code creation a hash of the scheme's game data without its decals (PaintHash) is kept in codes.json; when it
  /// differs at Update, the player is told to make a new code for the paint, and only the mod data goes. Logged in, the
  /// device token goes with every upload, so the site records the account on the code (the creator can then update it
  /// from another PC). The push stops at the first refusal (403): the other calls would get the same answer.
  /// </summary>
  internal static class SiteUpdate
  {
    static readonly string CodesFile = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "codes.json");

    sealed class Made
    {
      public string Scheme { get; set; } = "";
      public string? Paint { get; set; }
      public long At { get; set; }
    }

    static Dictionary<string, Made>? _codes;

    static Dictionary<string, Made> Codes
    {
      get
      {
        if (_codes != null)
        {
          return _codes;
        }
        try
        {
          _codes = File.Exists(CodesFile) ? JsonSerializer.Deserialize<Dictionary<string, Made>>(File.ReadAllText(CodesFile)) : null;
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning("Site update: codes.json unreadable: " + e.Message);
        }
        return _codes ??= new();
      }
    }

    static void WriteCodes()
    {
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(CodesFile)!);
        var tmp = CodesFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Codes, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, CodesFile, true);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Site update: codes.json not written: " + e.Message);
      }
    }

    /// <summary>A new scheme code (DecalShare.Created): the hash of its game data, for the paint check at Update.</summary>
    internal static void CodeMade(string code, string schemeId)
    {
      var scheme = Painter?.ArmyPainterSchemeService?.GetCustomScheme(schemeId);
      Codes[code] = new Made { Scheme = schemeId, Paint = scheme == null ? null : PaintHash(scheme), At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
      WriteCodes();
      _known[code] = true;
    }

    /// <summary>
    /// The scheme's game data without what the mod sends itself: a copy (as the game copies a scheme) with empty decal
    /// values and no title, id or code, written as the game writes schemes and hashed (SHA-256). Decal changes travel in the extras, a
    /// new title isn't paint; the colours, styles and the rest are. Null when it can't be made.
    /// </summary>
    internal static string? PaintHash(ArmyPainterSchemeData scheme) => PaintHash(scheme, GodMachines.Keep);

    /// <summary>
    /// What God Machines adds to every scheme as the game reads it (its Archetype.Copy, a postfix on
    /// ArmyPainterSchemeData.Deserialize), so a code made before an install or update of it hashes without them:
    /// 0.1.9 added the units warlord, reaver, warhound and ork_gargant; 0.1.95 (Dec 23) also ork_stompa, ork_mega_stompa,
    /// megalith (with its C'tan glow target) and astraeus, and the base materials TitanPrimary, TitanSecondary,
    /// TitanHelmet and TitanTrim (Space Marine and Mechanicus schemes) and Ctan (Necron). 0.2.0 (Dec 26) adds five Knights
    /// and, in Space Marine schemes, the materials TitanEyes and WarhoundEyes, and moves the lenses of its Imperial units
    /// from the scheme's own Eyes to those two; the Gargant's and the Astraeus' data stay as they were. The paint check
    /// also takes the hash without all that, so those players aren't told "Your paint changed" for paint they never
    /// touched. The cost: colours of what an update added, set after a code made before it, don't count as a paint change.
    /// </summary>
    internal enum GodMachines { Keep, Without022, Without020, Without0195, WithoutAll }

    static readonly string[] GmMaterials = { "TitanPrimary", "TitanSecondary", "TitanHelmet", "TitanTrim", "Ctan" };
    static readonly string[] GmMaterials020 = { "TitanEyes", "WarhoundEyes" };
    // 0.2.2 (Dec 29): a frame colour a Titan (its base metal moved there), the Knights' and the Ork walkers' own colours.
    static readonly string[] GmFrames = { "ReaverFrame", "WarlordFrame", "WarhoundFrame" };
    static readonly string[] GmMaterials022 = GmFrames.Concat(new[] { "KnightPrimary", "KnightSecondary", "KnightHelmet", "KnightTrim", "KnightFrame", "KnightEyes",
      "OrkTitanPrimary", "OrkTitanSecondary", "OrkTitanMetal", "OrkTitanCopper" }).ToArray();
    static readonly string[] GmUnits020 = { "knight_asterius", "knight_porphyrion", "knight_armiger", "knight_partisan", "questoris_knight" };
    static readonly string[] GmUnits022 = { "knight_cerastus" };
    // Its Imperial units from before 0.2.0, whose lenses 0.2.0 moved from Eyes to TitanEyes (the Warhound's to WarhoundEyes).
    static readonly string[] GmImperial = { "warlord", "reaver", "warhound" };
    static readonly string[] GmUnits0195 = { "ork_stompa", "ork_mega_stompa", "megalith", "astraeus" };
    static readonly string[] GmUnits019 = { "warlord", "reaver", "warhound", "ork_gargant" };

    /// <summary>The paint changed since the code was made: no hash of it now (with God Machines' additions, or without
    /// what 0.2.0, 0.1.95 or any God Machines version added) matches the one at code creation.</summary>
    static bool PaintChanged(ArmyPainterSchemeData scheme, string made)
    {
      if (PaintHash(scheme) is not { } now || now == made)
      {
        return false;
      }
      return PaintHash(scheme, GodMachines.Without022) != made && PaintHash(scheme, GodMachines.Without020) != made && PaintHash(scheme, GodMachines.Without0195) != made && PaintHash(scheme, GodMachines.WithoutAll) != made;
    }

    static void Strip(ArmyPainterSchemeData copy, GodMachines strip)
    {
      if (strip == GodMachines.Keep)
      {
        return;
      }
      var materials = copy.BaseValues?._baseMaterialMapping;
      if (materials != null)
      {
        foreach (var id in strip == GodMachines.Without022 ? GmMaterials022 : strip == GodMachines.Without020 ? GmMaterials022.Concat(GmMaterials020) : GmMaterials022.Concat(GmMaterials020).Concat(GmMaterials))
        {
          if (materials.ContainsKey(id))
          {
            materials.Remove(id);
          }
        }
      }
      var units = copy.ArchetypeDataDictionary;
      if (units == null)
      {
        return;
      }
      var gone = strip == GodMachines.Without022 ? GmUnits022 : GmUnits022.Concat(GmUnits020);
      if (strip is not (GodMachines.Without022 or GodMachines.Without020))
      {
        gone = gone.Concat(GmUnits0195);
      }
      if (strip == GodMachines.WithoutAll)
      {
        gone = gone.Concat(GmUnits019);
      }
      foreach (var id in gone)
      {
        if (units.ContainsKey(id))
        {
          units.Remove(id);
        }
      }
      foreach (var id in GmImperial)
      {
        var targets = units.ContainsKey(id) ? units[id]?.BaseMaterialTargets : null;
        for (var i = 0; targets != null && i < targets.Count; i++)
        {
          if (targets[i] is { } t && GmFrames.Contains(t.AssignedMaterialIdentifier))
          {
            t.AssignedMaterialIdentifier = "BaseMetal";
          }
          else if (targets[i] is { } e && strip != GodMachines.Without022 && GmMaterials020.Contains(e.AssignedMaterialIdentifier))
          {
            e.AssignedMaterialIdentifier = "Eyes";
          }
        }
      }
    }

    internal static string? PaintHash(ArmyPainterSchemeData scheme, GodMachines strip)
    {
      var svc = Painter?.ArmyPainterSchemeService;
      if (svc == null)
      {
        return null;
      }
      DecalStore.ReadingCopy = true;
      try
      {
        var copy = svc.GetDecompressedArmyPainterScheme(svc.GetCompressedSchemeAsBytes(scheme));
        if (copy == null)
        {
          return null;
        }
        copy.DecalValues = new ArmyPainterSchemeDecalValues();
        copy.Title = "";
        copy.Identifier = "";
        copy.ShortId = "";
        // The thumbnail is the unit on show at the save (Dec 16 test: a decal-only save on the Warhound changed the hash),
        // not paint.
        copy.ThumbnailModelIdentifier = "";
        copy.ThumbnailVariantIdentifier = "";
        Strip(copy, strip);
        // The copy as the game writes it, hashed here: the game's own content checksum changed with a decal-only change
        // (Dec 16 test), so it doesn't hash the copy's values as they are now.
        var bytes = svc.GetCompressedSchemeAsBytes(copy);
        if (bytes == null || bytes.Length == 0)
        {
          return null;
        }
        return Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData((byte[])bytes));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Site update: paint hash: " + e.Message);
        return null;
      }
      finally
      {
        DecalStore.ReadingCopy = false;
      }
    }

    // Codes the site has extras for (GET /extras/<code>, asked once a minute at most per code): the button shows for them.
    static readonly Dictionary<string, bool> _known = new();
    static readonly Dictionary<string, float> _asked = new();
    static string _running = "";

    /// <summary>The result of the last update per code, for the line under the button.</summary>
    static readonly Dictionary<string, string> Results = new();

    /// <summary>The code of the player's scheme on show (its ShortId), or "" when it has none.</summary>
    internal static string CodeOnShow
    {
      get
      {
        var id = SchemeExtras.Current;
        var s = id == null ? null : Painter?.ArmyPainterSchemeService?.GetCustomScheme(id);
        return (s?.ShortId ?? "").Trim();
      }
    }

    /// <summary>The button shows: the scheme on show has a code, the site has extras for it, and the code was made on
    /// this install (codes.json) or the player is logged in (the account may own it from another PC). A scheme loaded
    /// from someone else's code keeps that code and gets no button.</summary>
    internal static bool Show
    {
      get
      {
        var code = CodeOnShow;
        if (code.Length < 4 || !(Codes.ContainsKey(code) || SiteApi.HasToken))
        {
          return false;
        }
        Ask(code);
        return _known.TryGetValue(code, out var has) && has;
      }
    }

    internal static string Label => _running != "" ? $"Updating {_running} on dow4painter.com…" : $"Update dow4painter.com scheme ({CodeOnShow})";

    internal static string Line => Results.TryGetValue(CodeOnShow, out var r) ? r
      : "Sends this scheme's decals, mod settings, studio setup and Freehand paint again; the site keeps each update as a version.";

    static void Ask(string code)
    {
      if (_asked.TryGetValue(code, out var at) && Time.unscaledTime < at + 60f)
      {
        return;
      }
      _asked[code] = Time.unscaledTime;
      Task.Run(async () =>
      {
        try
        {
          var json = await SiteApi.GetExtras(code).ConfigureAwait(false);
          DecalShare.Post(() => _known[code] = json != null);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Site update: couldn't ask about {code}: {e.Message}");
        }
      });
    }

    /// <summary>The button: the scheme on show's mod data to the site under its code.</summary>
    internal static void Click() => StudioPanel.Say(Start());

    internal static string Start()
    {
      var p = Painter;
      if (p == null)
      {
        return "Open the Painter first.";
      }
      if (p.InEditMode)
      {
        return "Save the scheme first, then update it on dow4painter.com.";
      }
      if (_running != "")
      {
        return $"Already updating {_running}.";
      }
      var id = SchemeExtras.Current;
      var scheme = id == null ? null : p.ArmyPainterSchemeService?.GetCustomScheme(id);
      var code = (scheme?.ShortId ?? "").Trim();
      if (scheme == null || id == null || code.Length < 4)
      {
        return "This scheme has no scheme code yet: Create scheme code first.";
      }
      var sends = Sends(id);
      if (sends.Count == 0)
      {
        return "This scheme has no decals, mod settings, studio setup or Freehand paint to send.";
      }
      // The paint check: the game's data as at code creation, or the paint changed (that needs a new code).
      var paintNote = "";
      if (Codes.TryGetValue(code, out var made) && made.Paint != null && PaintChanged(scheme, made.Paint))
      {
        paintNote = "Your paint changed too: make a new scheme code for it. ";
      }
      _running = code;
      var key = DecalShare.Key;
      var token = SiteApi.HasToken;
      Plugin.Logger.LogInfo($"Site update: {code} ({id}): {string.Join(", ", sends.Select(s => s.Kind))}{(token ? ", logged in" : "")}{(paintNote != "" ? ", paint changed since the code was made" : "")}");
      Task.Run(async () =>
      {
        string result;
        try
        {
          result = paintNote + await Push(code, key, sends).ConfigureAwait(false);
        }
        catch (Exception e)
        {
          result = paintNote + "The update didn't reach dow4painter.com: " + e.Message;
        }
        Plugin.Logger.LogInfo($"Site update: {code}: {result}");
        DecalShare.Post(() =>
        {
          _running = "";
          Results[code] = result;
          StudioPanel.Say(result);
        });
      });
      return $"Updating {code} on dow4painter.com…" + (paintNote != "" ? " " + paintNote.Trim() : "");
    }

    /// <summary>What goes: read now, on the game's thread (the saved scheme's record, settings, setup and paint).</summary>
    static List<(string Kind, string What, string? Json, byte[]? Zip)> Sends(string id)
    {
      var sends = new List<(string Kind, string What, string? Json, byte[]? Zip)>
      {
        ("decals", "decals", DecalStore.Export(id), null),
        ("mods", "mod settings", SchemeExtras.Export(id), null),
        ("studio", "studio setup", Setup.ExtrasFor(id), null),
        ("squad", "squad looks", SquadLooks.Export(id), null),
        ("paint", "Freehand paint", null, SquadLooks.PaintPack(id, DecalShare.Freehand.Export(id))),
      };
      sends.RemoveAll(s => s.Json == null && s.Zip == null);
      return sends;
    }

    /// <summary>
    /// Save scheme sends the mod data too (Andreas, Dec 20: "make sure we collect the metadata ... whenever someone
    /// clicks 'save scheme'; not just necrons - everyone. so that if someone copies the code with one of our mods on they
    /// get the same color scheme pasted in with all the extra effects"). A saved edit of a scheme whose code was made on
    /// this install (codes.json) pushes as the Update button does, unasked. A scheme loaded from someone else's code is
    /// left alone (its code isn't ours to fill). When every mod setting went back to stock and the site still has some
    /// for the code, an empty set goes, so the site drops the old colours and tags (site 0.71.4 takes an empty set).
    /// Quiet when the site is busy or the hour's uploads are used up; the Update button stays for that.
    /// </summary>
    internal static void AfterSave(string id)
    {
      if (!Plugin.Cfg.ShareDecals.Value || _running != "")
      {
        return;
      }
      var scheme = Painter?.ArmyPainterSchemeService?.GetCustomScheme(id);
      var code = (scheme?.ShortId ?? "").Trim();
      if (scheme == null || code.Length < 4 || !Codes.ContainsKey(code))
      {
        return;
      }
      var sends = Sends(id);
      var noMods = !sends.Any(s => s.Kind == "mods");
      var paintNote = Codes.TryGetValue(code, out var made) && made.Paint != null && PaintChanged(scheme, made.Paint)
        ? "Your paint changed too: make a new scheme code for it. " : "";
      _running = code;
      var key = DecalShare.Key;
      Plugin.Logger.LogInfo($"Site update on save: {code} ({id}): {string.Join(", ", sends.Select(s => s.Kind))}{(noMods ? " (mods: checking the site)" : "")}");
      Task.Run(async () =>
      {
        var result = "";
        try
        {
          if (noMods && await SiteApi.GetExtras(code).ConfigureAwait(false) is { } json)
          {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("mods", out var row) && row.ValueKind == JsonValueKind.Object
              && row.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.EnumerateObject().Any())
            {
              sends.Add(("mods", "mod settings (back to stock)", "{}", null));
            }
          }
          if (sends.Count > 0)
          {
            result = await Push(code, key, sends).ConfigureAwait(false);
          }
        }
        catch (Exception e)
        {
          result = "The update didn't reach dow4painter.com: " + e.Message;
        }
        Plugin.Logger.LogInfo($"Site update on save: {code}: {(result == "" ? "nothing to send" : result)}");
        DecalShare.Post(() =>
        {
          _running = "";
          if (result == "")
          {
            return;
          }
          Results[code] = result;
          if (!result.StartsWith("Nothing changed") && !result.StartsWith("Too many") && !result.StartsWith("The site is busy"))
          {
            StudioPanel.Say($"Saved: {code} " + char.ToLowerInvariant(result[0]) + result[1..] + (paintNote != "" ? " " + paintNote.Trim() : ""));
          }
        });
      });
    }

    /// <summary>One push: each kind in turn, stopping at the first refusal. Returns what to tell the player.</summary>
    static async Task<string> Push(string code, string key, List<(string Kind, string What, string? Json, byte[]? Zip)> sends)
    {
      var changed = new List<string>();
      var same = new List<string>();
      var failed = new List<string>();
      var version = 0;
      bool? account = null;
      foreach (var (kind, what, json, zip) in sends)
      {
        var answer = zip != null ? await SiteApi.PutPaint(code, key, zip).ConfigureAwait(false) : await SiteApi.PutExtras(code, key, kind, json!).ConfigureAwait(false);
        Plugin.Logger.LogInfo($"Site update: {code} {kind}: {answer}");
        var space = answer.IndexOf(' ');
        var status = int.TryParse(space > 0 ? answer[..space] : answer, out var s) ? s : 0;
        JsonElement body = default;
        try
        {
          body = JsonSerializer.Deserialize<JsonElement>(space > 0 ? answer[(space + 1)..] : "{}");
        }
        catch (JsonException)
        {
        }
        string? Str(string name) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool? Flag(string name) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
        if (status == 200)
        {
          if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("version", out var ver) && ver.TryGetInt32(out var vn))
          {
            version = Math.Max(version, vn);
          }
          (Flag("changed") == false ? same : changed).Add(what);
          account = Flag("account") ?? account;
          continue;
        }
        if (status == 403)
        {
          return Str("error") switch
          {
            "not_owner" when Flag("login") == true => "Only the install that made this code can update it. If you made it, log in with Steam in the Painter and try again.",
            "not_owner" => "Only the install that made this code or the account that made it can update it.",
            "share_first" when Str("scheme") is { Length: > 0 } url => $"Claim credit on its page first (Made this? Claim credit): {url}. Then log in and update again.",
            "share_first" => "Share this scheme on dow4painter.com first (as its creator), then log in with Steam here and update again.",
            "blocked" => "dow4painter.com refused the update.",
            _ => $"dow4painter.com refused the update ({Str("error") ?? "403"}).",
          } + Done(changed, version);
        }
        if (status == 429 && Str("error") == "rate_limited")
        {
          return "Too many uploads this hour, try later." + Done(changed, version);
        }
        if (status is 429 or 503)
        {
          return "The site is busy, try again later." + Done(changed, version);
        }
        failed.Add($"{what} ({status} {Str("error") ?? ""}{(Str("detail") is { } d ? ": " + d : "")})".Replace(" )", ")"));
      }
      var line = changed.Count > 0 ? $"Updated on dow4painter.com: V{version} ({string.Join(", ", changed)})."
        : same.Count > 0 ? $"Nothing changed since V{version}." : "";
      if (failed.Count > 0)
      {
        line += (line != "" ? " " : "") + "Not sent: " + string.Join(", ", failed) + " (see the log).";
      }
      if (account == false && failed.Count < sends.Count)
      {
        line += " Log in with Steam in the Painter so you can update it from another PC too.";
      }
      return line;
    }

    static string Done(List<string> changed, int version) => changed.Count > 0 ? $" (Sent before that: {string.Join(", ", changed)}, V{version}.)" : "";

    /// <summary>Dev bridge: the code on show, what the site and codes.json know, and the paint hash now.</summary>
    internal static string Describe()
    {
      var code = CodeOnShow;
      var id = SchemeExtras.Current;
      var scheme = id == null ? null : Painter?.ArmyPainterSchemeService?.GetCustomScheme(id);
      var hash = scheme == null ? null : PaintHash(scheme);
      Codes.TryGetValue(code, out var made);
      return $"scheme {id ?? "-"} code '{code}' site extras {(_known.TryGetValue(code, out var k) ? k.ToString() : "not asked")} show {Show} "
        + $"logged in {SiteApi.HasToken} paint hash now {hash ?? "-"} (without God Machines 0.2.0 {(scheme == null ? "-" : PaintHash(scheme, GodMachines.Without020) ?? "-")}, without 0.1.95 {(scheme == null ? "-" : PaintHash(scheme, GodMachines.Without0195) ?? "-")}, without any {(scheme == null ? "-" : PaintHash(scheme, GodMachines.WithoutAll) ?? "-")}) at code creation {made?.Paint ?? "-"} running '{_running}' result {(Results.TryGetValue(code, out var r) ? r : "-")}";
    }
  }
}
