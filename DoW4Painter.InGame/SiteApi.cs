using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using BepInEx;

namespace DoW4Painter.InGame;

/// <summary>
/// The site's in-game API (/wp-json/dow4/v1/ingame/) for the native panel. A Steam login from the game gives a device
/// token, kept in BepInEx/config/dow4painter-device.txt and sent as the X-DoW4-Device header. Runs off the game's thread.
/// </summary>
internal static class SiteApi
{
  internal sealed record Scheme(int Id, string Title, string Code, string Faction, string Lore, string Creator, [property: JsonPropertyName("is_creator")] bool IsCreator,
    int Votes, int Copies, string Thumb, string Image, int Shots, string Url, bool Dead, bool Voted = false);
  internal sealed record Army(string Slug, string Name, int Count);
  /// <summary>A filter choice: colour (with its swatch), style, lore or painter mode.</summary>
  internal sealed record Option(string Slug, string Name, string? Hex = null);
  internal sealed record Filters(List<Option>? Colors, List<Option>? Styles, List<Option>? Origins, List<Option>? Modes);
  internal sealed record SchemePage(int Page, int Pages, int Total, string Faction, List<Scheme> Items, List<Army> Factions, Filters? Filters = null);
  /// <summary>The panel's filters besides army, search and sort (slugs; empty = any).</summary>
  internal sealed record Picks(string Color = "", string Style = "", string Origin = "", string Mode = "");
  internal sealed record User(int Id, string Name, int Schemes, string Url, bool Staff);

  static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
  static readonly CookieContainer Cookies = new();
  static readonly HttpClient Http = new(new HttpClientHandler { CookieContainer = Cookies, AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(30) };
  static string TokenFile => Path.Combine(Paths.ConfigPath, "dow4painter-device.txt");
  static string? _token;

  static SiteApi()
  {
    Http.DefaultRequestHeaders.UserAgent.ParseAdd("DoW4Painter-InGame/" + Plugin.Version);
    try
    {
      var t = File.Exists(TokenFile) ? File.ReadAllText(TokenFile).Trim() : "";
      _token = t.Length == 40 ? t : null;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Device token unreadable: " + e.Message);
    }
  }

  internal static bool HasToken => _token != null;

  static string Api(string path) => Plugin.Cfg.Base + "/wp-json/dow4/v1/" + path;

  static HttpRequestMessage Request(HttpMethod method, string path)
  {
    var r = new HttpRequestMessage(method, path.StartsWith("http") ? path : Api(path));
    if (_token != null)
    {
      r.Headers.Add("X-DoW4-Device", _token);
    }
    return r;
  }

  static async Task<JsonElement> Send(HttpRequestMessage r)
  {
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
    try
    {
      return JsonSerializer.Deserialize<JsonElement>(body);
    }
    catch (JsonException)
    {
      throw new InvalidOperationException($"The site answered {(int)res.StatusCode} without data.");
    }
  }

  /// <summary>The panel opened: POST /count {e: open, panel: native} for the site's anonymous daily totals, without the
  /// device token. Fire and forget (5 s, errors ignored).</summary>
  internal static void Opened()
  {
    Task.Run(async () =>
    {
      try
      {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var r = new HttpRequestMessage(HttpMethod.Post, Api("count"))
        {
          Content = new StringContent("{\"e\":\"open\",\"panel\":\"native\"}", System.Text.Encoding.UTF8, "application/json"),
        };
        using var res = await Http.SendAsync(r, cts.Token).ConfigureAwait(false);
      }
      catch (Exception)
      {
      }
    });
  }

  /// <summary>Uploads a scheme code's extras (POST /extras: code, owner key, kind, data), with the device token when
  /// logged in (site 0.64.0: the account is recorded on the code, so its creator can update it from another PC too).
  /// Returns the status code and the site's answer.</summary>
  internal static async Task<string> PutExtras(string code, string key, string kind, string dataJson)
  {
    var body = "{\"code\":" + JsonSerializer.Serialize(code) + ",\"key\":" + JsonSerializer.Serialize(key)
      + ",\"kind\":" + JsonSerializer.Serialize(kind) + ",\"version\":1,\"data\":" + dataJson + "}";
    using var r = Request(HttpMethod.Post, "extras");
    r.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
    return $"{(int)res.StatusCode} {text}";
  }

  /// <summary>Uploads a scheme code's freehand paint (POST /extras/paint, the zip as the body), with the device token
  /// when logged in. Returns the status code and the site's answer.</summary>
  internal static async Task<string> PutPaint(string code, string key, byte[] zip)
  {
    var url = Api("extras/paint") + "?code=" + Uri.EscapeDataString(code) + "&key=" + Uri.EscapeDataString(key);
    using var body = new ByteArrayContent(zip);
    body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");
    using var r = Request(HttpMethod.Post, url);
    r.Content = body;
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
    return $"{(int)res.StatusCode} {text}";
  }

  /// <summary>A scheme code's freehand paint zip (GET /extras/&lt;code&gt;/paint), or null when the site has none.
  /// ?looks=1 asks for the squad looks' look&lt;k&gt;/ folders too; the site leaves them out for older mods.</summary>
  internal static async Task<byte[]?> GetPaint(string code)
  {
    using var r = new HttpRequestMessage(HttpMethod.Get, Api("extras/" + Uri.EscapeDataString(code) + "/paint") + "?looks=1");
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    if (res.StatusCode == HttpStatusCode.NotFound)
    {
      return null;
    }
    res.EnsureSuccessStatusCode();
    return await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
  }

  /// <summary>A scheme code's extras (GET /extras/&lt;code&gt;), or null when the site has none.</summary>
  internal static async Task<string?> GetExtras(string code)
  {
    using var r = new HttpRequestMessage(HttpMethod.Get, Api("extras/" + Uri.EscapeDataString(code)));
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    if (res.StatusCode == HttpStatusCode.NotFound)
    {
      return null;
    }
    res.EnsureSuccessStatusCode();
    return await res.Content.ReadAsStringAsync().ConfigureAwait(false);
  }

  /// <summary>A GET's body as text (path under /wp-json/dow4/v1); throws on an HTTP error.</summary>
  internal static async Task<string> Get(string path)
  {
    using var res = await Http.SendAsync(Request(HttpMethod.Get, path.TrimStart('/'))).ConfigureAwait(false);
    res.EnsureSuccessStatusCode();
    return await res.Content.ReadAsStringAsync().ConfigureAwait(false);
  }

  internal static async Task<SchemePage> Schemes(string faction, string query, int page, string sort, Picks picks)
  {
    var q = $"ingame/schemes?faction={Uri.EscapeDataString(faction)}&q={Uri.EscapeDataString(query)}&page={page}&sort={Uri.EscapeDataString(sort)}"
      + $"&color={Uri.EscapeDataString(picks.Color)}&style={Uri.EscapeDataString(picks.Style)}&origin={Uri.EscapeDataString(picks.Origin)}&mode={Uri.EscapeDataString(picks.Mode)}";
    var e = await Send(Request(HttpMethod.Get, q)).ConfigureAwait(false);
    if (!e.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
    {
      throw new InvalidOperationException(Message(e) ?? "The site didn't answer.");
    }
    return e.Deserialize<SchemePage>(Json) ?? throw new InvalidOperationException("Empty answer.");
  }

  internal static async Task<User?> Me()
  {
    if (_token == null)
    {
      return null;
    }
    var e = await Send(Request(HttpMethod.Get, "ingame/me")).ConfigureAwait(false);
    var user = e.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? u.Deserialize<User>(Json) : null;
    if (user == null)
    {
      // The site no longer knows this device (logged out elsewhere, or too many devices).
      Forget();
    }
    return user;
  }

  /// <returns>The one-time login token, its secret (sent back when asking; the overlay only sees the token) and the
  /// address to open in the Steam overlay.</returns>
  internal static async Task<(string Token, string Secret, string Url)> LoginStart()
  {
    var e = await Send(Request(HttpMethod.Post, "panel-login")).ConfigureAwait(false);
    if (!e.TryGetProperty("token", out var t) || !e.TryGetProperty("url", out var u))
    {
      throw new InvalidOperationException(Message(e) ?? "Login isn't available right now.");
    }
    return (t.GetString() ?? "", e.TryGetProperty("secret", out var s) ? s.GetString() ?? "" : "", u.GetString() ?? "");
  }

  /// <summary>Asks every 2 seconds (up to 10 minutes) whether the Steam login finished; keeps the device token.</summary>
  internal static async Task<string?> LoginWait(string token, string secret, CancellationToken stop)
  {
    var until = DateTime.UtcNow.AddMinutes(10);
    while (DateTime.UtcNow < until && !stop.IsCancellationRequested)
    {
      await Task.Delay(2000, stop).ConfigureAwait(false);
      var e = await Send(Request(HttpMethod.Get, "panel-login?device=1&token=" + Uri.EscapeDataString(token) + "&secret=" + Uri.EscapeDataString(secret))).ConfigureAwait(false);
      if (!e.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
      {
        throw new InvalidOperationException(Message(e) ?? "The login expired. Try again.");
      }
      if (e.TryGetProperty("done", out var done) && done.GetBoolean() && e.TryGetProperty("device_token", out var dt))
      {
        Keep(dt.GetString());
        return e.TryGetProperty("name", out var n) ? n.GetString() : "";
      }
    }
    return null;
  }

  internal static async Task Logout()
  {
    if (_token != null)
    {
      try
      {
        await Send(Request(HttpMethod.Post, "ingame/logout")).ConfigureAwait(false);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Logout: " + e.Message);
      }
    }
    Forget();
  }

  static void Keep(string? token)
  {
    _token = token is { Length: 40 } ? token : null;
    try
    {
      if (_token != null)
      {
        File.WriteAllText(TokenFile, _token);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Device token not saved: " + e.Message);
    }
  }

  static void Forget()
  {
    _token = null;
    try
    {
      File.Delete(TokenFile);
    }
    catch (Exception)
    {
      // Nothing to remove.
    }
  }

  /// <summary>
  /// A player's click on a scheme: counts the copy (once per player) and returns the code to redeem, which the site
  /// gives a person even where its lists show something else; null when the site can't be asked.
  /// </summary>
  internal static async Task<string?> Copied(int id)
  {
    try
    {
      var r = Request(HttpMethod.Post, "copy/" + id);
      r.Content = new StringContent("{\"h\":1}", System.Text.Encoding.UTF8, "application/json");
      var e = await Send(r).ConfigureAwait(false);
      var code = e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
      return code is { Length: 6 } ? code : null;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Copy: " + e.Message);
      return null;
    }
  }

  /// <summary>Upvotes a scheme, or takes the upvote back (the logged-in player's).</summary>
  internal static async Task<(bool Ok, int Votes, bool Voted, string Message)> Vote(int id)
  {
    var e = await Send(Request(HttpMethod.Post, "ingame/vote/" + id)).ConfigureAwait(false);
    var ok = e.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
    var votes = e.TryGetProperty("votes", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    var voted = e.TryGetProperty("voted", out var d) && d.ValueKind == JsonValueKind.True;
    return (ok, votes, voted, Message(e) ?? (ok ? "" : "Couldn't upvote right now."));
  }

  internal static async Task<byte[]> Bytes(string url)
  {
    using var r = Request(HttpMethod.Get, url);
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    res.EnsureSuccessStatusCode();
    return await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
  }

  /// <summary>Field errors from a refused share (field: message), or the message.</summary>
  internal sealed record ShareResult(bool Ok, string Message, string? Url, Dictionary<string, string> Errors);

  internal static async Task<ShareResult> Share(Dictionary<string, string> fields, IReadOnlyList<byte[]> pngs)
  {
    using var form = new MultipartFormDataContent();
    foreach (var (k, v) in fields)
    {
      form.Add(new StringContent(v), k);
    }
    for (var i = 0; i < pngs.Count; i++)
    {
      var shot = new ByteArrayContent(pngs[i]);
      shot.Headers.ContentType = new MediaTypeHeaderValue("image/png");
      form.Add(shot, "screenshots[]", $"dow4-ingame-{i + 1}.png");
    }
    var r = Request(HttpMethod.Post, "ingame/share");
    r.Content = form;
    var e = await Send(r).ConfigureAwait(false);
    var errors = new Dictionary<string, string>();
    if (e.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Object)
    {
      foreach (var p in errs.EnumerateObject())
      {
        errors[p.Name] = p.Value.GetString() ?? "";
      }
    }
    var ok = e.TryGetProperty("ok", out var o) && o.GetBoolean();
    var url = e.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
    return new ShareResult(ok, Message(e) ?? (errors.Count > 0 ? string.Join(" ", errors.Values) : ok ? "Shared." : "The site refused the share."), url, errors);
  }

  /// <summary>Uploads a studio setup (POST /studio-setups: title, setup, summary, scheme_code, owner key, picture).
  /// Logged in, it is listed in the Studio Room under the account; else it only loads by code.</summary>
  /// <returns>The setup's 5-character code, its page and status ("publish" or "pending"), or the site's refusal.</returns>
  /// <param name="hold">Asks the site to keep it pending until a moderator approves it (site 0.63.0). Only the dev
  /// bridge's example setups send it; the Studio's own button doesn't.</param>
  internal static async Task<(string? Code, string? Url, string Message, string Status)> PutSetup(string title, string setupJson, string summaryJson, string schemeCode, string key, byte[]? jpeg, bool hold = false)
  {
    using var form = new MultipartFormDataContent();
    if (hold)
    {
      form.Add(new StringContent("true"), "hold");
    }
    form.Add(new StringContent(title), "title");
    form.Add(new StringContent(setupJson), "setup");
    form.Add(new StringContent(summaryJson), "summary");
    if (schemeCode != "")
    {
      form.Add(new StringContent(schemeCode), "scheme_code");
    }
    form.Add(new StringContent(key), "key");
    if (jpeg != null)
    {
      var pic = new ByteArrayContent(jpeg);
      pic.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
      form.Add(pic, "picture", "dow4-studio-setup.jpg");
    }
    var r = Request(HttpMethod.Post, "studio-setups");
    r.Content = form;
    var e = await Send(r).ConfigureAwait(false);
    var code = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
    var url = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
    var detail = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
    var status = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
    return (code, url, Message(e) ?? detail ?? (code != null ? "Saved." : "The site refused the setup."), status);
  }

  /// <summary>A studio setup by its code (GET /studio-setups/&lt;code&gt;): the whole answer, or null when unknown.</summary>
  internal static async Task<string?> GetSetup(string code)
  {
    using var r = Request(HttpMethod.Get, "studio-setups/" + Uri.EscapeDataString(code));
    using var res = await Http.SendAsync(r).ConfigureAwait(false);
    if (res.StatusCode == HttpStatusCode.NotFound)
    {
      return null;
    }
    res.EnsureSuccessStatusCode();
    return await res.Content.ReadAsStringAsync().ConfigureAwait(false);
  }

  static string? Message(JsonElement e) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
}
