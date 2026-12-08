using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoW4Painter.Updater;

/// <summary>
/// One update check: the latest release of <see cref="Repo"/> on GitHub. When it is newer than the installed plugin,
/// its zip is downloaded, checked against the SHA-256 in the release notes (or GitHub's digest of the file) and its
/// files under BepInEx/plugins/DoW4Painter and BepInEx/patchers/DoW4Painter are written over the installed ones.
/// Nothing else in the zip is touched. A file in use (this updater) is renamed to .old and removed on the next start.
/// </summary>
public static class UpdateCheck
{
  public const string Repo = "Uriel1339/dow4painter-ingame";
  static readonly string[] Allowed = { "BepInEx/plugins/DoW4Painter/", "BepInEx/patchers/DoW4Painter/" };

  /// <param name="installed">The installed version; read from the plugin DLL when null.</param>
  public static void Run(string gameRoot, string stampFile, TimeSpan every, Action<string> info, Action<string> warn, Version? installed = null)
  {
    try
    {
      Cleanup(gameRoot);
      var dll = Path.Combine(gameRoot, "BepInEx", "plugins", "DoW4Painter", "DoW4Painter.InGame.dll");
      if (!File.Exists(dll))
      {
        return;
      }
      if (File.Exists(stampFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stampFile) < every)
      {
        return;
      }
      Directory.CreateDirectory(Path.GetDirectoryName(stampFile)!);
      File.WriteAllText(stampFile, DateTime.UtcNow.ToString("o"));

      var current = Norm(installed ?? AssemblyName.GetAssemblyName(dll).Version ?? new Version(0, 0, 0));
      using var api = Client(TimeSpan.FromSeconds(3), current);
      using var doc = JsonDocument.Parse(api.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest").GetAwaiter().GetResult());
      var release = doc.RootElement;
      var tag = release.GetProperty("tag_name").GetString() ?? "";
      if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed) || Norm(parsed) <= current)
      {
        info($"DoW4 Painter In-Game {current} is up to date");
        return;
      }
      var latest = Norm(parsed);
      var name = $"DoW4Painter-InGame-{latest}.zip";
      string? url = null, digest = null;
      foreach (var a in release.GetProperty("assets").EnumerateArray())
      {
        if (a.GetProperty("name").GetString() == name)
        {
          url = a.GetProperty("browser_download_url").GetString();
          digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        }
      }
      if (url == null || !url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.Ordinal))
      {
        warn($"Update to {latest}: the release has no {name}");
        return;
      }
      var notes = release.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
      var m = Regex.Match(notes, Regex.Escape(name) + @"`?:\s*`?([0-9a-fA-F]{64})");
      var want = m.Success ? m.Groups[1].Value.ToLowerInvariant()
        : digest != null && digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest[7..].ToLowerInvariant() : null;
      if (want == null)
      {
        warn($"Update to {latest}: the release has no SHA-256 for {name}; not installed");
        return;
      }
      using var download = Client(TimeSpan.FromSeconds(60), current);
      var zip = download.GetByteArrayAsync(url).GetAwaiter().GetResult();
      if (Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant() != want)
      {
        warn($"Update to {latest}: the download doesn't match the SHA-256 in the release notes; not installed");
        return;
      }
      var n = Install(gameRoot, zip);
      info($"Updated DoW4 Painter In-Game {current} -> {latest} ({n} files)");
    }
    catch (Exception ex)
    {
      warn("Update check skipped: " + ex.Message);
    }
  }

  static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

  static HttpClient Client(TimeSpan timeout, Version current)
  {
    var c = new HttpClient { Timeout = timeout };
    c.DefaultRequestHeaders.UserAgent.ParseAdd("DoW4Painter-Updater/" + current);
    c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    return c;
  }

  /// <summary>Writes this mod's files from the zip into the game folder; returns how many.</summary>
  static int Install(string gameRoot, byte[] zip)
  {
    // Read and check everything first, so a bad zip changes nothing.
    var root = Path.GetFullPath(gameRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    var files = new List<(string Path, byte[] Data)>();
    using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
    {
      foreach (var e in archive.Entries)
      {
        var rel = e.FullName.Replace('\\', '/');
        if (rel.EndsWith("/", StringComparison.Ordinal) || rel.Contains("..", StringComparison.Ordinal)
          || !Allowed.Any(p => rel.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
          continue;
        }
        var path = Path.GetFullPath(Path.Combine(root, rel));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
          throw new InvalidDataException("a file in the zip points outside the game folder");
        }
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        files.Add((path, ms.ToArray()));
      }
    }
    if (!files.Any(f => f.Path.EndsWith("DoW4Painter.InGame.dll", StringComparison.OrdinalIgnoreCase)))
    {
      throw new InvalidDataException("the zip has no DoW4Painter.InGame.dll");
    }
    foreach (var (path, data) in files)
    {
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      var fresh = path + ".new";
      File.WriteAllBytes(fresh, data);
      if (File.Exists(path))
      {
        // A loaded DLL can't be overwritten but can be renamed.
        var old = path + ".old";
        File.Delete(old);
        File.Move(path, old);
      }
      File.Move(fresh, path);
    }
    return files.Count;
  }

  /// <summary>Removes what an earlier update renamed or left half-written.</summary>
  static void Cleanup(string gameRoot)
  {
    foreach (var dir in Allowed.Select(p => Path.Combine(gameRoot, p)))
    {
      if (!Directory.Exists(dir))
      {
        continue;
      }
      foreach (var f in Directory.GetFiles(dir, "*.old").Concat(Directory.GetFiles(dir, "*.new")))
      {
        try
        {
          File.Delete(f);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
        }
      }
    }
  }
}
