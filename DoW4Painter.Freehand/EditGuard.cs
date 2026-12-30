using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>
/// Freehand paint follows the game's scheme edit (Andreas, Dec 16: painting before "Edit scheme" can ruin a finished
/// paint job, and Discard Changes didn't take Freehand paint back). Paint changes only while the Painter's edit mode is
/// open (MayPaint). Before an edit's first change to a scheme's paint, the scheme's paint folder (paint/&lt;scheme&gt;: the
/// unit's models, Rem-Forge's helmet, Armoury pieces) is copied to edit-backup/&lt;scheme&gt;; nothing could change it
/// since the edit opened, so the copy is the paint as it was then. The game's Save (SaveScheme, SaveSchemeAsync) drops
/// the copy: the paint as it is then belongs to the scheme. The edit ending without a Save (Discard Changes, the Painter
/// closed and its changes dropped) puts the copy back, with the paint in memory and its undo steps. A copy found at start-up
/// is from a game that crashed or closed mid-edit: it goes back too, so unsaved paint never stays with the scheme.
/// A save that makes a new scheme (a copy of one of the game's schemes, an advanced scheme made from a basic one) moves
/// the paint to the new one, and the old one gets its copy back: until Dec 30 the paint stayed with the old scheme.
/// </summary>
internal static class EditGuard
{
  internal const string NotEditing = "open Edit scheme to paint";

  const string Marker = "edit.txt";
  static string Root => Path.Combine(Plugin.Folder, "edit-backup");
  static string Live(string scheme) => Path.Combine(Plugin.Folder, "paint", Store.Safe(scheme));
  static string Backup(string scheme) => Path.Combine(Root, Store.Safe(scheme));

  // Schemes whose paint changed in this edit since it opened or was last saved (a copy is kept).
  static readonly HashSet<string> Kept = new();
  // Schemes to put back: the edit ended without a Save.
  static readonly HashSet<string> Pending = new();
  static bool _was;
  static float _endedAt = -1f;
  // Your schemes when the edit opened; the scheme just saved, and until when a new scheme can turn up for it.
  static HashSet<string> _known = new();
  static string _savedFrom = "";
  static float _savedUntil;
  // Copies of saved schemes (true: it had paint), kept until it's clear the save made no new scheme.
  static readonly Dictionary<string, bool> Held = new();
  const float CopyWait = 5f;

  // A Save may reach the game a moment after it leaves edit mode: an edit that ended waits this long for one.
  const float SaveGrace = 1f;

  internal static int Restored { get; private set; }

  /// <summary>Freehand may change paint now: true in the scheme edit, once the scheme's paint as the edit found it is
  /// kept. Else false and why (outside the edit: "open Edit scheme to paint").</summary>
  internal static bool MayPaint(out string why)
  {
    if (!Game.Editing)
    {
      why = NotEditing;
      return false;
    }
    if (Pending.Count > 0)
    {
      why = "putting the discarded Freehand paint back, a moment";
      return false;
    }
    var scheme = Game.SchemeId;
    if (scheme == "" || !Usable(scheme))
    {
      why = "no scheme on show";
      return false;
    }
    if (!Kept.Contains(scheme) && !Keep(scheme))
    {
      why = "couldn't keep a copy of the scheme's Freehand paint for Discard Changes (see the log), so it stays as it is";
      return false;
    }
    why = "";
    return true;
  }

  /// <summary>Every frame, after the brush: an edit that ended without a Save puts its paint back, once the saves under
  /// way are written.</summary>
  internal static void Tick()
  {
    var editing = Game.Editing;
    if (_savedFrom != "" && Store.Saving == 0)
    {
      if (Game.YourSchemes().FirstOrDefault(id => id.StartsWith(_savedFrom + "_", StringComparison.OrdinalIgnoreCase) && !_known.Contains(id)) is { } copy)
      {
        Carry(_savedFrom, copy);
        LetGo();
      }
      else if (Time.unscaledTime > _savedUntil || (editing && !_was))
      {
        LetGo();
      }
    }
    if (editing && !_was)
    {
      _known = Game.YourSchemes();
    }
    if (_was && !editing && Kept.Count > 0)
    {
      Pending.UnionWith(Kept);
      Kept.Clear();
      _endedAt = Time.unscaledTime;
    }
    _was = editing;
    if (Pending.Count == 0 || Time.unscaledTime < _endedAt + SaveGrace || Store.Saving > 0 || Brush.Stroking)
    {
      return;
    }
    foreach (var scheme in Pending.ToList())
    {
      PutBack(scheme);
    }
    Pending.Clear();
  }

  /// <summary>The game saves the scheme: the Freehand paint as it is now is the scheme's. Its copies go; changes after
  /// this (still editing) take a new one.</summary>
  internal static void Saved()
  {
    if (Game.Editing && Game.SchemeId is { Length: > 0 } from)
    {
      _savedFrom = from;
      _savedUntil = Time.unscaledTime + CopyWait;
    }
    if (Kept.Count == 0 && Pending.Count == 0)
    {
      return;
    }
    // With AutoSave off the paint is in memory only: on disk now, as the scheme is.
    Store.SaveAll();
    foreach (var scheme in Kept.Concat(Pending).ToList())
    {
      try
      {
        // Without its marker a copy is never put back at a start: from here on the paint is saved.
        var marker = Path.Combine(Backup(scheme), Marker);
        Held[scheme] = File.ReadAllLines(marker) is { Length: > 1 } lines && lines[1] == "paint";
        File.Delete(marker);
      }
      catch (Exception e)
      {
        Held.Remove(scheme);
        Plugin.Logger.LogWarning($"Freehand: {scheme}'s edit copy not kept for a new scheme: {e.Message}");
      }
      Plugin.Logger.LogInfo($"Freehand: {scheme} saved: its Freehand paint is kept as it is now");
    }
    Kept.Clear();
    Pending.Clear();
  }

  /// <summary>The save made a new scheme: the paint goes to it, and the scheme it came from is as the edit found it.</summary>
  static void Carry(string from, string to)
  {
    try
    {
      var live = Live(from);
      if (!Usable(from) || !Usable(to) || Directory.Exists(Live(to)))
      {
        return;
      }
      var files = 0;
      if (Directory.Exists(live))
      {
        var incoming = Live(to) + ".tmp";
        if (Directory.Exists(incoming))
        {
          Directory.Delete(incoming, true);
        }
        files = Copy(live, incoming);
        Directory.Move(incoming, Live(to));
      }
      if (Held.Remove(from, out var had))
      {
        File.WriteAllText(Path.Combine(Backup(from), Marker), $"{from}\n{(had ? "paint" : "none")}\n");
        PutBack(from);
      }
      Store.Forget(to);
      Brush.RequestBake();
      if (files > 0)
      {
        Plugin.Logger.LogInfo($"Freehand: {from} was saved as the new scheme {to}: its Freehand paint ({files} file(s)) is there now");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Freehand: the paint of {from} didn't move to the new scheme {to}: {e.Message}");
    }
  }

  /// <summary>The save is over: its copies aren't needed any more.</summary>
  static void LetGo()
  {
    _savedFrom = "";
    foreach (var scheme in Held.Keys)
    {
      try
      {
        Drop(Backup(scheme));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Freehand: {scheme}'s edit copy not deleted ({e.Message}); it isn't used");
      }
    }
    Held.Clear();
  }

  /// <summary>The paint folder of a scheme as last saved, for scheme codes: its copy while an edit changes it, else the
  /// folder itself; null when it had no paint then.</summary>
  internal static string? SavedFolder(string scheme)
  {
    var backup = Backup(scheme);
    if ((Kept.Contains(scheme) || Pending.Contains(scheme)) && File.Exists(Path.Combine(backup, Marker)))
    {
      var copy = Path.Combine(backup, "paint");
      return Directory.Exists(copy) ? copy : null;
    }
    return Live(scheme);
  }

  /// <summary>At start-up: copies left by a game that crashed or closed mid-edit go back (that edit was never saved).</summary>
  internal static void Recover()
  {
    try
    {
      if (!Directory.Exists(Root))
      {
        return;
      }
      foreach (var dir in Directory.GetDirectories(Root))
      {
        try
        {
          if (!File.Exists(Path.Combine(dir, Marker)))
          {
            // A copy not finished (the paint wasn't changed yet) or one being dropped: nothing to put back.
            Directory.Delete(dir, true);
            continue;
          }
          var scheme = Restore(dir);
          Plugin.Logger.LogWarning($"Freehand: the game closed during an edit of scheme {scheme} that wasn't saved: its Freehand paint is back as it was before that edit");
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning($"Freehand: edit copy {Path.GetFileName(dir)} not put back: {e.Message}");
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: edit copies not checked: " + e.Message);
    }
  }

  internal static string Describe() =>
    $"editing {Game.Editing}, scheme {Game.SchemeId}, kept [{string.Join(",", Kept)}], to put back [{string.Join(",", Pending)}], " +
    $"put back this session {Restored}, copies on disk [{(Directory.Exists(Root) ? string.Join(",", Directory.GetDirectories(Root).Select(Path.GetFileName)) : "")}]";

  // --- Files ---

  // A scheme id names folders: never one that leads out of paint/.
  static bool Usable(string scheme)
  {
    var safe = Store.Safe(scheme);
    return safe != "." && safe != ".." && !safe.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
  }

  /// <summary>Copies the scheme's paint folder before the edit's first change (finished copies carry the marker).</summary>
  static bool Keep(string scheme)
  {
    // Saves from before (the last edit's, written in the background) land first: the copy is the paint as it was.
    var until = Environment.TickCount64 + 3000;
    while (Store.Saving > 0 && Environment.TickCount64 < until)
    {
      Thread.Sleep(5);
    }
    var to = Backup(scheme);
    var temp = to + ".tmp";
    Held.Remove(scheme);
    try
    {
      Drop(temp);
      if (Directory.Exists(to))
      {
        Plugin.Logger.LogWarning($"Freehand: an old edit copy of {scheme} was still there; replaced");
        Drop(to);
      }
      Directory.CreateDirectory(temp);
      var from = Live(scheme);
      var had = Directory.Exists(from);
      var files = had ? Copy(from, Path.Combine(temp, "paint")) : 0;
      File.WriteAllText(Path.Combine(temp, Marker), $"{scheme}\n{(had ? "paint" : "none")}\n");
      Directory.Move(temp, to);
      Kept.Add(scheme);
      Plugin.Logger.LogInfo($"Freehand: editing {scheme}: its Freehand paint as the edit found it is kept ({(had ? files + " file(s)" : "none yet")}) until Save or Discard Changes");
      return true;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Freehand: no copy of {scheme}'s paint for Discard Changes: {e.Message}");
      try
      {
        Drop(temp);
      }
      catch (Exception)
      {
        // Left for the next start-up (an unfinished copy is deleted then).
      }
      return false;
    }
  }

  /// <summary>The edit ended without a Save: memory, undo steps and the folder back to the copy; then a re-bake.</summary>
  static void PutBack(string scheme)
  {
    var dir = Backup(scheme);
    try
    {
      Store.Forget(scheme);
      Store.DropHistory(scheme);
      if (File.Exists(Path.Combine(dir, Marker)))
      {
        Restore(dir);
        Restored++;
        Plugin.Logger.LogInfo($"Freehand: edit of {scheme} ended without a save: its Freehand paint is back as the edit found it");
      }
    }
    catch (Exception e)
    {
      // The copy stays: the next start-up puts it back.
      Plugin.Logger.LogWarning($"Freehand: {scheme}'s paint not put back yet ({e.Message}); it will be at the next start");
    }
    Brush.RequestBake();
  }

  /// <summary>A finished copy into the paint folder (a crash in between: the copy stays, the next start does it again);
  /// returns the scheme.</summary>
  static string Restore(string dir)
  {
    var lines = File.ReadAllLines(Path.Combine(dir, Marker));
    var scheme = lines.Length > 0 ? lines[0] : "";
    if (scheme == "" || !Usable(scheme))
    {
      Drop(dir);
      return "(unknown)";
    }
    var had = lines.Length > 1 && lines[1] == "paint";
    var live = Live(scheme);
    var incoming = live + ".restore";
    Drop(incoming);
    if (had)
    {
      Copy(Path.Combine(dir, "paint"), incoming);
    }
    Drop(live);
    if (had)
    {
      Directory.Move(incoming, live);
    }
    Drop(dir);
    return scheme;
  }

  /// <summary>Deletes a copy (marker first, so a crash halfway never leaves a partial copy that looks finished).</summary>
  static void Drop(string dir)
  {
    if (!Directory.Exists(dir))
    {
      return;
    }
    var marker = Path.Combine(dir, Marker);
    if (File.Exists(marker))
    {
      File.Delete(marker);
    }
    Directory.Delete(dir, true);
  }

  static int Copy(string from, string to)
  {
    Directory.CreateDirectory(to);
    var n = 0;
    foreach (var f in Directory.GetFiles(from))
    {
      if (f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }
      File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
      n++;
    }
    foreach (var d in Directory.GetDirectories(from))
    {
      n += Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }
    return n;
  }
}
