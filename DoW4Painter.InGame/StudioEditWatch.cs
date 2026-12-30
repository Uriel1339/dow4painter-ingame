using System.Reflection;
using System.Text.Json;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Discard Changes takes back everything the mods keep outside the game's own scheme (Andreas, Dec 16: "should
  /// discard ANY pending changes that have not been saved yet. so yes also decals, armoury pieces, etc."). The game's
  /// Discard drops its working copy of the scheme, so what lives in that copy (decal places, decal colours and types,
  /// paint, parts) goes with it. What the mods keep beside it doesn't, so it's kept here when Edit scheme opens and put
  /// back when the edit ends without a Save:
  /// - mod-extras.json (SchemeExtras: what other mods keep per scheme, written at once by Set);
  /// - the Painter's In/Out of decal places, the own / army colour marks of decal types, the places fitted to a
  ///   selection, and the decal record (decals.json is written at a Save, so normally unchanged);
  /// - the Armoury's pieces (added, removed, moved, recoloured), through its DoW4.Armoury.PieceParts.EditSnapshot and
  ///   EditRestore (ApiVersion 2; looked up by name, so without the Armoury this part does nothing).
  /// Freehand paint has its own guard (DoW4Painter.Freehand.EditGuard). unit-palette.json and palette.json are libraries
  /// filled by explicit "+" clicks, not scheme data, so they stay. Other mods hear "open", "save" and "discard" through
  /// SchemeExtras.OnEdit. A first save that makes a new scheme (Create Advanced User Scheme) moves what the edit changed
  /// to the new one (Carry). While an edit is open, what can't be rebuilt after a crash (extras, the Armoury's snapshot) is
  /// also in edit-backup.json: a game that closed mid-edit puts it back at the next start.
  /// </summary>
  [HarmonyPatch]
  internal static class EditWatch
  {
    // A Save may reach the game a moment after it leaves edit mode: an ended edit waits this long for one.
    const float SaveGrace = 1f;

    static string BackupPath => Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "edit-backup.json");

    sealed class Backup
    {
      public string Scheme { get; set; } = "";
      public Dictionary<string, string>? Extras { get; set; }
      public string Armoury { get; set; } = "";
    }

    static string? _scheme;
    static Dictionary<string, string>? _extras;
    static Dictionary<string, float> _sinks = new();
    static (List<string> Own, List<string> Army) _marks = (new(), new());
    static Dictionary<string, int> _fitted = new();
    static string? _record;
    static string _armoury = "";
    static float _savedAt = -1f, _endedAt = -1f;
    // Your schemes when the edit opened: one that isn't in here came with the save.
    static HashSet<string> _known = new();
    static bool _recovered, _onDisk;

    internal static string Last { get; private set; } = "no edit yet";

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveScheme))]
    static void Saving() => Saved();

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveSchemeAsync))]
    static void SavingAsync() => Saved();

    static void Saved()
    {
      if (_scheme != null)
      {
        _savedAt = Time.unscaledTime;
      }
    }

    /// <summary>Twice a second, on every screen once the game shows its menus (ui: the game's screen name).</summary>
    internal static void Tick(string ui)
    {
      if (!_recovered && ui != "")
      {
        _recovered = true;
        Recover();
      }
      var p = Painter;
      var id = p is { InEditMode: true } ? p._workingScheme?.Identifier : null;
      var now = Time.unscaledTime;
      if (_scheme == null)
      {
        if (!string.IsNullOrEmpty(id))
        {
          Open(id);
        }
        return;
      }
      if (id == _scheme)
      {
        _endedAt = -1f;
        if (_savedAt >= 0f && now >= _savedAt + SaveGrace)
        {
          // Saved and still editing: the saved state is the one to come back to.
          Close(true);
          Open(id);
        }
        return;
      }
      if (_endedAt < 0f)
      {
        _endedAt = now;
      }
      if (now < _endedAt + SaveGrace)
      {
        return;
      }
      Close(_savedAt >= 0f);
      if (!string.IsNullOrEmpty(id))
      {
        Open(id);
      }
    }

    static void Open(string scheme)
    {
      _scheme = scheme;
      _savedAt = -1f;
      _endedAt = -1f;
      _onDisk = DecalStore.SchemeFileExists(scheme);
      _known = YourSchemes().ToHashSet();
      _extras = SchemeExtras.TextsOf(scheme);
      _sinks = Decals.SinksOf(scheme);
      _marks = DecalStore.MarksOf(scheme);
      _fitted = Decals.FittedCopy();
      _record = DecalStore.RecordOf(scheme);
      _armoury = Armoury.Snapshot(scheme);
      WriteBackup();
      Last = $"editing {scheme}: kept {_extras?.Count ?? 0} mod text(s), {_sinks.Count} In/Out, {_marks.Own.Count + _marks.Army.Count} colour mark(s), " +
        $"record {(_record == null ? "none" : "yes")}, Armoury {(_armoury == "" ? "nothing" : _armoury.Length + " chars")}";
      Plugin.Logger.LogInfo("Edit: " + Last);
      SchemeExtras.FireEdit("open", scheme);
    }

    static void Close(bool saved)
    {
      var scheme = _scheme!;
      var copy = saved ? CopyOf(scheme) : null;
      _scheme = null;
      if (saved)
      {
        if (copy != null)
        {
          Carry(scheme, copy);
        }
        Last = $"edit of {scheme} saved{(copy == null ? "" : " as " + copy)}";
        Plugin.Logger.LogInfo("Edit: " + Last);
        SchemeExtras.FireEdit("save", copy ?? scheme);
        BaseArmy.Saved(copy ?? scheme);
        // A new scheme has no code on the site yet, and the one it came from didn't change.
        if (copy == null)
        {
          try
          {
            SiteUpdate.AfterSave(scheme);
          }
          catch (Exception e)
          {
            Plugin.Logger.LogInfo("Site update on save: " + e.Message);
          }
        }
      }
      // Only a scheme that was saved can be deleted: an unsaved copy of a stock scheme has the stock scheme's id and no
      // file, and its Discard left the Armoury's pieces on the stock scheme until Dec 26.
      else if (_onDisk && DecalStore.SchemeGone(scheme))
      {
        // Deleted from edit mode (the Painter's Delete is there): the edit ends unsaved, and putting back what it kept
        // brought the deleted scheme's data back (Dec 23 test: its decal record, written again right after the delete
        // had removed it, and the Armoury's pieces; only the next start's clean-up dropped the record). Nothing goes back.
        BaseArmy.Dropped();
        Decals.PutFittedBack(_fitted);
        DecalStore.DropDeleted(scheme);
        Last = $"edit of {scheme} ended with its delete; nothing put back";
        Plugin.Logger.LogInfo("Edit: " + Last);
        SchemeExtras.FireEdit("discard", scheme);
      }
      else
      {
        BaseArmy.Dropped();
        var back = new List<string>();
        var mods = SchemeExtras.PutBack(scheme, _extras);
        if (mods.Count > 0)
        {
          back.Add("mod data of " + string.Join(", ", mods));
        }
        var sinks = Decals.SinksOf(scheme);
        if (!SameSinks(sinks, _sinks))
        {
          Decals.PutSinksBack(scheme, _sinks);
          back.Add("decal In/Out");
        }
        var marks = DecalStore.MarksOf(scheme);
        if (!marks.Own.ToHashSet().SetEquals(_marks.Own) || !marks.Army.ToHashSet().SetEquals(_marks.Army))
        {
          DecalStore.PutMarksBack(scheme, _marks);
          back.Add("decal colour marks");
        }
        Decals.PutFittedBack(_fitted);
        if (DecalStore.PutRecordBack(scheme, _record))
        {
          back.Add("decal record");
        }
        if (_armoury != "" || Armoury.Has)
        {
          var r = Armoury.Restore(scheme, _armoury);
          if (r != null)
          {
            back.Add(r);
          }
        }
        Painter?.SetPreviewDirty();
        Last = $"edit of {scheme} discarded; put back: {(back.Count == 0 ? "nothing had changed" : string.Join("; ", back))}";
        Plugin.Logger.LogInfo("Edit: " + Last);
        SchemeExtras.FireEdit("discard", scheme);
      }
      _extras = null;
      _record = null;
      _armoury = "";
      _sinks = new();
      _fitted = new();
      DropBackup();
    }

    static IEnumerable<string> YourSchemes()
    {
      var list = Painter?.ArmyPainterSchemeService?._customSchemes;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        if (list[i]?.Identifier is { Length: > 0 } id)
        {
          yield return id;
        }
      }
    }

    /// <summary>The new scheme the save of this edit made, or null. The game saves a copy of one of its schemes, and an
    /// advanced scheme made from a basic one, as "&lt;old id in lower case&gt;_&lt;new&gt;" (Dec 30 release test).</summary>
    internal static string? CopyOf(string? scheme) =>
      string.IsNullOrEmpty(scheme) || scheme != _scheme ? null
        : YourSchemes().FirstOrDefault(id => id.StartsWith(scheme + "_", StringComparison.OrdinalIgnoreCase) && !_known.Contains(id));

    /// <summary>During the edit the mods filed everything under the old id. It goes to the new scheme, and the old one is
    /// as the edit found it. Until Dec 30 it stayed with the old scheme: see-through parts, building colours and In/Out
    /// were gone from the advanced scheme and sat on the basic one instead. The Armoury moves its pieces itself (0.5.7).</summary>
    static void Carry(string from, string to)
    {
      const string armoury = "com.dow4painter.armoury";
      var now = SchemeExtras.TextsOf(from) ?? new();
      var moved = 0;
      foreach (var (mod, text) in now)
      {
        if ((mod != armoury || !Armoury.Has) && SchemeExtras.Get(mod, to) == null && SchemeExtras.Set(mod, to, text))
        {
          moved++;
        }
      }
      var kept = _extras == null ? new Dictionary<string, string>() : new Dictionary<string, string>(_extras);
      if (Armoury.Has)
      {
        kept.Remove(armoury);
        if (now.TryGetValue(armoury, out var pieces))
        {
          kept[armoury] = pieces;
        }
      }
      SchemeExtras.PutBack(from, kept);
      string Key(string key) => to + key[from.Length..];
      var sinks = Decals.SinksOf(from);
      Decals.PutSinksBack(to, sinks.ToDictionary(kv => Key(kv.Key), kv => kv.Value));
      Decals.PutSinksBack(from, _sinks);
      var marks = DecalStore.MarksOf(from);
      DecalStore.PutMarksBack(to, (marks.Own.Select(Key).ToList(), marks.Army.Select(Key).ToList()));
      DecalStore.PutMarksBack(from, _marks);
      DecalStore.PutRecordBack(from, _record);
      Painter?.SetPreviewDirty();
      Plugin.Logger.LogInfo($"Edit: {from} was saved as the new scheme {to}: {moved} mod text(s), {sinks.Count} In/Out, {marks.Own.Count + marks.Army.Count} colour mark(s) moved to it");
    }

    /// <summary>What the mods keep beside a scheme, as one undo step holds it (History).</summary>
    internal sealed record Side(Dictionary<string, string>? Extras, Dictionary<string, float> Sinks, (List<string> Own, List<string> Army) Marks, Dictionary<string, int> Fitted, string Armoury);

    internal static Side TakeSide(string scheme) =>
      new(SchemeExtras.TextsOf(scheme), Decals.SinksOf(scheme), DecalStore.MarksOf(scheme), Decals.FittedCopy(), Armoury.Snapshot(scheme));

    /// <summary>A step's side data back (only what differs, as after a Discard).</summary>
    internal static void PutSide(string scheme, Side to)
    {
      SchemeExtras.PutBack(scheme, to.Extras);
      if (!SameSinks(Decals.SinksOf(scheme), to.Sinks))
      {
        Decals.PutSinksBack(scheme, to.Sinks);
      }
      var marks = DecalStore.MarksOf(scheme);
      if (!marks.Own.ToHashSet().SetEquals(to.Marks.Own) || !marks.Army.ToHashSet().SetEquals(to.Marks.Army))
      {
        DecalStore.PutMarksBack(scheme, to.Marks);
      }
      Decals.PutFittedBack(to.Fitted);
      if ((to.Armoury != "" || Armoury.Has) && Armoury.Snapshot(scheme) != to.Armoury)
      {
        Armoury.Restore(scheme, to.Armoury);
      }
    }

    static bool SameSinks(Dictionary<string, float> a, Dictionary<string, float> b) =>
      a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) < 1e-6f);

    // --- edit-backup.json (a game that closes mid-edit) ---

    static void WriteBackup()
    {
      try
      {
        var path = BackupPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Backup { Scheme = _scheme!, Extras = _extras, Armoury = _armoury }));
        File.Move(tmp, path, true);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Edit: edit-backup.json not written: " + e.Message);
      }
    }

    static void DropBackup()
    {
      try
      {
        File.Delete(BackupPath);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Edit: edit-backup.json not deleted: " + e.Message);
      }
    }

    /// <summary>Once, when the menus show: an edit-backup.json left by a game that closed mid-edit (never saved) goes
    /// back, as a Discard would have done.</summary>
    static void Recover()
    {
      try
      {
        if (!File.Exists(BackupPath))
        {
          return;
        }
        var b = JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupPath));
        if (b != null && b.Scheme != "")
        {
          var mods = SchemeExtras.PutBack(b.Scheme, b.Extras);
          var r = b.Armoury != "" || Armoury.Has ? Armoury.Restore(b.Scheme, b.Armoury) : null;
          Last = $"the game closed during an unsaved edit of {b.Scheme}: put back {(mods.Count == 0 && r == null ? "nothing (nothing had changed)" : string.Join("; ", mods.Select(m => "mod data of " + m).Append(r).Where(x => x != null)))}";
          Plugin.Logger.LogWarning("Edit: " + Last);
          SchemeExtras.FireEdit("discard", b.Scheme);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Edit: edit-backup.json not put back: " + e.Message);
      }
      DropBackup();
    }

    /// <summary>The Armoury's edit snapshot (DoW4.Armoury.PieceParts, ApiVersion 2): by name, so it's optional.</summary>
    static class Armoury
    {
      static MethodInfo? _snapshot, _restore;
      static float _lookAgain = -1f;

      internal static bool Has => Look();

      static bool Look()
      {
        if (_snapshot != null && _restore != null)
        {
          return true;
        }
        if (Time.unscaledTime < _lookAgain)
        {
          return false;
        }
        _lookAgain = Time.unscaledTime + 30f;
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a =>
        {
          try
          {
            return a.GetType("DoW4.Armoury.PieceParts", false);
          }
          catch (Exception)
          {
            return null;
          }
        }).FirstOrDefault(t => t != null);
        const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
        _snapshot = type?.GetMethod("EditSnapshot", pub, null, new[] { typeof(string) }, null);
        _restore = type?.GetMethod("EditRestore", pub, null, new[] { typeof(string), typeof(string) }, null);
        return _snapshot != null && _restore != null;
      }

      internal static string Snapshot(string scheme)
      {
        if (!Look())
        {
          return "";
        }
        try
        {
          return _snapshot!.Invoke(null, new object[] { scheme }) as string ?? "";
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning("Edit: the Armoury's EditSnapshot failed: " + (e.InnerException ?? e).Message);
          return "";
        }
      }

      /// <summary>What was put back (null: nothing, or no Armoury).</summary>
      internal static string? Restore(string scheme, string snapshot)
      {
        if (!Look())
        {
          return null;
        }
        try
        {
          return _restore!.Invoke(null, new object[] { scheme, snapshot }) is true ? "Armoury pieces" : null;
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning("Edit: the Armoury's EditRestore failed: " + (e.InnerException ?? e).Message);
          return null;
        }
      }
    }
  }
}
