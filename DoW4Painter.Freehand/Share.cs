using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DoW4Painter.Freehand;

/// <summary>
/// Freehand paint that travels with scheme codes (Andreas, Dec 10: the next painter release). The painter mod's code
/// sharing (DoW4Painter.InGame DecalShare) calls these two through reflection: Export packs a scheme's paint folder
/// (paint/&lt;scheme&gt;/&lt;model GUID&gt;/paint.json, layerN.png, primer.png) as a zip for dow4painter.com when the
/// player creates a code; Import unpacks a zip from the site into the redeemed scheme's folder and shows it. Only those
/// file names are packed or unpacked, within the site's limits (32 models, 24 layers each, 64 MB unpacked).
/// </summary>
internal static class Share
{
  static readonly Regex Entry = new(@"^[0-9a-f]{32}/(paint\.json|layer[0-9]{1,2}\.png|primer\.png)$", RegexOptions.CultureInvariant);
  const long MaxUnpacked = 64L * 1024 * 1024;

  static string Folder(string scheme) => Path.Combine(Plugin.Folder, "paint", Store.Safe(scheme));

  /// <summary>The scheme's paint as a zip, null when it has none (or a save is still being written).</summary>
  internal static byte[]? Export(string scheme)
  {
    if (string.IsNullOrEmpty(scheme) || Store.Saving > 0)
    {
      return null;
    }
    // The scheme as saved: while an edit changes its paint, the copy kept for Discard Changes (EditGuard).
    var dir = EditGuard.SavedFolder(scheme);
    if (dir == null || !Directory.Exists(dir))
    {
      return null;
    }
    using var ms = new MemoryStream();
    var n = 0;
    using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
    {
      foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
      {
        var rel = Path.GetRelativePath(dir, file).Replace('\\', '/');
        if (!Entry.IsMatch(rel))
        {
          continue;
        }
        var e = zip.CreateEntry(rel, CompressionLevel.Optimal);
        using var s = e.Open();
        using var f = File.OpenRead(file);
        f.CopyTo(s);
        n++;
      }
    }
    return n == 0 ? null : ms.ToArray();
  }

  /// <summary>A zip from the site into a scheme's paint folder; shows it at once. Returns what happened.</summary>
  internal static string Import(string scheme, byte[] data)
  {
    if (string.IsNullOrEmpty(scheme))
    {
      return "no scheme";
    }
    using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
    long total = 0;
    var models = new HashSet<string>();
    foreach (var e in zip.Entries)
    {
      if (!Entry.IsMatch(e.FullName))
      {
        return "refused: unexpected entry " + e.FullName;
      }
      total += e.Length;
      models.Add(e.FullName[..32]);
    }
    if (total > MaxUnpacked || models.Count > 32)
    {
      return "refused: too large";
    }
    var dir = Folder(scheme);
    var temp = dir + ".incoming";
    if (Directory.Exists(temp))
    {
      Directory.Delete(temp, true);
    }
    foreach (var e in zip.Entries)
    {
      var target = Path.Combine(temp, e.FullName.Replace('/', Path.DirectorySeparatorChar));
      Directory.CreateDirectory(Path.GetDirectoryName(target)!);
      e.ExtractToFile(target, true);
    }
    if (Directory.Exists(dir))
    {
      Directory.Delete(dir, true);
    }
    Directory.Move(temp, dir);
    Store.Forget(scheme);
    Brush.RequestBake();
    Plugin.Logger.LogInfo($"Freehand: paint for {models.Count} unit type(s) of {scheme} from the site");
    return $"{models.Count} unit type(s)";
  }
}
