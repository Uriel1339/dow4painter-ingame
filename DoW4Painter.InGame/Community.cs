using System.Reflection;
using System.Text.Json;
using BepInEx;

namespace DoW4Painter.InGame;

/// <summary>
/// The Community Palette (Andreas, Dec 8): ready-made styles ("best practices": melta heat, stripes, splits, metals,
/// glows) shown above My Palette. The list comes from dow4painter.com (/ingame/palette), is kept in
/// BepInEx/config/DoW4Painter/community.json for the next start, and the mod carries a copy for its first start.
/// </summary>
internal static class Community
{
  internal sealed class Entry
  {
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string By { get; set; } = "";
    public string Note { get; set; } = "";
    public JsonElement Style { get; set; }
  }

  sealed class Doc
  {
    public int Version { get; set; }
    public List<Entry> Items { get; set; } = new();
  }

  static readonly string CachePath = Path.Combine(Paths.ConfigPath, "DoW4Painter", "community.json");
  static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
  static List<Entry>? _items;
  static bool _fetching;

  internal static List<Entry> Items
  {
    get
    {
      if (_items == null)
      {
        _items = Read(File.Exists(CachePath) ? File.ReadAllText(CachePath) : null) ?? Read(Builtin()) ?? new();
        Fetch();
      }
      return _items;
    }
  }

  static string? Builtin()
  {
    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("community.json");
    return s == null ? null : new StreamReader(s).ReadToEnd();
  }

  static List<Entry>? Read(string? json)
  {
    if (string.IsNullOrWhiteSpace(json))
    {
      return null;
    }
    try
    {
      var doc = JsonSerializer.Deserialize<Doc>(json, Json);
      return doc?.Items.Where(e => e.Id != "" && e.Name != "" && e.Style.ValueKind == JsonValueKind.Object).ToList();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Community Palette: unreadable list: " + e.Message);
      return null;
    }
  }

  /// <summary>Once per session: the site's current list replaces the kept one (thread pool, then the Unity thread).</summary>
  static void Fetch()
  {
    if (_fetching)
    {
      return;
    }
    _fetching = true;
    Task.Run(async () =>
    {
      try
      {
        var json = await SiteApi.Get("/ingame/palette");
        var items = Read(json);
        if (items is { Count: > 0 })
        {
          Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
          File.WriteAllText(CachePath, json);
          Driver.RunOnMain(() =>
          {
            _items = items;
            PaletteSection.MarkDirty();
          });
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Community Palette: the site's list didn't load (" + e.Message + "); using the kept one");
      }
    });
  }
}
