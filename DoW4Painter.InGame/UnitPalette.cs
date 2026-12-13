using System.Text.Json;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using BepInEx;

namespace DoW4Painter.InGame;

/// <summary>
/// Styles saved per unit type, shown as "&lt;unit&gt; Palette" at the top of the Styles tab (PaletteSection; Andreas and
/// The Moon Man on Discord, Dec 11: "Intercessor Palette", and "Terminator Palette" once you switch to a Terminator).
/// Same entries as My Palette (the game's own style serialization), keyed by the unit's archetype; a click puts the style
/// into Custom Styles and onto the selected parts, which changes only this unit. File:
/// BepInEx/config/DoW4Painter/unit-palette.json. Plan: dev_docs/plans/2026-12-11_unit-palette.md.
/// </summary>
internal static class UnitPalette
{
  static readonly string FilePath = Path.Combine(Paths.ConfigPath, "DoW4Painter", "unit-palette.json");
  static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
  static Dictionary<string, List<Palette.Entry>>? _all;

  static Dictionary<string, List<Palette.Entry>> All
  {
    get
    {
      if (_all == null)
      {
        try
        {
          _all = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, List<Palette.Entry>>>(File.ReadAllText(FilePath)) : null;
        }
        catch (Exception e)
        {
          Plugin.Logger.LogError("Unit palette file unreadable, starting empty (the file is kept as .bad): " + e.Message);
          File.Copy(FilePath, FilePath + ".bad", true);
        }
        _all ??= new();
      }
      return _all;
    }
  }

  /// <summary>The unit type on show in the Painter (its archetype id), or null.</summary>
  internal static string? Archetype => Studio.Scene?._archetype?.Identifier is { Length: > 0 } a ? a : null;

  /// <summary>The unit's name as the Painter shows it ("Intercessor"), else its archetype.</summary>
  internal static string UnitName
  {
    get
    {
      var name = Studio.Painter?.SelectedModel;
      return !string.IsNullOrWhiteSpace(name) ? name.Trim() : Archetype ?? "Unit";
    }
  }

  /// <summary>The section's title.</summary>
  internal static string Title => UnitName + " Palette";

  /// <summary>The styles saved for the unit on show.</summary>
  internal static List<Palette.Entry> Items => Archetype is { } a && All.TryGetValue(a, out var list) ? list : new();

  static void Store()
  {
    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
    var tmp = FilePath + ".tmp";
    File.WriteAllText(tmp, JsonSerializer.Serialize(All, Json));
    File.Move(tmp, FilePath, true);
    PaletteSection.MarkDirty();
  }

  /// <summary>"+": the selected style saved for the unit on show (a style of the same name there is updated).</summary>
  internal static void SaveSelected(string? name = null)
  {
    var archetype = Archetype;
    var m = Palette.Selected();
    if (archetype == null)
    {
      Palette.Status("No unit on show.", true);
      return;
    }
    if (m == null)
    {
      Palette.Status("Select a style first (click its swatch), then + saves it for this unit.", true);
      PaletteSection.FlashUnit("select a style first, then +");
      return;
    }
    SaveMaterial(archetype, m, name);
  }

  /// <summary>A style saved for a unit type (a style of the same name there is updated).</summary>
  internal static void SaveMaterial(string archetype, ArmyPainterMaterial m, string? name)
  {
    var given = (name ?? "").Trim();
    var e = new Palette.Entry
    {
      Id = Guid.NewGuid().ToString("N")[..10],
      Version = ArmyPainterSchemeData.CURRENT_VERSION,
      Flags = (int)ArmyPainterMaterialCopyFlags.All,
      Data = Palette.Serialize(m),
      Style = Palette.Describe(m),
      Saved = DateTime.UtcNow.ToString("o"),
      Name = given != "" ? given[..Math.Min(60, given.Length)] : !string.IsNullOrWhiteSpace(m.DisplayName) ? m.DisplayName : "Style",
    };
    if (!All.TryGetValue(archetype, out var list))
    {
      All[archetype] = list = new();
    }
    var same = list.FindIndex(x => string.Equals(x.Name.Trim(), e.Name.Trim(), StringComparison.OrdinalIgnoreCase));
    if (same >= 0)
    {
      e.Id = list[same].Id;
      list[same] = e;
    }
    else
    {
      list.Insert(0, e);
    }
    Store();
    Palette.Status($"{(same >= 0 ? "Updated" : "Saved")} \"{e.Name}\" for {UnitName} ({archetype}); {list.Count} style(s) in its palette.");
    PaletteSection.FlashUnit((same >= 0 ? "updated " : "saved ") + e.Name);
  }

  /// <summary>A click: the style into Custom Styles and onto the selected parts.</summary>
  internal static void Add(string id)
  {
    if (Items.Find(x => x.Id == id) is { } e)
    {
      Palette.AddMaterial(e.Name, () => Palette.Restore(e), true);
    }
  }

  internal static Palette.Entry? Find(string id) => Items.Find(x => x.Id == id);

  internal static Palette.Entry? FindIn(string archetype, string id) => All.TryGetValue(archetype, out var list) ? list.Find(x => x.Id == id) : null;

  /// <summary>An entry was changed in place (the edit pen): saved, and the section redraws.</summary>
  internal static void Changed() => Store();

  internal static void Rename(string id, string name)
  {
    if (Find(id) is { } e && !string.IsNullOrWhiteSpace(name))
    {
      e.Name = name.Trim()[..Math.Min(60, name.Trim().Length)];
      Store();
    }
  }

  internal static void Delete(string id)
  {
    if (Archetype is { } a && All.TryGetValue(a, out var list) && list.RemoveAll(x => x.Id == id) > 0)
    {
      if (list.Count == 0)
      {
        All.Remove(a);
      }
      Store();
    }
  }
}
