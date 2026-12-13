using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiteModDataSample;

/// <summary>
/// dow4painter.com's mod data API (docs: site-mod-api.md): your mod's data stored with a scheme code, read back when the
/// code is redeemed. Copy this file into your mod; it needs only .NET's own HttpClient and System.Text.Json.
/// Upload and Fetch run on a background thread and never throw: a failed call is logged and the game goes on.
/// </summary>
public static class SiteModData
{
  const string Base = "https://dow4painter.com/wp-json/dow4/v1/extras";
  static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
  static string? _key;

  /// <summary>Your plugin GUID, lowercase (the site's "mod" field).</summary>
  public static string Mod = "remforge.dow4.markvii";

  /// <summary>Where this install's key lives. Made once, kept, never shipped in the DLL.</summary>
  public static string KeyFile = Path.Combine(BepInEx.Paths.ConfigPath, "remforge.dow4.markvii.site-key");

  public static Action<string> Log = _ => { };

  /// <summary>This install's key: 48 random letters and digits, made on first use and kept in <see cref="KeyFile"/>.</summary>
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
        if (File.Exists(KeyFile) && File.ReadAllText(KeyFile).Trim() is { Length: >= 32 and <= 64 } kept)
        {
          return _key = kept;
        }
      }
      catch (Exception e)
      {
        Log("site key: " + e.Message);
      }
      const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
      var made = new StringBuilder(48);
      foreach (var b in RandomNumberGenerator.GetBytes(48))
      {
        made.Append(chars[b % chars.Length]);
      }
      _key = made.ToString();
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
        File.WriteAllText(KeyFile, _key);
      }
      catch (Exception e)
      {
        Log("site key not saved: " + e.Message);
      }
      return _key;
    }
  }

  /// <summary>Stores <paramref name="data"/> (any JSON, at most 4,096 bytes) with a new scheme code. With a title and
  /// faction, a code the site doesn't know yet is listed on its "Screenshots wanted" page. <paramref name="author"/>:
  /// only when the player wants that name shown. Calls <paramref name="done"/> (on a background thread) with the answer.</summary>
  public static void Upload(string code, JsonNode? data, string? title = null, string? faction = null, string? author = null, Action<bool, string>? done = null)
  {
    var key = Key;
    Task.Run(async () =>
    {
      try
      {
        var body = new JsonObject
        {
          ["code"] = code,
          ["mod"] = Mod,
          ["key"] = key,
          ["version"] = 1,
          ["data"] = data == null ? null : JsonNode.Parse(data.ToJsonString()),
        };
        if (!string.IsNullOrEmpty(title) || !string.IsNullOrEmpty(faction))
        {
          var scheme = new JsonObject { ["title"] = title ?? "", ["faction"] = faction ?? "" };
          if (!string.IsNullOrEmpty(author))
          {
            scheme["author"] = author;
          }
          body["scheme"] = scheme;
        }
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var answer = await Http.PostAsync(Base + "/mod", content).ConfigureAwait(false);
        var text = await answer.Content.ReadAsStringAsync().ConfigureAwait(false);
        Log($"dow4painter.com: {code} {(int)answer.StatusCode} {text}");
        done?.Invoke(answer.IsSuccessStatusCode, text);
      }
      catch (Exception e)
      {
        Log($"dow4painter.com: upload for {code} failed: {e.Message}");
        done?.Invoke(false, e.Message);
      }
    });
  }

  /// <summary>Your mod's data for a redeemed code, or null when the site has none (calls <paramref name="done"/> on a
  /// background thread). The data comes from another player's PC: check every field before using it.</summary>
  public static void Fetch(string code, Action<JsonNode?> done)
  {
    Task.Run(async () =>
    {
      JsonNode? found = null;
      try
      {
        using var answer = await Http.GetAsync(Base + "/" + Uri.EscapeDataString(code)).ConfigureAwait(false);
        if (answer.IsSuccessStatusCode)
        {
          var root = JsonNode.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
          found = root?["mod"]?[Mod]?["data"] is { } d ? JsonNode.Parse(d.ToJsonString()) : null;
        }
        Log($"dow4painter.com: {code} {(int)answer.StatusCode}, {(found == null ? "no data" : "data")} for {Mod}");
      }
      catch (Exception e)
      {
        Log($"dow4painter.com: fetch for {code} failed: {e.Message}");
      }
      done(found);
    });
  }
}
