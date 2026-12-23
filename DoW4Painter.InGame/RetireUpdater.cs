using System.Text.RegularExpressions;

namespace DoW4Painter.InGame;

/// <summary>
/// 0.15.2: no auto-update any more. Nexus Mods allows no files that connect to the internet unless the mod needs them to
/// work, and an auto-updater doesn't count. Installs of 0.4.0 to 0.15.1 carry the old updater (a BepInEx preloader
/// patcher, BepInEx/patchers/DoW4Painter), which may have brought this version from GitHub one last time. This
/// makes sure it never asks again: its config gets AutoUpdate = false, its DLL and folder are deleted (BepInEx has the
/// DLL loaded by now, so it may only be renamed: it goes as .old and is deleted at the next start), and its check stamp
/// and the .old/.new files of its last update go too. Nothing else is touched; with nothing left to do it writes nothing.
/// The .old/.new files are those its last update left directly in plugins/DoW4Painter (InGame, Freehand, the bundled
/// Scheme Picker and the WebView2 files).
/// Plain .NET (no game or BepInEx types), so the retire test can build it next to the old updater.
/// </summary>
internal static class RetireUpdater
{
  const string PatcherDir = "patchers/DoW4Painter";
  const string PatcherDll = "DoW4Painter.Updater.dll";
  const string Config = "config/com.dow4painter.updater.cfg";
  static readonly string[] Stamps = { "cache/dow4painter-update-check.txt" };
  const string PluginDir = "plugins/DoW4Painter";

  /// <summary>Retires the old updater under <paramref name="bepInEx"/> (the BepInEx folder); returns what it did (empty:
  /// nothing to do). Never throws.</summary>
  internal static List<string> Run(string bepInEx)
  {
    var done = new List<string>();
    Try(done, () => Retire(bepInEx, done));
    return done;
  }

  static void Retire(string bepInEx, List<string> done)
  {
    var cfg = Path.Combine(bepInEx, Config);
    var dir = Path.Combine(bepInEx, PatcherDir);
    // Off first, so a DLL that can't go stays quiet.
    Try(done, () => TurnOff(cfg, done));
    if (Directory.Exists(dir))
    {
      foreach (var name in new[] { PatcherDll, PatcherDll + ".old", PatcherDll + ".new" })
      {
        var file = Path.Combine(dir, name);
        if (!File.Exists(file))
        {
          continue;
        }
        if (Delete(file))
        {
          done.Add($"deleted {PatcherDir}/{name}");
        }
        else if (name == PatcherDll)
        {
          // Loaded this start: a loaded DLL can be renamed, and BepInEx loads only *.dll.
          Try(done, () =>
          {
            Delete(file + ".old");
            File.Move(file, file + ".old");
            done.Add($"renamed {PatcherDir}/{name} to .old (deleted at the next start)");
          });
        }
      }
      Try(done, () =>
      {
        if (!Directory.EnumerateFileSystemEntries(dir).Any())
        {
          Directory.Delete(dir);
          done.Add($"deleted {PatcherDir}/");
        }
      });
    }
    // A config that wasn't there (the DLL never ran) but a DLL that is still there: write one that says off.
    if (!File.Exists(cfg) && (File.Exists(Path.Combine(dir, PatcherDll)) || File.Exists(Path.Combine(dir, PatcherDll + ".old"))))
    {
      Try(done, () =>
      {
        Directory.CreateDirectory(Path.GetDirectoryName(cfg)!);
        File.WriteAllText(cfg, "[Updates]\r\n\r\nAutoUpdate = false\r\n");
        done.Add($"wrote {Config} with AutoUpdate = false");
      });
    }
    foreach (var rel in Stamps)
    {
      var stamp = Path.Combine(bepInEx, rel);
      if (File.Exists(stamp) && Delete(stamp))
      {
        done.Add($"deleted {rel}");
      }
    }
    // What its last update renamed or left half-written (it removed these itself at the next start).
    var plugins = Path.Combine(bepInEx, PluginDir);
    if (Directory.Exists(plugins))
    {
      foreach (var f in Directory.GetFiles(plugins, "*.old").Concat(Directory.GetFiles(plugins, "*.new")))
      {
        if (Delete(f))
        {
          done.Add($"deleted {PluginDir}/{Path.GetFileName(f)}");
        }
      }
    }
  }

  /// <summary>AutoUpdate = false in the updater's config (BepInEx's format: "AutoUpdate = true" under [Updates]).</summary>
  static void TurnOff(string cfg, List<string> done)
  {
    if (!File.Exists(cfg))
    {
      return;
    }
    var text = File.ReadAllText(cfg);
    var off = Regex.Replace(text, @"(?im)^([ \t]*AutoUpdate[ \t]*=[ \t]*)[^\r\n]*", "${1}false");
    if (off != text)
    {
      File.WriteAllText(cfg, off);
      done.Add($"AutoUpdate = false in {Config}");
    }
  }

  static bool Delete(string file)
  {
    try
    {
      File.Delete(file);
      return !File.Exists(file);
    }
    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
    {
      return false;
    }
  }

  static void Try(List<string> done, Action a)
  {
    try
    {
      a();
    }
    catch (Exception e)
    {
      done.Add("couldn't finish: " + e.Message);
    }
  }
}
