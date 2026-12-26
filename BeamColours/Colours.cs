using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using KingArt.BattleLib.Config;
using UnityEngine;

namespace DoW4.BeamColours;

/// <summary>What an effect is for its weapon. Muzzle covers charge-up and cool-down glows too; Impact covers explosions.</summary>
internal enum Category
{
  Beam,
  Projectile,
  Muzzle,
  Impact,
  /// <summary>Dec 25 (Discord via Andreas: "flamers count as beams and get recoloured"): flamers, burnas, skorchas and
  /// heat rays are beam weapons to the game; they are their own kind here, stock unless given a flamer colour.</summary>
  Flame,
}

/// <summary>A resolved colour: hue and saturation of the pick (sRGB HSV), its value (kept for reference; brightness
/// comes from the stock effect), a brightness multiplier, and a key
/// that names it (material copies, ramp textures and instances are cached by key).</summary>
internal sealed record Target(float H, float S, float V, float Intensity, string Key);

/// <summary>One category of one army in colours.json.</summary>
internal sealed class ColourSlot
{
  /// <summary>"#RRGGBB"; null or "" keeps the stock look (or follows the weapon, see Follow).</summary>
  public string? Colour { get; set; }

  /// <summary>With no Colour of its own, take the weapon's colour (its beam colour for a beam weapon, else its
  /// projectile colour). Unset: true for muzzle and impact, false for beam and projectile.</summary>
  public bool? Follow { get; set; }

  /// <summary>Brightness on top of the stock brightness (1 = stock).</summary>
  public float Intensity { get; set; } = 1f;
}

internal sealed class FactionColours
{
  public bool Enabled { get; set; } = true;
  public ColourSlot Beam { get; set; } = new();
  public ColourSlot Projectile { get; set; } = new();
  public ColourSlot Muzzle { get; set; } = new();
  public ColourSlot Impact { get; set; } = new();
  public ColourSlot Flame { get; set; } = new();

  internal ColourSlot Get(Category c) => c switch
  {
    Category.Beam => Beam,
    Category.Projectile => Projectile,
    Category.Muzzle => Muzzle,
    Category.Flame => Flame,
    _ => Impact,
  };
}

internal sealed class ColourFile
{
  public int Version { get; set; } = 1;

  /// <summary>Master switch: false shows every effect in its stock colours (the patches stay in).</summary>
  public bool Enabled { get; set; } = true;

  /// <summary>Colours less saturated than this (0 to 1) are left alone: white and grey beam cores, smoke, dust.</summary>
  public float MinSaturation { get; set; } = 0.3f;

  /// <summary>Colour over lifetime, colour by speed, trail and custom data colours, through the engine's own calls
  /// (their managed wrappers were stripped from the game). Checked against the start colour before first use.</summary>
  public bool ModuleColours { get; set; } = true;

  /// <summary>Recolour the small colour ramp textures some beam and trail materials use (copies; stock ones untouched).</summary>
  public bool RampTextures { get; set; } = true;

  public bool Lights { get; set; } = true;

  public bool VfxGraph { get; set; } = true;

  /// <summary>Necron glow in the army's Necron beam colour: buildings (lights, glow colours, emission maps), Monolith
  /// lights, the effects Necron units and buildings spawn for themselves, phase and teleport materials. Armies with no
  /// beam colour keep stock green.</summary>
  public bool NecronGlow { get; set; } = true;

  /// <summary>Parts whose object, material or texture name contains one of these keep their colours (blood, dust,
  /// debris inside impact effects).</summary>
  public List<string> SkipNames { get; set; } = new()
  {
    "Blood", "Gore", "Giblet", "Dust", "Dirt", "Smoke", "Sand", "Snow", "Water", "Mud", "Rock", "Stone", "Concrete",
    "Wood", "Glass", "Debris_Scrap", "Decal", "Distortion", "Heatwave",
  };

  /// <summary>Shaders never recoloured (lit debris meshes, decals).</summary>
  public List<string> SkipShaders { get; set; } = new() { "HDRP/Lit", "Shader Graphs/Base_Decal" };

  /// <summary>Per army: SpaceMarines, Orks, Necrons, AdeptusMechanicus, AstraMilitarum.</summary>
  public Dictionary<string, FactionColours> Factions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// colours.json: load, defaults, resolution. Resolve takes the shooter's battle slot as well as the army so a later
/// per-army-scheme override (scheme of the slot -> its own ColourSlots) can sit in front of the faction lookup there.
/// </summary>
internal static class Colours
{
  internal static ColourFile File = new();
  static DateTime _stamp;
  static string _lastError = "";

  internal static readonly (Faction Faction, string Key)[] Armies =
  {
    (Faction.SpaceMarine, "SpaceMarines"),
    (Faction.Ork, "Orks"),
    (Faction.Necron, "Necrons"),
    (Faction.AdeptusMechanicus, "AdeptusMechanicus"),
    (Faction.ImperialGuard, "AstraMilitarum"),
  };

  internal static string PathName => Path.Combine(Host.Folder, "colours.json");

  static readonly JsonSerializerOptions Json = new()
  {
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
  };

  /// <summary>True when some army has some colour set (else the spawn hook returns at once).</summary>
  internal static bool AnyActive { get; private set; }

  internal static string Load()
  {
    try
    {
      Directory.CreateDirectory(Host.Folder);
      if (!System.IO.File.Exists(PathName))
      {
        System.IO.File.WriteAllText(PathName, DefaultText);
      }
      var text = System.IO.File.ReadAllText(PathName);
      var f = JsonSerializer.Deserialize<ColourFile>(text, Json) ?? new ColourFile();
      // Case-insensitive keys whatever the deserializer built; aliases by the game's own faction names.
      var factions = new Dictionary<string, FactionColours>(StringComparer.OrdinalIgnoreCase);
      foreach (var kv in f.Factions)
      {
        factions[KeyOf(kv.Key) ?? kv.Key] = kv.Value ?? new FactionColours();
      }
      foreach (var (_, key) in Armies)
      {
        factions.TryAdd(key, new FactionColours());
      }
      f.Factions = factions;
      var problems = Validate(f);
      File = f;
      _stamp = System.IO.File.GetLastWriteTimeUtc(PathName);
      _lastError = "";
      Refresh();
      return "loaded " + PathName + (problems == "" ? "" : "; " + problems);
    }
    catch (Exception e)
    {
      // A broken file keeps the last good colours instead of switching everything back to stock mid-battle.
      _stamp = System.IO.File.Exists(PathName) ? System.IO.File.GetLastWriteTimeUtc(PathName) : _stamp;
      if (e.Message != _lastError)
      {
        _lastError = e.Message;
        Host.Logger.LogWarning("colours.json not loaded (kept the previous colours): " + e.Message);
      }
      return "not loaded: " + e.Message;
    }
  }

  internal static bool ChangedOnDisk()
  {
    try
    {
      return System.IO.File.Exists(PathName) && System.IO.File.GetLastWriteTimeUtc(PathName) != _stamp;
    }
    catch (IOException)
    {
      return false;
    }
  }

  internal static string Save()
  {
    Directory.CreateDirectory(Host.Folder);
    System.IO.File.WriteAllText(PathName, JsonSerializer.Serialize(File, Json));
    _stamp = System.IO.File.GetLastWriteTimeUtc(PathName);
    return "saved " + PathName + " (comments in the file are not kept)";
  }

  /// <summary>Recompute the fast-path flag after any change.</summary>
  internal static void Refresh()
  {
    AnyActive = File.Enabled && File.Factions.Values.Any(f => f.Enabled &&
      new[] { f.Beam, f.Projectile, f.Muzzle, f.Impact, f.Flame }.Any(s => Parse(s.Colour) != null)); // r19: flamer-only files count too
  }

  static string Validate(ColourFile f)
  {
    var bad = new List<string>();
    foreach (var kv in f.Factions)
    {
      if (KeyOf(kv.Key) == null)
      {
        bad.Add("unknown army '" + kv.Key + "'");
      }
      foreach (Category c in Enum.GetValues(typeof(Category)))
      {
        var s = kv.Value.Get(c);
        if (!string.IsNullOrWhiteSpace(s.Colour) && Parse(s.Colour) == null)
        {
          bad.Add($"{kv.Key}.{c}: '{s.Colour}' is not #RRGGBB");
        }
      }
    }
    return string.Join("; ", bad);
  }

  /// <summary>The colours.json key for a faction name or alias, or null.</summary>
  internal static string? KeyOf(string name)
  {
    var n = name.Replace(" ", "").Replace("_", "").ToLowerInvariant();
    return n switch
    {
      "spacemarines" or "spacemarine" or "spm" or "sm" => "SpaceMarines",
      "orks" or "ork" or "orc" or "orcs" => "Orks",
      "necrons" or "necron" or "nec" => "Necrons",
      "adeptusmechanicus" or "admech" or "adm" or "mechanicus" => "AdeptusMechanicus",
      "astramilitarum" or "imperialguard" or "imperialguards" or "guard" or "am" or "imp" or "ig" => "AstraMilitarum",
      _ => null,
    };
  }

  internal static string? KeyOf(Faction f) => Armies.FirstOrDefault(a => a.Faction == f).Key;

  /// <summary>
  /// The colour for an effect of an army, or null for stock. kind is the weapon's own category (Beam or Projectile),
  /// used by muzzle and impact slots that follow the weapon.
  /// </summary>
  internal static Target? Resolve(Faction faction, int battleSlot, Category category, Category kind)
  {
    var key = KeyOf(faction);
    // The army's scheme colour (DoW4 Painter's per-scheme rows) first: a beam weapon's beam colour, a gun's shot colour,
    // and their muzzle flashes and impacts unless colours.json gives those a colour of their own or switches follow off.
    // Flamers (Dec 25): their own scheme row and colours.json slot; never the beam colour, stock while those are empty.
    var weapon = kind is Category.Beam or Category.Flame ? kind : Category.Projectile;
    var schemeShot = weapon switch
    {
      Category.Beam => SchemeColours.BeamOf(battleSlot),
      Category.Flame => SchemeColours.FlameOf(battleSlot),
      _ => SchemeColours.ShotOf(battleSlot),
    };
    if (schemeShot == null && weapon == Category.Projectile && faction == Faction.Necron && File.NecronGlow && Host.NecronGlow())
    {
      // Necron gauss shots are green glow too: with no shot colour of their own they follow the scheme's beam colour.
      schemeShot = SchemeColours.BeamOf(battleSlot);
    }
    if (schemeShot is { } schemeHex)
    {
      FactionColours? f = key != null && File.Factions.TryGetValue(key, out var fcs) ? fcs : null;
      var mine = f?.Get(category);
      var follows = category == weapon
        || (category == Category.Muzzle || category == Category.Impact) && Parse(mine?.Colour) == null && (mine?.Follow ?? true);
      if (follows)
      {
        return Make(new ColourSlot { Colour = schemeHex }, "scheme", weapon, category == weapon ? 1f : mine?.Intensity ?? 1f);
      }
    }
    if (!File.Enabled)
    {
      return null;
    }
    if (key == null || !File.Factions.TryGetValue(key, out var fc) || fc == null || !fc.Enabled)
    {
      return null;
    }
    var slot = fc.Get(category);
    var t = Make(slot, key, category);
    var follow = slot.Follow ?? (category == Category.Muzzle || category == Category.Impact);
    if (t == null && follow && category != kind)
    {
      var own = fc.Get(weapon);
      t = Make(own, key, weapon, slot.Intensity);
    }
    return t;
  }

  static Target? Make(ColourSlot s, string army, Category c, float extra = 1f)
  {
    var rgb = Parse(s.Colour);
    if (rgb == null)
    {
      return null;
    }
    Hue.ToHsv(rgb.Value, out var h, out var sat, out var v);
    var intensity = Math.Max(0f, s.Intensity) * Math.Max(0f, extra);
    return new Target(h, sat, v, intensity, FormattableString.Invariant($"{army}.{c}={s.Colour!.Trim().ToUpperInvariant()}x{intensity:0.###}"));
  }

  internal static Color? Parse(string? hex)
  {
    if (string.IsNullOrWhiteSpace(hex))
    {
      return null;
    }
    var h = hex.Trim().TrimStart('#');
    if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
    {
      return null;
    }
    return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
  }

  internal static string Summary()
  {
    if (!File.Enabled)
    {
      return "colours off (master switch)";
    }
    var parts = new List<string>();
    foreach (var (_, key) in Armies)
    {
      if (!File.Factions.TryGetValue(key, out var f))
      {
        continue;
      }
      var set = Enum.GetValues(typeof(Category)).Cast<Category>()
        .Where(c => Parse(f.Get(c).Colour) != null)
        .Select(c => $"{c.ToString().ToLowerInvariant()} {f.Get(c).Colour}").ToList();
      if (set.Count > 0)
      {
        parts.Add($"{key}{(f.Enabled ? "" : " (off)")}: {string.Join(", ", set)}");
      }
    }
    return parts.Count == 0 ? "all stock colours" : string.Join("; ", parts);
  }

  /// <summary>Written when colours.json is missing: every army stock, with notes (comments are allowed in the file).</summary>
  const string DefaultText = @"// DoW4 Beam Colours: weapon effect colours per army.
// Categories: beam, projectile (bullets, bolts, tracers), muzzle (muzzle flashes, charge and cool-down glows),
// impact (impacts and explosions of that army's weapons), flame (flamers, burnas, skorchas, heat rays: stock unless
// given a colour; their flashes and impacts follow it).
//   ""colour"": ""#RRGGBB"" recolours the category; null keeps the stock look.
//   ""follow"": true (muzzle, impact) uses the weapon's own colour (its beam or projectile colour) while ""colour"" is null.
//   ""intensity"": brightness on top of the stock brightness (1 = stock).
// The picked colour gives hue and saturation; every effect keeps its own brightness, glow and transparency, and its
// white or grey parts (beam cores, smoke) stay as they are. Each player's colours show only on their own screen.
// The file is read again a few seconds after you save it, also during a battle.
{
  ""version"": 1,
  ""enabled"": true,
  ""minSaturation"": 0.3,
  ""moduleColours"": true,
  ""rampTextures"": true,
  ""lights"": true,
  ""vfxGraph"": true,
  ""factions"": {
    ""SpaceMarines"": {
      ""enabled"": true,
      ""beam"": { ""colour"": null },
      ""projectile"": { ""colour"": null },
      ""muzzle"": { ""colour"": null, ""follow"": true },
      ""impact"": { ""colour"": null, ""follow"": true }
    },
    ""Orks"": {
      ""enabled"": true,
      ""beam"": { ""colour"": null },
      ""projectile"": { ""colour"": null },
      ""muzzle"": { ""colour"": null, ""follow"": true },
      ""impact"": { ""colour"": null, ""follow"": true }
    },
    ""Necrons"": {
      ""enabled"": true,
      ""beam"": { ""colour"": null },
      ""projectile"": { ""colour"": null },
      ""muzzle"": { ""colour"": null, ""follow"": true },
      ""impact"": { ""colour"": null, ""follow"": true }
    },
    ""AdeptusMechanicus"": {
      ""enabled"": true,
      ""beam"": { ""colour"": null },
      ""projectile"": { ""colour"": null },
      ""muzzle"": { ""colour"": null, ""follow"": true },
      ""impact"": { ""colour"": null, ""follow"": true }
    },
    ""AstraMilitarum"": {
      ""enabled"": true,
      ""beam"": { ""colour"": null },
      ""projectile"": { ""colour"": null },
      ""muzzle"": { ""colour"": null, ""follow"": true },
      ""impact"": { ""colour"": null, ""follow"": true }
    }
  }
}
";
}

/// <summary>Hue and saturation replacement that keeps brightness (largest channel, so HDR intensity too) and alpha.</summary>
internal static class Hue
{
  /// <summary>Saturation of a colour after scaling its largest channel to 1 (works for HDR values).</summary>
  internal static float Saturation(Color c)
  {
    var m = Math.Max(c.r, Math.Max(c.g, c.b));
    if (m <= 1e-5f)
    {
      return 0f;
    }
    var n = Math.Min(c.r, Math.Min(c.g, c.b));
    return 1f - Math.Max(0f, n) / m;
  }

  internal static void ToHsv(Color c, out float h, out float s, out float v)
  {
    var max = Math.Max(c.r, Math.Max(c.g, c.b));
    var min = Math.Min(c.r, Math.Min(c.g, c.b));
    var d = max - min;
    v = max;
    s = max <= 1e-6f ? 0f : d / max;
    if (d <= 1e-6f)
    {
      h = 0f;
      return;
    }
    if (max == c.r)
    {
      h = (c.g - c.b) / d;
    }
    else if (max == c.g)
    {
      h = 2f + (c.b - c.r) / d;
    }
    else
    {
      h = 4f + (c.r - c.g) / d;
    }
    h /= 6f;
    if (h < 0f)
    {
      h += 1f;
    }
  }

  internal static Color FromHsv(float h, float s, float v)
  {
    h = (h - MathF.Floor(h)) * 6f;
    var i = (int)MathF.Floor(h) % 6;
    var f = h - MathF.Floor(h);
    var p = v * (1f - s);
    var q = v * (1f - s * f);
    var u = v * (1f - s * (1f - f));
    return i switch
    {
      0 => new Color(v, u, p, 1f),
      1 => new Color(q, v, p, 1f),
      2 => new Color(p, v, u, 1f),
      3 => new Color(p, q, v, 1f),
      4 => new Color(u, p, v, 1f),
      _ => new Color(v, p, q, 1f),
    };
  }

  internal static bool Coloured(Color c, float minSat) => Saturation(c) >= minSat && Math.Max(c.r, Math.Max(c.g, c.b)) > 1e-4f;

  /// <summary>The colour with the target's hue, its saturation scaled by the target's, its brightness (largest channel,
  /// HDR included) and alpha kept, times the intensity. The picked colour's own brightness is not used, so a dark pick
  /// does not dim the effect (intensity does that). Colours below minSat come back unchanged.</summary>
  internal static Color Apply(Color c, Target t, float minSat)
  {
    var m = Math.Max(c.r, Math.Max(c.g, c.b));
    if (m <= 1e-5f)
    {
      return c;
    }
    var s = Saturation(c);
    if (s < minSat)
    {
      return c;
    }
    var ns = Math.Clamp(s * t.S, 0f, 1f);
    var rgb = FromHsv(t.H, ns, 1f);
    var v = m * t.Intensity;
    return new Color(rgb.r * v, rgb.g * v, rgb.b * v, c.a);
  }
}
