using System.Security.Cryptography;
using System.Text;
using KingArt.Dow.ArmyPainter;

namespace DoW4Painter.Freehand;

/// <summary>
/// Rem-Forge Mark VII's helmet (Andreas, Dec 13: "free-hand painting doesn't work on the mk7 helmet"). The helmet is
/// its own mesh ("RemForge_MkVII") with its own ArmyPainterModelBaker (model data "RemForge_MarkVII_&lt;body&gt;"), not
/// one of the Painter's bakers. Rem-Forge bakes it again whenever the Painter's preview changes (RefreshPreview,
/// SetBakerDirty), through the game's RenderCallback, so the bake hook draws the helmet's paint there like on any part.
/// The paint is kept under a key of its own per unit and helmet: md5 of "RemForge_MarkVII|&lt;unit's first model
/// GUID&gt;|&lt;model data name&gt;" (32 hex digits, like the Painter's GUIDs, so sharing takes it as it is). Rem-Forge's
/// own files are never touched.
/// </summary>
internal static class Helmet
{
  internal const string DataPrefix = "RemForge_MarkVII_";
  internal const string MeshName = "RemForge_MkVII";

  // The helmet bakers seen in the Painter, by model data name, with when they last baked.
  static readonly Dictionary<string, (ArmyPainterModelBaker Baker, float At)> Seen = new();
  static readonly Dictionary<string, string> Keys = new();

  internal static bool Is(ArmyPainterModelBaker? baker) =>
    baker != null && !baker.WasCollected && (baker._modelData?.name ?? "").StartsWith(DataPrefix, StringComparison.Ordinal);

  /// <summary>The bake hook saw a helmet bake in the Painter.</summary>
  internal static void Baked(ArmyPainterModelBaker baker)
  {
    var name = baker._modelData?.name ?? "";
    if (name != "")
    {
      Seen[name] = (baker, UnityEngine.Time.realtimeSinceStartup);
    }
  }

  /// <summary>The helmet on show: the helmet baker that baked last in the Painter.</summary>
  internal static ArmyPainterModelBaker? Live()
  {
    ArmyPainterModelBaker? best = null;
    var at = float.MinValue;
    foreach (var (name, entry) in Seen.ToList())
    {
      if (entry.Baker == null || entry.Baker.WasCollected)
      {
        Seen.Remove(name);
        continue;
      }
      if (entry.At > at)
      {
        best = entry.Baker;
        at = entry.At;
      }
    }
    return best;
  }

  /// <summary>The paint key of a helmet on the unit on show ("" when the unit has no Painter baker yet).</summary>
  internal static string Key(ArmyPainterModelBaker helmet)
  {
    var unit = Game.Bakers().Select(b => b.AssetGUID ?? "").FirstOrDefault(g => g != "") ?? "";
    // Unity's == sees a destroyed model data (another helmet mod swapped it, Dec 14: Vesper II); ?. doesn't, and .name
    // then threw on every stroke
    var data = helmet == null ? null : helmet._modelData;
    var name = data != null ? data.name ?? "" : "";
    if (unit == "" || name == "")
    {
      return "";
    }
    var text = "RemForge_MarkVII|" + unit + "|" + name;
    if (Keys.TryGetValue(text, out var key))
    {
      return key;
    }
    key = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    Keys[text] = key;
    return key;
  }

  internal static string Describe() =>
    Seen.Count == 0 ? "no Mark VII helmet baked in the Painter yet"
    : string.Join(", ", Seen.Select(kv => $"{kv.Key} ({(kv.Value.Baker == null || kv.Value.Baker.WasCollected ? "gone" : Key(kv.Value.Baker))}, {UnityEngine.Time.realtimeSinceStartup - kv.Value.At:0.0} s ago)"));
}
