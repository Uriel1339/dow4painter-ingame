using BepInEx.Logging;
using HarmonyLib;
using KingArt.GameSettings.Public.Settings;
using KingArt.UI.SettingsWindow;
using KingArt.UI.ViewModels;
using KingArt.Ui.Public.MVVM;
using KingArt.Ui.Public.PopUpViewModels;
using KingArt.Ui.Public.States;
using UnityEngine;

namespace DoW4.Shared;

/// <summary>
/// The "Mods in multiplayer" rows in the game's own Settings (GAME tab, "Multiplayer and Co-op"), one row per section,
/// for the mods that add sections (MultiplayerMenu.cs has the sections and the crash records; Freehand compiles that
/// file only). The rows are the game's own: a BoolSetting added to the window's group with its own AddSetting, so they
/// look and work like the game's rows wherever the settings open (main menu and match): a tick box like Show In-Game
/// Chat and the others in that group, under them, in section order. Their settings exist for the window only and are not registered with the game's settings service, so the game never saves
/// them; a click goes straight to the mod's own [Multiplayer] setting (BepInEx config), no Apply needed. The first
/// switch-on of any mod asks once, in the game's confirmation pop-up.
/// </summary>
internal static partial class MultiplayerMenu
{
  /// <summary>The rows' setting keys (never saved by the game; the game has no text for "setting_" + key, the rows carry
  /// their own).</summary>
  const string RowPrefix = "dow4mp_";

  static partial void PatchRows(Harmony harmony, ManualLogSource log)
  {
    try
    {
      harmony.PatchAll(typeof(SettingsHook));
    }
    catch (Exception e)
    {
      log.LogWarning("Mods in multiplayer: no settings hook (no rows in Settings; the switches stay as the config says): " + e.Message);
    }
  }

  static partial void RowsDescribe(ref string text)
  {
    text = "rows: " + (Rows.Count == 0 ? "none yet" : string.Join(", ", Rows.Select(r => r.View.WasCollected
      ? Str(r.Section, "id") + " gone" : $"{Str(r.Section, "id")} shows {(r.View.Value ? "On" : "Off")}")))
      + $"; asking {(_asking == null ? "no" : Str(_asking.Section, "id"))}";
  }

  /// <summary>One mod's row in an open settings window.</summary>
  sealed class Row
  {
    internal Dictionary<string, object> Section = null!;
    internal BinaryCheckSettingViewModel View = null!;
    internal BoolSetting Setting = null!;
    /// <summary>The tick the row showed last (a change is a click).</summary>
    internal bool Seen;
    /// <summary>The mod's setting last time (a change from elsewhere, e.g. the config, moves the row).</summary>
    internal bool Got;
  }

  static readonly List<Row> Rows = new();
  static Row? _asking;
  static float _askedAt;

  /// <summary>
  /// The settings window builds a tab's groups in UpdateSettings (SettingCategory has no struct parameters to trip
  /// over): on the GAME tab the rows go at the end of "Multiplayer and Co-op", or into a group of that name when the
  /// window has none.
  /// </summary>
  [HarmonyPatch]
  internal static class SettingsHook
  {
    [HarmonyPostfix, HarmonyPatch(typeof(SettingsWindowViewModel), nameof(SettingsWindowViewModel.UpdateSettings))]
    static void Built(SettingsWindowViewModel __instance, SettingCategory category)
    {
      try
      {
        if (category == SettingCategory.Game && Owner())
        {
          AddRows(__instance);
        }
      }
      catch (Exception e)
      {
        _log?.LogWarning("Mods in multiplayer: rows not added: " + e);
      }
    }
  }

  static void AddRows(SettingsWindowViewModel window)
  {
    var sections = Snapshot();
    Rows.Clear();
    if (sections.Count == 0)
    {
      return;
    }
    var groups = window.SettingsGroupViewModels;
    if (groups == null)
    {
      return;
    }
    SettingsGroupViewModel? group = null;
    var at = groups.Count;
    for (var i = 0; i < groups.Count; i++)
    {
      var g = groups[i];
      if (g == null)
      {
        continue;
      }
      if (g.SubCategory == SettingSubCategory.MultiplayerCoop)
      {
        group = g;
        break;
      }
      if (at == groups.Count && g.SubCategory > SettingSubCategory.MultiplayerCoop)
      {
        at = i;
      }
    }
    if (group == null)
    {
      group = new SettingsGroupViewModel(SettingSubCategory.MultiplayerCoop, window);
      groups.Insert(at, group);
      _log?.LogInfo("Mods in multiplayer: this settings window had no Multiplayer & Co-op group; added one for the rows");
    }
    foreach (var s in sections)
    {
      var key = RowPrefix + Str(s, "id");
      var get = Ask(s, "get");
      // A tick box like the group's own rows (the game's On/Off buttons are for other groups and read badly here).
      // The window lists a group's rows last first (its own three show in reverse), so each new row goes to the front
      // and the order runs down (Painter, Beam Effects, Armoury under the game's rows), whichever of the two decides.
      // No tooltip (Dec 26): the game would look up "tooltip_setting_<key>_title" and show that key as the text.
      var setting = new BoolSetting(key, false, SettingCategory.Game, SettingSubCategory.MultiplayerCoop, -Order(s),
        BoolSettingType.BinaryCheck, false, "", null);
      Hold(setting, get);
      group.AddSetting(setting);
      BinaryCheckSettingViewModel? view = null;
      var list = group.Settings;
      for (var i = list.Count - 1; i >= 0 && view == null; i--)
      {
        var vm = list[i];
        if (vm?.Setting != null && vm.Setting.Pointer == setting.Pointer)
        {
          view = vm.TryCast<BinaryCheckSettingViewModel>();
          if (view != null && i != 0)
          {
            list.Move(i, 0);
          }
        }
      }
      if (view == null)
      {
        _log?.LogWarning($"Mods in multiplayer: the game made no tick box row for {Str(s, "title")}");
        continue;
      }
      var row = new Row { Section = s, View = view, Setting = setting, Got = get };
      if (view.Value != get)
      {
        view.Value = get;
      }
      row.Seen = view.Value;
      Texts(row);
      Rows.Add(row);
    }
    _log?.LogInfo($"Mods in multiplayer: {Rows.Count} row(s) in Settings, Game, Multiplayer & Co-op ({string.Join(", ", Rows.Select(r => Str(r.Section, "title")))})");
  }

  /// <summary>The row's own setting holds the value as saved, so the window's Revert or Discard keeps it.</summary>
  static void Hold(BoolSetting setting, bool value)
  {
    setting.BoolValue = value;
    setting.PersistentValue = setting.Value;
  }

  static string Name(Row row)
  {
    var name = Str(row.Section, "name") is { Length: > 0 } own ? own : Str(row.Section, "title") + " mod in multiplayer";
    return Note(row.Section) != "" ? name + " <color=#F27366>(off this session)</color>" : name;
  }

  static string Content(Row row)
  {
    // The section's own warning (may be empty), or the common one for a mod from before Dec 26.
    var warning = row.Section.ContainsKey("warning") ? Str(row.Section, "warning") : Warning;
    var text = Str(row.Section, "about") + (warning == "" ? "" : "\n\n" + warning);
    return Note(row.Section) is { Length: > 0 } note ? $"<color=#F27366>{note}</color>\n\n{text}" : text;
  }

  /// <summary>The row's name and description (the game's UpdateText puts its missing-text placeholders back on a
  /// language change; this puts ours back within a quarter second).</summary>
  static void Texts(Row row)
  {
    var name = Name(row);
    if (row.View.Name != name)
    {
      row.View.Name = name;
    }
    var content = Content(row);
    if (row.View.Content != content)
    {
      row.View.Content = content;
    }
  }

  /// <summary>Each frame: a row whose tick changed was clicked (mouse, pad or keys alike).</summary>
  static partial void RowsFrame()
  {
    for (var i = 0; i < Rows.Count; i++)
    {
      var row = Rows[i];
      if (row.View.WasCollected)
      {
        continue;
      }
      var value = row.View.Value;
      if (value == row.Seen)
      {
        continue;
      }
      row.Seen = value;
      Clicked(row, value);
    }
  }

  static void Clicked(Row row, bool on)
  {
    var s = row.Section;
    var set = s.TryGetValue("set", out var v) ? v as Action<bool> : null;
    if (_asking == row && !on)
    {
      _asking = null;
    }
    if (set == null || on == Ask(s, "get"))
    {
      Hold(row.Setting, on);
      return;
    }
    if (!on)
    {
      set(false);
      row.Got = false;
      Hold(row.Setting, false);
      _log?.LogInfo($"Mods in multiplayer: {Str(s, "title")} off");
      return;
    }
    if (Accepted() || s.TryGetValue("ask", out var ask) && ask is false)
    {
      set(true);
      row.Got = true;
      Hold(row.Setting, true);
      _log?.LogInfo($"Mods in multiplayer: {Str(s, "title")} on");
      return;
    }
    AskFirst(row);
  }

  /// <summary>The first switch-on: the game's confirmation pop-up; the row shows ticked until it is answered.</summary>
  static void AskFirst(Row row)
  {
    var title = Str(row.Section, "title");
    try
    {
      var payload = new ConfirmationPopUpPayload($"Turn {title} on in multiplayer?",
        Warning + "\n\nConfirm turns it on at your own risk. Asked once: later switches go on with one click.",
        (Il2CppSystem.Action)(Action)(() => Answer(row, true)), "", null,
        // The game's own Confirm and Cancel: its buttons are narrow and run text through its translations
        // ("Yes, at my own risk" came out cut, Dec 22), so the risk is in the text above.
        (Il2CppSystem.Action)(Action)(() => Answer(row, false)), "button_confirm_text", "button_cancel_text", "button_discard_text");
      payload.TitleIsAlreadyLocalized = true;
      payload.ContentIsAlreadyLocalized = true;
      var manager = WindowViewModel.PopUpManager ?? throw new InvalidOperationException("no pop-up manager");
      _asking = row;
      _askedAt = Time.unscaledTime;
      manager.Show<ConfirmationPopUpViewModel>(new IStatePayload(payload.Pointer), false, null);
      _log?.LogInfo($"Mods in multiplayer: {title}: asking before the first switch-on");
    }
    catch (Exception e)
    {
      _asking = null;
      _log?.LogWarning($"Mods in multiplayer: no confirmation pop-up, {title} stays off: {e.Message}");
      Show(row, false);
    }
  }

  static void Answer(Row row, bool yes)
  {
    try
    {
      if (_asking != row)
      {
        return;
      }
      _asking = null;
      var s = row.Section;
      if (!yes)
      {
        _log?.LogInfo($"Mods in multiplayer: {Str(s, "title")} stays off (cancelled)");
        Show(row, false);
        return;
      }
      try
      {
        File.WriteAllText(AcceptedPath, $"Mods in multiplayer: warning accepted {DateTime.Now:s} (first switched on: {Str(s, "title")})\n");
      }
      catch (Exception e)
      {
        _log?.LogWarning("Mods in multiplayer: " + e.Message);
      }
      if (s.TryGetValue("set", out var v) && v is Action<bool> set)
      {
        set(true);
        row.Got = true;
        _log?.LogInfo($"Mods in multiplayer: {Str(s, "title")} on (warning accepted)");
      }
      Show(row, Ask(s, "get"));
    }
    catch (Exception e)
    {
      _log?.LogWarning("Mods in multiplayer: " + e.Message);
    }
  }

  /// <summary>Puts the row's tick where the setting is (not a click).</summary>
  static void Show(Row row, bool on)
  {
    if (row.View.WasCollected)
    {
      return;
    }
    if (row.View.Value != on)
    {
      row.View.Value = on;
    }
    row.Seen = on;
    Hold(row.Setting, on);
  }

  /// <summary>Four times a second: the texts, a setting changed elsewhere, a pop-up closed without an answer.</summary>
  static partial void RowsRefresh()
  {
    if (_asking != null && Time.unscaledTime - _askedAt > 1.5f)
    {
      var manager = WindowViewModel.PopUpManager;
      if (manager == null || manager.WasCollected || !manager.HasOpenPopUp())
      {
        var row = _asking;
        _asking = null;
        _log?.LogInfo($"Mods in multiplayer: {Str(row.Section, "title")} stays off (the pop-up closed)");
        Show(row, false);
      }
    }
    foreach (var row in Rows)
    {
      if (row.View.WasCollected)
      {
        continue;
      }
      var get = Ask(row.Section, "get");
      if (get != row.Got && _asking != row)
      {
        row.Got = get;
        Show(row, get);
      }
      Texts(row);
    }
  }
}
