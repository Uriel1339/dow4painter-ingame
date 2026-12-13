using System.Text.Json;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.Messages;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.Ingame.Config;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Serialization;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// A style palette that works across armies (shown as My Palette by PaletteSection). Save: a style's full material
/// (colors, materials, gradient, pattern, effect layers) is stored with the game's own serialization. Add: a saved style
/// goes straight into the open scheme's Custom Styles with a new identifier, and onto the selected parts.
/// File: BepInEx/config/DoW4Painter/palette.json
/// </summary>
[HarmonyPatch]
internal static class Palette
{
  internal sealed class Entry
  {
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Saved { get; set; } = "";
    /// <summary>ArmyPainterSchemeData.CURRENT_VERSION when it was saved; the game reads older versions itself.</summary>
    public int Version { get; set; }
    public int Flags { get; set; }
    /// <summary>Base64 of ArmyPainterMaterial.Serialize (the game's binary format).</summary>
    public string Data { get; set; } = "";
    public Dictionary<string, object?> Style { get; set; } = new();
  }

  static readonly string FilePath = Path.Combine(Paths.ConfigPath, "DoW4Painter", "palette.json");
  static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

  static ArmyPainterAdvancedSlotModule? _module;
  static ArmyPainterSchemeData? _scheme;
  static ArmyPainterMaterial? _clicked;
  static ArmyPainterMaterial? _copied;
  static bool _pickedByCopy;
  /// <summary>Null until the Painter reports a selection.</summary>
  static bool? _partsSelected;
  static List<Entry>? _items;
  static readonly HashSet<string> Seen = new();

  internal static List<Entry> Items
  {
    get
    {
      if (_items == null)
      {
        try
        {
          var read = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new() : new();
          // Exact repeats (same name and values) collapse into the first.
          _items = read.Where((x, i) => read.FindIndex(y => y.Name == x.Name && y.Data == x.Data) == i).ToList();
        }
        catch (Exception e)
        {
          Plugin.Logger.LogError("Palette file unreadable, starting empty (the file is kept): " + e.Message);
          File.Copy(FilePath, FilePath + ".bad", true);
          _items = new();
        }
      }
      return _items;
    }
  }

  static void Store()
  {
    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
    var tmp = FilePath + ".tmp";
    File.WriteAllText(tmp, JsonSerializer.Serialize(Items, Json));
    File.Move(tmp, FilePath, true);
    PaletteSection.MarkDirty();
  }

  // --- The Advanced painter's style slots: whichever of its methods runs first hands us the module. ---

  static void Capture(ArmyPainterAdvancedSlotModule module, string hook)
  {
    _module = module;
    if (Seen.Add(hook))
    {
      Plugin.Logger.LogInfo("Palette: style slots seen via " + hook);
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.Prepare))]
  static void Prepared(ArmyPainterAdvancedSlotModule __instance) => Capture(__instance, "Prepare");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.PopulateSlots))]
  static void Populated(ArmyPainterAdvancedSlotModule __instance) => Capture(__instance, "PopulateSlots");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.RefreshSlotTargets))]
  static void Refreshed(ArmyPainterAdvancedSlotModule __instance) => Capture(__instance, "RefreshSlotTargets");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.LoadScheme))]
  static void Loaded(ArmyPainterAdvancedSlotModule __instance, ArmyPainterSchemeData foundScheme)
  {
    Capture(__instance, "LoadScheme");
    _scheme = foundScheme;
    Plugin.Logger.LogInfo($"Palette: scheme loaded: \"{foundScheme?.Title}\" ({foundScheme?.Faction}), {foundScheme?.AdvancedStyles?.Count ?? 0} custom styles");
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.OnSlotClicked))]
  static void Clicked(ArmyPainterAdvancedSlotModule __instance, AbstractStyleSlotViewModel slot)
  {
    Capture(__instance, "OnSlotClicked");
    _clicked = slot?.ArmyPainterMaterial;
    _pickedByCopy = false;
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedModule), nameof(ArmyPainterAdvancedModule.OnPartsSelected))]
  static void PartsSelected(BodyPartsSelectedMessage obj)
  {
    var n = obj?.SelectedParts?.Count ?? 0;
    _partsSelected = n > 0 || (obj?.AddToSelection ?? false) && _partsSelected == true;
  }

  static AbstractStyleSlotViewModel? _hovered;
  static Vector2Int _part;
  static float _partAt = -10f;

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.HandleBodyPartHovered))]
  static void PartHovered(BodyPartHoveredMessage obj)
  {
    if (obj != null)
    {
      _part = obj.BodyPart;
      _partAt = Time.unscaledTime;
    }
  }

  /**
   * A saved style dropped on the model: the part under the cursor is selected the way a click on it selects it, then
   * painted. Without a part under the cursor, the selected parts are painted (if any).
   */
  internal static void PaintPartUnderCursor(string id)
  {
    var module = Module;
    if (module != null && Time.unscaledTime - _partAt < 0.5f && _part.x >= 0 && _part.y >= 0 && module._parent != null)
    {
      var parts = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      parts.Add(_part);
      module._parent.OnPartsSelected(new BodyPartsSelectedMessage(module, parts, false));
      _partsSelected = true;
      Plugin.Logger.LogInfo($"Palette: dropped on part {_part.x},{_part.y}");
    }
    Add(id);
  }
  static bool _gradientLogged;

  [HarmonyPostfix, HarmonyPatch(typeof(AbstractStyleSlotViewModel), nameof(AbstractStyleSlotViewModel.OnHovered))]
  static void HoverChanged(AbstractStyleSlotViewModel __instance, bool value)
  {
    if (value)
    {
      _hovered = __instance;
      var m = __instance.ArmyPainterMaterial;
      if (!_gradientLogged && m != null && m.MaterialType.ToString().Contains("Gradient"))
      {
        _gradientLogged = true;
        var g = m.GradientData;
        Plugin.Logger.LogInfo($"Palette: game swatch for {m.MaterialType}: Color {Hex(__instance.Color)}, GradientColor {Hex(__instance.GradientColor)} ({__instance.HasGradientDefault}), "
          + $"GradientSecondColor {Hex(__instance.GradientSecondColor)} ({__instance.HasGradientSecond}); style: color {Hex(m.Color)}, gradient {(g == null ? "-" : Hex(g.GradientColor) + " / " + Hex(g.GradientSecondColor))}");
      }
    }
    else if (_hovered != null && _hovered.Pointer == __instance.Pointer)
    {
      _hovered = null;
    }
  }

  /// <summary>The style whose swatch the cursor is on (any style section of the Painter), for dragging.</summary>
  internal static AbstractStyleSlotViewModel? UnderCursor() => _hovered != null && !_hovered.WasCollected && _hovered.ArmyPainterMaterial != null ? _hovered : null;

  /// <summary>The colors a game swatch shows (main, and the gradient bars when it has them).</summary>
  internal static (Color main, Color? first, Color? second) SwatchColors(AbstractStyleSlotViewModel vm) =>
    (vm.Color, vm.HasGradientDefault ? vm.GradientColor : null, vm.HasGradientSecond ? vm.GradientSecondColor : null);


  internal static ArmyPainterMaterial? Material(Entry e)
  {
    try
    {
      return Restore(e);
    }
    catch (Exception ex)
    {
      Plugin.Logger.LogWarning($"Palette: \"{e.Name}\" can't be read: {ex.Message}");
      return null;
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.CreateNewStyle))]
  static void Created(ArmyPainterAdvancedSlotModule __instance) => Capture(__instance, "CreateNewStyle");

  // The Painter's own Copy (button or Ctrl+C) also picks the style to save.
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterCopyPasteSection), nameof(ArmyPainterCopyPasteSection.TryCopy))]
  static void Copied(ArmyPainterCopyPasteSection __instance, bool __result)
  {
    var payload = __result ? __instance.CopyClipBoard?.CopiedPayload : null;
    var m = payload != null && payload.PayloadType == ArmyPainterCopyPayloadType.Material ? payload.TryCast<ArmyPainterMaterialCopyPayload>()?.CopiedMaterial : null;
    if (m == null)
    {
      return;
    }
    _copied = m;
    _pickedByCopy = true;
    Plugin.Logger.LogInfo($"Palette: style copied in the Painter: {m.MaterialType} {Hex(m.Color)}");
  }

  internal static ArmyPainterAdvancedSlotModule? Module => _module != null && !_module.WasCollected ? _module : null;

  /// <summary>The scheme open in the Advanced painter: from LoadScheme when that was seen, else the module's own field.</summary>
  internal static ArmyPainterSchemeData? Scheme => _scheme != null && !_scheme.WasCollected ? _scheme : Module?._workingScheme;

  /// <summary>The style the player last copied, or has selected (or last clicked), in the Advanced painter.</summary>
  internal static ArmyPainterMaterial? Selected()
  {
    if (_pickedByCopy && _copied != null && !_copied.WasCollected)
    {
      return _copied;
    }
    var module = Module;
    if (module != null && module.TryGetSelectedSlot(out var slot) && slot?.ArmyPainterMaterial != null)
    {
      return slot.ArmyPainterMaterial;
    }
    return _clicked != null && !_clicked.WasCollected ? _clicked : null;
  }

  // --- Serialization: the game's own binary format, plus a summary for people. ---

  internal static string Serialize(ArmyPainterMaterial m)
  {
    var ms = new Il2CppSystem.IO.MemoryStream();
    var w = new BinarySavegameWriter(ms);
    m.Serialize(w.Cast<ISavegameWriter>());
    w.Dispose();
    return Convert.ToBase64String(ms.ToArray().ToArray());
  }

  internal static ArmyPainterMaterial Restore(Entry e)
  {
    var ms = new Il2CppSystem.IO.MemoryStream((Il2CppStructArray<byte>)Convert.FromBase64String(e.Data));
    var r = new BinarySavegameReader(ms);
    var m = new ArmyPainterMaterial();
    m.Deserialize(r.Cast<ISavegameReader>(), e.Version);
    return m;
  }

  /// <summary>
  /// A style from its description (Describe's format): the game's default style with the described values on top.
  /// Reflective gradients: gradient.color is the first side, the style colour the stripe, gradient.color2 the other side.
  /// </summary>
  internal static ArmyPainterMaterial Build(JsonElement s)
  {
    var m = new ArmyPainterMaterial();
    var defaults = SharingHooks.Painter?.ArmyPainterSchemeService?.MaterialDefaultsConfig;
    if (defaults != null)
    {
      m.InitDefaultValues(defaults);
    }
    if (Text(s, "type") is { } type && Enum.TryParse<ArmyPainterMaterialType>(type, out var mt))
    {
      m.MaterialType = mt;
    }
    if (ColorOf(s, "color") is { } color)
    {
      m.Color = color;
    }
    m.SmoothnessValue = Num(s, "smoothness") ?? m.SmoothnessValue;
    m.MetallicValue = Num(s, "metallic") ?? m.MetallicValue;
    m.EmissionValue = Num(s, "emission") ?? m.EmissionValue;
    m.HueValue = Num(s, "hue") ?? m.HueValue;
    m.SaturationValue = Num(s, "saturation") ?? m.SaturationValue;
    m.LightnessValue = Num(s, "lightness") ?? m.LightnessValue;
    if (Text(s, "detail") is { Length: > 0 } detail)
    {
      m.DetailTexture = detail;
    }
    // The default style comes with its gradient, pattern and effect layers: their values are set in place.
    if (s.TryGetProperty("gradient", out var g) && g.ValueKind == JsonValueKind.Object && m.GradientData is { } gd)
    {
      if (Text(g, "type") is { } gt && Enum.TryParse<GradientType>(gt, out var gtype))
      {
        gd.GradientType = gtype;
      }
      gd.RotationX = Num(g, "rotationX") ?? gd.RotationX;
      gd.RotationY = Num(g, "rotationY") ?? gd.RotationY;
      gd.Width = Num(g, "width") ?? gd.Width;
      gd.GradientCenterOffset = Num(g, "center") ?? gd.GradientCenterOffset;
      gd.RadiusSize = Num(g, "radius") ?? gd.RadiusSize;
      gd.ReflectWideness = Num(g, "reflect") ?? gd.ReflectWideness;
      if (g.TryGetProperty("offset", out var off) && off.ValueKind == JsonValueKind.Array && off.GetArrayLength() == 3)
      {
        gd.RadialPositionOffset = new Vector3(off[0].GetSingle(), off[1].GetSingle(), off[2].GetSingle());
      }
      gd.GradientColor = ColorOf(g, "color") ?? gd.GradientColor;
      gd.Metallic = Num(g, "metallic") ?? gd.Metallic;
      gd.Smoothness = Num(g, "smoothness") ?? gd.Smoothness;
      gd.Emission = Num(g, "emission") ?? gd.Emission;
      gd.GradientSecondColor = ColorOf(g, "color2") ?? gd.GradientSecondColor;
      gd.MetallicSecond = Num(g, "metallic2") ?? gd.MetallicSecond;
      gd.SmoothnessSecond = Num(g, "smoothness2") ?? gd.SmoothnessSecond;
      gd.EmissionSecond = Num(g, "emission2") ?? gd.EmissionSecond;
    }
    if (s.TryGetProperty("pattern", out var p) && p.ValueKind == JsonValueKind.Object && m.PatternData is { } pd)
    {
      pd.Pattern = Text(p, "name") ?? pd.Pattern;
      pd.Color = ColorOf(p, "color") ?? pd.Color;
      pd.Strength = Num(p, "strength") ?? pd.Strength;
      pd.Metallic = Num(p, "metallic") ?? pd.Metallic;
      pd.Smoothness = Num(p, "smoothness") ?? pd.Smoothness;
      pd.Emission = Num(p, "emission") ?? pd.Emission;
    }
    if (s.TryGetProperty("effects", out var fx) && fx.ValueKind == JsonValueKind.Array)
    {
      var layers = new[] { m.EffectVariant1, m.EffectVariant2, m.EffectVariant3, m.EffectVariant4 };
      var i = 0;
      foreach (var f in fx.EnumerateArray())
      {
        var ev = i < layers.Length ? layers[i] : null;
        i++;
        if (ev == null || f.ValueKind != JsonValueKind.Object)
        {
          continue;
        }
        ev.Color = ColorOf(f, "color") ?? ev.Color;
        ev.Opacity = Num(f, "opacity") ?? ev.Opacity;
        ev.Contrast = Num(f, "contrast") ?? ev.Contrast;
        ev.Amount = Num(f, "amount") ?? ev.Amount;
        ev.Metallic = Num(f, "metallic") ?? ev.Metallic;
        ev.Smoothness = Num(f, "smoothness") ?? ev.Smoothness;
        ev.Emission = Num(f, "emission") ?? ev.Emission;
      }
    }
    return m;
  }

  static string? Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

  static float? Num(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : null;

  static Color? ColorOf(JsonElement e, string key)
  {
    var hex = Text(e, key);
    return hex is { Length: 7 } && int.TryParse(hex[1..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var v)
      ? new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f) : null;
  }

  internal static string Hex(Color c)
  {
    static int B(float v) => (int)Math.Round(Math.Clamp(v, 0f, 1f) * 255f);
    return $"#{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
  }

  static float R(float v) => (float)Math.Round(v, 3);

  /// <summary>A mirrored copy of the style open in the style editor, for the unit's other side (CommanderSlayer on
  /// Discord, Dec 11: "I wish there was a setting to flip the style for shoulders. Redoing it for each different type of
  /// shoulder is a pain"). A gradient lies in the whole model's space (tested Dec 11 on a Terminator: one Left/Right
  /// Split made one shoulder pad black and the other white), so the copy turns it to the mirror image across the
  /// model's middle: rotation Y becomes 360 minus it (0/270 on the left pad looked as 0/90 on the right; 145/245 as
  /// 145/115), a radial gradient's centre moves to the other side. Added to Custom Styles as "... (mirrored)", painted
  /// on the selected parts if any.</summary>
  internal static string MirrorEdited()
  {
    var m = PatternTiles.Picker is { WasCollected: false } picker ? picker._setMaterial : null;
    if (m == null)
    {
      return "Open the style in the Painter's style editor first (edit the style on the first shoulder), then press this";
    }
    return Mirror(m);
  }

  /// <summary>For the dev bridge: the custom style of the scheme being edited with that name, mirrored.</summary>
  internal static string MirrorNamed(string name)
  {
    var styles = Studio.Painter?._workingScheme?.AdvancedStyles;
    for (var i = 0; styles != null && i < styles.Count; i++)
    {
      if (styles[i]?.DisplayName == name)
      {
        return Mirror(styles[i]);
      }
    }
    return "no custom style named " + name;
  }

  static string Mirror(ArmyPainterMaterial m)
  {
    var g = m.GradientData;
    if (g == null || g.GradientType.ToString() == "None")
    {
      return "This style has no gradient, so it looks the same on both sides: apply it to the other side as it is";
    }
    var d = Describe(m);
    if (d["gradient"] is Dictionary<string, object?> gd)
    {
      gd["rotationY"] = R(((360f - g.RotationY) % 360f + 360f) % 360f);
      gd["offset"] = new[] { R(-g.RadialPositionOffset.x), R(g.RadialPositionOffset.y), R(g.RadialPositionOffset.z) };
    }
    var name = (string.IsNullOrEmpty(m.DisplayName) ? "Style" : m.DisplayName) + " (mirrored)";
    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(d));
    AddBuilt(name, doc.RootElement.Clone());
    return $"Added \"{name}\" to Custom Styles: select the other side's parts and click it (selected parts were painted with it)";
  }

  internal static Dictionary<string, object?> Describe(ArmyPainterMaterial m)
  {
    var d = new Dictionary<string, object?>
    {
      ["type"] = m.MaterialType.ToString(),
      ["color"] = Hex(m.Color),
      ["smoothness"] = R(m.SmoothnessValue),
      ["metallic"] = R(m.MetallicValue),
      ["emission"] = R(m.EmissionValue),
      ["hue"] = R(m.HueValue),
      ["saturation"] = R(m.SaturationValue),
      ["lightness"] = R(m.LightnessValue),
      ["detail"] = m.DetailTexture ?? "",
    };
    // Unused gradient and pattern settings aren't saved by the game, so they're left out here too.
    var g = m.GradientData;
    if (g != null && g.GradientType.ToString() != "None")
    {
      d["gradient"] = new Dictionary<string, object?>
      {
        ["type"] = g.GradientType.ToString(), ["rotationX"] = R(g.RotationX), ["rotationY"] = R(g.RotationY), ["width"] = R(g.Width),
        ["center"] = R(g.GradientCenterOffset), ["radius"] = R(g.RadiusSize), ["reflect"] = R(g.ReflectWideness),
        ["color"] = Hex(g.GradientColor), ["metallic"] = R(g.Metallic), ["smoothness"] = R(g.Smoothness), ["emission"] = R(g.Emission),
        ["color2"] = Hex(g.GradientSecondColor), ["metallic2"] = R(g.MetallicSecond), ["smoothness2"] = R(g.SmoothnessSecond), ["emission2"] = R(g.EmissionSecond),
        ["offset"] = new[] { R(g.RadialPositionOffset.x), R(g.RadialPositionOffset.y), R(g.RadialPositionOffset.z) },
      };
    }
    var p = m.PatternData;
    if (p != null && !string.IsNullOrEmpty(p.Pattern))
    {
      d["pattern"] = new Dictionary<string, object?>
      {
        ["name"] = p.Pattern ?? "", ["color"] = Hex(p.Color), ["strength"] = R(p.Strength), ["metallic"] = R(p.Metallic), ["smoothness"] = R(p.Smoothness), ["emission"] = R(p.Emission),
      };
    }
    var effects = new List<object?>();
    foreach (var ev in new[] { m.EffectVariant1, m.EffectVariant2, m.EffectVariant3, m.EffectVariant4 })
    {
      effects.Add(ev == null ? null : new Dictionary<string, object?>
      {
        ["color"] = Hex(ev.Color), ["opacity"] = R(ev.Opacity), ["contrast"] = R(ev.Contrast), ["amount"] = R(ev.Amount),
        ["metallic"] = R(ev.Metallic), ["smoothness"] = R(ev.Smoothness), ["emission"] = R(ev.Emission),
      });
    }
    d["effects"] = effects;
    return d;
  }

  static object View(Entry e) => new { id = e.Id, name = e.Name, saved = e.Saved, style = e.Style };

  internal static void Status(string message, bool error = false, string? flash = null)
  {
    Plugin.Logger.Log(error ? BepInEx.Logging.LogLevel.Warning : BepInEx.Logging.LogLevel.Info, "Palette: " + message);
    if (flash != null)
    {
      PaletteSection.Flash(flash);
    }
    BrowserPanel.Send(new { type = error ? "palette-error" : "palette-status", message });
  }

  // --- Commands (main thread): from the Palette page and the hotkeys. ---

  internal static void SendList()
  {
    var sel = Selected();
    BrowserPanel.Send(new { type = "palette", items = Items.Select(View).ToList(), selected = sel == null ? null : new { name = sel.DisplayName ?? "", style = Describe(sel) } });
  }

  /// <summary>Saves the selected style. Ctrl+Shift+S in the Painter, or the page's Save button.</summary>
  internal static void SaveSelected(string? name)
  {
    var m = Selected();
    if (m == null)
    {
      Status("Select a style in the Advanced painter first (click its swatch).", true, "Select a style first");
      return;
    }
    SaveMaterial(m, name, true);
  }

  /// <summary>
  /// Saves a style to the palette. <paramref name="update"/> ("+", Ctrl+Shift+S): a style already saved under that name
  /// is updated. Otherwise (dropped on My Palette) nothing is overwritten: the same style again is ignored, a different
  /// one under a taken name gets a number.
  /// </summary>
  internal static void SaveMaterial(ArmyPainterMaterial m, string? name, bool update)
  {
    var e = new Entry
    {
      Id = Guid.NewGuid().ToString("N")[..10],
      Version = ArmyPainterSchemeData.CURRENT_VERSION,
      Flags = (int)ArmyPainterMaterialCopyFlags.All,
      Data = Serialize(m),
      Style = Describe(m),
      Saved = DateTime.UtcNow.ToString("o"),
    };
    var given = (name ?? "").Trim();
    e.Name = given != "" ? given[..Math.Min(60, given.Length)] : !string.IsNullOrWhiteSpace(m.DisplayName) ? m.DisplayName : "Style " + (Items.Count + 1);
    // Does it read back the same? Logged, so a game update that changes the format shows up.
    try
    {
      var again = JsonSerializer.Serialize(Describe(Restore(e)));
      var first = JsonSerializer.Serialize(e.Style);
      Plugin.Logger.LogInfo(again == first ? "Palette: read-back check OK" : "Palette: read-back differs\n  saved: " + first + "\n  read:  " + again);
    }
    catch (Exception ex)
    {
      Plugin.Logger.LogError("Palette: read-back failed: " + ex);
    }
    static bool Taken(Entry x, string n) => string.Equals(x.Name.Trim(), n.Trim(), StringComparison.OrdinalIgnoreCase);
    if (!update)
    {
      var want = JsonSerializer.Serialize(e.Style);
      if (Items.Any(x => Taken(x, e.Name) && JsonSerializer.Serialize(x.Style) == want))
      {
        Status($"\"{e.Name}\" is already in your palette.", flash: "Already saved: " + e.Name);
        return;
      }
      var baseName = e.Name;
      for (var n = 2; Items.Any(x => Taken(x, e.Name)); n++)
      {
        e.Name = $"{baseName} {n}";
      }
    }
    var same = Items.FindIndex(x => Taken(x, e.Name));
    if (same >= 0)
    {
      e.Id = Items[same].Id;
      Items[same] = e;
    }
    else
    {
      Items.Insert(0, e);
    }
    Store();
    Status($"{(same >= 0 ? "Updated" : "Saved")} \"{e.Name}\" ({e.Style["type"]} {e.Style["color"]}). {Items.Count} styles in your palette.", flash: (same >= 0 ? "Updated: " : "Saved: ") + e.Name);
    SendList();
  }

  /// <summary>Adds a saved style to the open army's Custom Styles; <paramref name="paint"/>: also on the selected parts.</summary>
  internal static void Add(string id, bool paint = true)
  {
    var e = Items.Find(x => x.Id == id);
    if (e != null)
    {
      AddMaterial(e.Name, () => Restore(e), paint);
    }
  }

  /// <summary>Adds a Community Palette style (built from its description) like a saved one.</summary>
  internal static void AddCommunity(string id)
  {
    var e = Community.Items.Find(x => x.Id == id);
    if (e != null)
    {
      AddBuilt(e.Name, e.Style);
    }
  }

  /// <summary>Adds a style built from its description (Community or Citadel Palette) and paints the selected parts.</summary>
  internal static void AddBuilt(string name, JsonElement style) => AddMaterial(name, () => Build(style), true);

  /// <summary>The style into the open scheme's Custom Styles (an identical one there is reused); returns it and whether
  /// it was made. <paramref name="quiet"/>: no status message (the palette's edit pen).</summary>
  internal static (ArmyPainterMaterial? Target, bool Made) AddMaterial(string name, Func<ArmyPainterMaterial> make, bool paint, bool quiet = false)
  {
    var e = new { Name = name };
    var module = Module;
    // The scheme open in the Advanced painter: from LoadScheme when that was seen, else the module's own field.
    var scheme = _scheme != null && !_scheme.WasCollected ? _scheme : module?._workingScheme;
    if (module == null || scheme == null)
    {
      Status("Open the Advanced painter first, then add the style again.", true, "Open a scheme first");
      return (null, false);
    }
    var styles = scheme.AdvancedStyles;
    var saved = make();
    var want = JsonSerializer.Serialize(Describe(saved));
    // Already in this army's Custom Styles (same name and values): use that one instead of making a copy.
    ArmyPainterMaterial? target = null;
    for (var i = 0; i < styles.Count && target == null; i++)
    {
      if (styles[i].DisplayName == e.Name && JsonSerializer.Serialize(Describe(styles[i])) == want)
      {
        target = styles[i];
      }
    }
    var made = target == null;
    if (target == null)
    {
      var before = styles.Count;
      if (before >= ArmyPainterAdvancedSlotModule.MAX_ADVANCED_SLOTS)
      {
        Status($"Custom Styles is full ({before}). Delete one in the Painter first.", true, "Custom Styles is full");
        return (null, false);
      }
      // Straight into Custom Styles with a new identifier. Not through the Painter's "+": that opens the style editor
      // on a default style, and the editor writes its own values back over the saved ones.
      target = saved;
      target.Identifier = "style_" + new string(Convert.ToBase64String(Guid.NewGuid().ToByteArray()).Where(char.IsLetterOrDigit).ToArray());
      target.IsBuiltIn = false;
      target.DisplayName = e.Name;
      styles.Add(target);
      module.PopulateSlots();
      // Rebuilding the lists leaves the Current Model / All Army swatches without colors until they are refilled.
      module.RefreshBaseValues();
      module.RefreshBaseTargets();
      Plugin.Logger.LogInfo($"Palette: added \"{e.Name}\" as {target.Identifier}");
    }
    // Like clicking the style in Custom Styles: the selected parts get it. Then the swatches and the model redraw.
    if (paint)
    {
      module.ApplySelectedMaterial(target.Identifier, ArmyPainterAdvancedStyleTarget.StyleSource.AdvancedStyle);
      Studio.Parts.AfterPaint();
    }
    module.RefreshSlotTargets();
    RefreshSwatch(module, target.Identifier);
    module._setPreviewDirtyAction?.Invoke();
    var check = JsonSerializer.Serialize(Describe(target)) == want;
    if (quiet)
    {
      return (target, made);
    }
    Status((made ? $"Added \"{e.Name}\" to Custom Styles" : $"\"{e.Name}\" is already in Custom Styles") + (_partsSelected switch { true => " and painted the selected parts with it.", false => ". Select parts first to paint them with it.", null => "; selected parts are painted with it." }),
      flash: paint && _partsSelected == true ? "Painted with " + e.Name : made ? "Added to Custom Styles" : "Select model parts first, then click"
      + (check ? "" : " (some values differ from the saved style: see the log)"));
    if (!check)
    {
      Plugin.Logger.LogInfo("Palette: added style values\n  saved: " + want + "\n  added: " + JsonSerializer.Serialize(Describe(target)));
    }
    return (target, made);
  }

  // --- The edit pen on My Palette and the unit palette (Andreas, Dec 13: "we really need to let players modify ... My
  // Palette, and that first category which is the unit-specific palette"). The style goes into Custom Styles without
  // painting anything, the game's own style editor opens on it, and Save Style writes the result back to the palette
  // entry. A style added only for the edit leaves Custom Styles again when the editor closes. ---

  sealed class PaletteEdit
  {
    public string EntryId = "";
    /// <summary>Null: My Palette; else the unit palette of this archetype.</summary>
    public string? Archetype;
    public string Identifier = "";
    public bool Made;
  }

  static PaletteEdit? _edit;
  static string? _removeId;
  static int _removeAt = -1;

  /// <summary>The pen on a palette swatch: <paramref name="archetype"/> null for My Palette.</summary>
  internal static void Edit(string entryId, string? archetype)
  {
    var e = archetype == null ? Items.Find(x => x.Id == entryId) : UnitPalette.Find(entryId);
    if (e == null)
    {
      return;
    }
    if (Studio.Painter?.InEditMode != true)
    {
      Status("Click Edit Scheme first, then the pen edits the palette style.", true, "Click Edit Scheme first");
      PaletteSection.Flash("Click Edit Scheme first");
      return;
    }
    var (target, made) = AddMaterial(e.Name, () => Restore(e), false, true);
    var module = Module;
    if (target == null || module == null)
    {
      return;
    }
    var slots = module.AdvancedSlots?.Slots;
    AbstractStyleSlotViewModel? slot = null;
    for (var i = 0; slots != null && i < slots.Count && slot == null; i++)
    {
      var s = slots[i]?.TryCast<AbstractStyleSlotViewModel>();
      if (s != null && s.Identifier == target.Identifier)
      {
        slot = s;
      }
    }
    if (slot == null)
    {
      Plugin.Logger.LogInfo($"Palette: edit: no Custom Styles swatch for {target.Identifier}");
      if (made)
      {
        RemoveStyle(target.Identifier);
      }
      return;
    }
    _edit = new PaletteEdit { EntryId = entryId, Archetype = archetype, Identifier = target.Identifier, Made = made };
    Plugin.Logger.LogInfo($"Palette: editing \"{e.Name}\" ({(archetype == null ? "My Palette" : "unit palette " + archetype)}) as {target.Identifier}{(made ? " (added for the edit)" : "")}");
    slot.ClickEdit();
  }

  /// <summary>The style the editor is on as it saves or cancels (null: unknown).</summary>
  static string? EditorStyle(ArmyPainterAdvancedMaterialPropertiesViewModel editor)
  {
    try
    {
      return editor.GetSlot()?.ArmyPainterMaterial?.Identifier;
    }
    catch (Exception)
    {
      return null;
    }
  }

  /// <summary>Only the palette edit's own style counts: another style's editor closing ends a palette edit left open
  /// (the editor closed some other way) without touching the palette.</summary>
  static PaletteEdit? TakeEdit(string? editing)
  {
    var edit = _edit;
    _edit = null;
    if (edit != null && editing != null && editing != edit.Identifier)
    {
      Plugin.Logger.LogInfo($"Palette: the editor closed on {editing}, not the palette edit's {edit.Identifier}; palette unchanged");
      return null;
    }
    return edit;
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterAdvancedMaterialPropertiesViewModel), nameof(ArmyPainterAdvancedMaterialPropertiesViewModel.OnFinishAndSaveEdit))]
  static void EditSaving(ArmyPainterAdvancedMaterialPropertiesViewModel __instance, out string? __state) => __state = EditorStyle(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedMaterialPropertiesViewModel), nameof(ArmyPainterAdvancedMaterialPropertiesViewModel.OnFinishAndSaveEdit))]
  static void EditSaved(string? __state)
  {
    var edit = TakeEdit(__state);
    if (edit == null)
    {
      return;
    }
    try
    {
      ArmyPainterMaterial? m = null;
      var styles = Scheme?.AdvancedStyles;
      for (var i = 0; styles != null && i < styles.Count && m == null; i++)
      {
        if (styles[i]?.Identifier == edit.Identifier)
        {
          m = styles[i];
        }
      }
      if (m == null)
      {
        Plugin.Logger.LogInfo($"Palette: edit saved, but {edit.Identifier} isn't in Custom Styles any more");
        return;
      }
      var name = UpdateEntry(edit, m);
      if (name != null)
      {
        if (edit.Archetype == null)
        {
          Status($"Updated \"{name}\" in My Palette.", flash: "Updated: " + name);
        }
        else
        {
          Palette.Status($"Updated \"{name}\" in the {UnitPalette.UnitName} palette.");
          PaletteSection.FlashUnit("updated " + name);
        }
      }
    }
    catch (Exception ex)
    {
      Plugin.Logger.LogError("Palette: edit save failed: " + ex);
    }
    finally
    {
      if (edit.Made)
      {
        // A few frames on, once the editor has closed.
        _removeId = edit.Identifier;
        _removeAt = Time.frameCount + 3;
      }
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterAdvancedMaterialPropertiesViewModel), nameof(ArmyPainterAdvancedMaterialPropertiesViewModel.OnCancelEdit))]
  static void EditCancelling(ArmyPainterAdvancedMaterialPropertiesViewModel __instance, out string? __state) => __state = EditorStyle(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedMaterialPropertiesViewModel), nameof(ArmyPainterAdvancedMaterialPropertiesViewModel.OnCancelEdit))]
  static void EditCancelled(string? __state)
  {
    var edit = TakeEdit(__state);
    if (edit != null && edit.Made)
    {
      _removeId = edit.Identifier;
      _removeAt = Time.frameCount + 3;
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedMaterialPropertiesViewModel), nameof(ArmyPainterAdvancedMaterialPropertiesViewModel.DeleteMaterial))]
  static void EditDeleted()
  {
    // Deleted in the editor: gone from Custom Styles already; the palette entry stays.
    _edit = null;
  }

  /// <summary>The palette entry takes the edited style's values (and its name, if renamed in the editor).</summary>
  static string? UpdateEntry(PaletteEdit edit, ArmyPainterMaterial m)
  {
    var e = edit.Archetype == null ? Items.Find(x => x.Id == edit.EntryId) : UnitPalette.FindIn(edit.Archetype, edit.EntryId);
    if (e == null)
    {
      return null;
    }
    e.Version = ArmyPainterSchemeData.CURRENT_VERSION;
    e.Flags = (int)ArmyPainterMaterialCopyFlags.All;
    e.Data = Serialize(m);
    e.Style = Describe(m);
    e.Saved = DateTime.UtcNow.ToString("o");
    if (!string.IsNullOrWhiteSpace(m.DisplayName))
    {
      e.Name = m.DisplayName.Trim()[..Math.Min(60, m.DisplayName.Trim().Length)];
    }
    if (edit.Archetype == null)
    {
      Store();
      SendList();
    }
    else
    {
      UnitPalette.Changed();
    }
    Plugin.Logger.LogInfo($"Palette: \"{e.Name}\" updated from the style editor ({e.Style["type"]} {e.Style["color"]})");
    return e.Name;
  }

  /// <summary>Every frame: a style added only for a palette edit leaves Custom Styles once the editor has closed.</summary>
  internal static void EveryFrame()
  {
    if (_removeAt < 0 || Time.frameCount < _removeAt)
    {
      return;
    }
    var id = _removeId;
    _removeAt = -1;
    _removeId = null;
    if (id != null)
    {
      RemoveStyle(id);
    }
  }

  static void RemoveStyle(string identifier)
  {
    var module = Module;
    var styles = Scheme?.AdvancedStyles;
    if (module == null || styles == null)
    {
      return;
    }
    try
    {
      for (var i = styles.Count - 1; i >= 0; i--)
      {
        if (styles[i]?.Identifier == identifier)
        {
          styles.RemoveAt(i);
        }
      }
      module.PopulateSlots();
      module.RefreshBaseValues();
      module.RefreshBaseTargets();
      module.RefreshSlotTargets();
      module._setPreviewDirtyAction?.Invoke();
      Plugin.Logger.LogInfo($"Palette: {identifier} (added for a palette edit) left Custom Styles");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogError("Palette: removing the edit's style failed: " + e);
    }
  }

  static void RefreshSwatch(ArmyPainterAdvancedSlotModule module, string identifier)
  {
    var slots = module.AdvancedSlots?.Slots;
    for (var i = 0; slots != null && i < slots.Count; i++)
    {
      var slot = slots[i]?.TryCast<AbstractStyleSlotViewModel>();
      if (slot != null && slot.Identifier == identifier)
      {
        slot.RefreshMaterialColors();
      }
    }
  }

  internal static void Rename(string id, string name)
  {
    var e = Items.Find(x => x.Id == id);
    if (e != null && !string.IsNullOrWhiteSpace(name))
    {
      e.Name = name.Trim()[..Math.Min(60, name.Trim().Length)];
      Store();
    }
    SendList();
  }

  internal static void Delete(string id)
  {
    Items.RemoveAll(x => x.Id == id);
    Store();
    SendList();
  }

  internal static void Move(string id, int by)
  {
    var i = Items.FindIndex(x => x.Id == id);
    var j = i + by;
    if (i >= 0 && j >= 0 && j < Items.Count)
    {
      (Items[i], Items[j]) = (Items[j], Items[i]);
      Store();
    }
    SendList();
  }
}
