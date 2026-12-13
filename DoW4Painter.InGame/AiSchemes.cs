using System.Text.Json;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.Party;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Config.OperatorConfigs;
using KingArt.Ui.Public.MVVM;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// Your schemes on skirmish AI armies (Andreas and Azera, Dec 8). In the Painter's scheme list, each of your schemes
/// gets an "AI" box in its top-right corner: grey when off, gold when on. In the skirmish lobby, the colour list of an AI
/// player offers the switched-on schemes of that AI's faction by name ("Blood A…"). When the battle is set up, that AI
/// slot gets the scheme (BattleSetup slot SetSchemeIdentifier). Skirmish AI only; schemes live on your PC, so only your
/// screen shows them. Unknown yet: lobbies with other players (host vs. guests, players without the mod).
/// </summary>
[HarmonyPatch]
internal static class AiSchemes
{
  sealed class Entry
  {
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Faction { get; set; } = "";
  }

  static readonly string FilePath = Path.Combine(Paths.ConfigPath, "DoW4Painter", "ai-schemes.json");
  static List<Entry>? _list;

  static List<Entry> List
  {
    get
    {
      if (_list != null)
      {
        return _list;
      }
      try
      {
        _list = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) : null;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("AI schemes: couldn't read the list: " + e.Message);
      }
      return _list ??= new List<Entry>();
    }
  }

  static void Save()
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(List, new JsonSerializerOptions { WriteIndented = true }));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("AI schemes: couldn't save the list: " + e.Message);
    }
  }

  internal static bool IsOn(string id) => List.Any(e => e.Id == id);

  static void Toggle(ArmyPainterSchemeData data)
  {
    var id = data.Identifier ?? "";
    if (id == "")
    {
      return;
    }
    var on = List.RemoveAll(e => e.Id == id) == 0;
    if (on)
    {
      List.Add(new Entry { Id = id, Title = data.Title ?? id, Faction = data.Faction.ToString() });
    }
    Save();
    Plugin.Logger.LogInfo($"AI schemes: \"{data.Title}\" {(on ? "on" : "off")} for {data.Faction} AI armies");
  }

  /// <summary>"Blood Angels 3rd" -> "Blood A…": short enough for the lobby's colour box.</summary>
  static string Abbrev(string title)
  {
    var t = title.Replace("[A]", "").Trim();
    return t.Length <= 9 ? t : t[..7].TrimEnd() + "…";
  }

  // --- The "AI" boxes on the scheme tiles ---

  const string BoxName = "DoW4Painter_AI";

  /// <summary>Twice a second while the Painter is open: every tile of your schemes has its box, showing its state.</summary>
  internal static void Tick()
  {
    var manager = SharingHooks.Painter?.SchemesManager;
    if (manager == null)
    {
      return;
    }
    SchemeCopy.Tick();
    Tiles("MenuModule_ScrollGrid_PainterPresets_Custom", manager.CustomCollection);
    Tiles("MenuModule_ScrollGrid_PainterPresets_CustomAdvanced", manager.CustomAdvancedCollection);
  }

  static void Tiles(string gridName, ArmyPainterSchemesCollection? collection)
  {
    var grid = GameObject.Find(gridName)?.transform.Find("ContentGrid");
    var schemes = collection?.Schemes;
    if (grid == null || schemes == null)
    {
      return;
    }
    var n = 0;
    for (var i = 0; i < grid.childCount && n < schemes.Count; i++)
    {
      var tile = grid.GetChild(i);
      if (!tile.gameObject.activeSelf)
      {
        continue;
      }
      var data = schemes[n++]?.SchemeData;
      if (data != null)
      {
        Box(tile, data);
        SchemeCopy.Box(tile);
      }
    }
  }

  static void Box(Transform tile, ArmyPainterSchemeData data)
  {
    var box = tile.Find(BoxName);
    if (box == null)
    {
      var rt = Node(BoxName, tile);
      // Sized with the tile, just left of the game's own corner checkmark (the scheme in use).
      rt.anchorMin = new Vector2(0.6f, 0.86f);
      rt.anchorMax = new Vector2(0.84f, 0.98f);
      rt.offsetMin = rt.offsetMax = Vector2.zero;
      var img = Add<Image>(rt.gameObject);
      Add<Outline>(rt.gameObject).effectDistance = new Vector2(1, -1);
      var label = Label(rt, "AI", 14, TextColor, TextAlignmentOptions.Center);
      label.fontStyle = FontStyles.Bold;
      label.enableAutoSizing = true;
      label.fontSizeMin = 6;
      label.fontSizeMax = 72;
      var lr = label.rectTransform;
      lr.anchorMin = Vector2.zero;
      lr.anchorMax = Vector2.one;
      lr.offsetMin = lr.offsetMax = Vector2.zero;
      var b = Add<Button>(rt.gameObject);
      b.targetGraphic = img;
      var tileRef = tile;
      b.onClick.AddListener((UnityEngine.Events.UnityAction)(() => Clicked(tileRef)));
      box = rt;
    }
    box.SetAsLastSibling();
    var on = IsOn(data.Identifier ?? "");
    box.GetComponent(Il2CppType.Of<Image>()).Cast<Image>().color = on ? new Color(Gold.r, Gold.g, Gold.b, 0.95f) : new Color(0.12f, 0.12f, 0.13f, 0.75f);
    var outline = box.GetComponent(Il2CppType.Of<Outline>()).Cast<Outline>();
    outline.effectColor = on ? new Color(1f, 0.92f, 0.6f, 0.9f) : new Color(0.4f, 0.4f, 0.4f, 0.5f);
    var text = box.GetComponentInChildren(Il2CppType.Of<TextMeshProUGUI>(), true).Cast<TextMeshProUGUI>();
    text.color = on ? Dark : new Color(0.65f, 0.65f, 0.65f, 0.7f);
  }

  /// <summary>Tiles are reused for other schemes as the list scrolls: the scheme is looked up again at click time.</summary>
  static void Clicked(Transform tile)
  {
    if (DataOf(tile) is { } data)
    {
      Toggle(data);
      Box(tile, data);
    }
  }

  /// <summary>The scheme a tile of your schemes shows right now (null when it shows none).</summary>
  internal static ArmyPainterSchemeData? DataOf(Transform tile)
  {
    var manager = SharingHooks.Painter?.SchemesManager;
    var grid = tile.parent;
    var collection = grid?.parent?.name == "MenuModule_ScrollGrid_PainterPresets_CustomAdvanced" ? manager?.CustomAdvancedCollection : manager?.CustomCollection;
    var schemes = collection?.Schemes;
    if (grid == null || schemes == null)
    {
      return null;
    }
    var n = 0;
    for (var i = 0; i < grid.childCount && n < schemes.Count; i++)
    {
      var t = grid.GetChild(i);
      if (!t.gameObject.activeSelf)
      {
        continue;
      }
      if (t.Pointer == tile.Pointer)
      {
        return schemes[n]?.SchemeData;
      }
      n++;
    }
    return null;
  }

  // --- The skirmish lobby and the battle ---

  static readonly Dictionary<IntPtr, string> OurEntries = new();
  static readonly Dictionary<string, string> Chosen = new();

  // The lobby's colour list only draws swatches: each scheme gets a swatch colour of its own (a dark tone nobody
  // picks), and LobbyTick writes the scheme's short name over every swatch showing it, in the list and in the box.
  static readonly Dictionary<string, (Color Color, string Name)> Markers = new();

  static Color Marker(string id)
  {
    if (!Markers.TryGetValue(id, out var m))
    {
      var i = Markers.Count;
      m = (new Color(0.105f, 0.095f, 0.085f + i * 0.004f, 1f), Abbrev(List.FirstOrDefault(e => e.Id == id)?.Title ?? id));
      Markers[id] = m;
    }
    return m.Color;
  }

  const string LabelName = "DoW4Painter_AIName";
  static float _nextLobby;

  /// <summary>Twice a second: the scheme's short name on every colour box showing one of ours (the closed box and the
  /// open list's items), and on no other.</summary>
  internal static void LobbyTick()
  {
    if (Markers.Count == 0 || Time.unscaledTime < _nextLobby)
    {
      return;
    }
    _nextLobby = Time.unscaledTime + 0.5f;
    var names = Markers.Values.Select(m => m.Name).ToHashSet();
    foreach (var o in Object.FindObjectsByType(Il2CppType.Of<KingArt.Ui.Public.Components.SingleSelectDropdown>(), FindObjectsSortMode.None))
    {
      var dd = o.Cast<KingArt.Ui.Public.Components.SingleSelectDropdown>();
      var options = dd.options;
      var v = dd.value;
      var text = options != null && v >= 0 && v < options.Count ? options[v]?.text : null;
      var closed = dd.transform.Find("ClosedState");
      if (closed != null)
      {
        Name(closed, text != null && names.Contains(text) ? text : null);
      }
      var list = dd.transform.Find("Dropdown List/Vertical ScrollRect/ViewPort/Content");
      for (var i = 0; list != null && i < list.childCount; i++)
      {
        var item = list.GetChild(i);
        var colon = item.name.IndexOf(": ", StringComparison.Ordinal);
        var itemText = colon < 0 ? null : item.name[(colon + 2)..];
        Name(item, itemText != null && names.Contains(itemText) ? itemText : null);
      }
    }
  }

  /// <summary>A gold name over a colour box (null: none).</summary>
  static void Name(Transform host, string? name)
  {
    var label = host.Find(LabelName);
    if (name == null)
    {
      if (label != null)
      {
        Object.Destroy(label.gameObject);
      }
      return;
    }
    if (label == null)
    {
      var rt = Node(LabelName, host);
      rt.anchorMin = Vector2.zero;
      rt.anchorMax = Vector2.one;
      // From the left edge (Andreas, Dec 8: centred names sat too far right); the box's arrow stays clear.
      rt.offsetMin = new Vector2(10, 2);
      rt.offsetMax = new Vector2(-34, -2);
      var text = Add<TextMeshProUGUI>(rt.gameObject);
      if (Font != null)
      {
        text.font = Font;
      }
      text.alignment = TextAlignmentOptions.MidlineLeft;
      text.color = Gold;
      text.enableAutoSizing = true;
      text.fontSizeMin = 6;
      text.fontSizeMax = 26;
      text.raycastTarget = false;
      label = rt;
    }
    label.SetAsLastSibling();
    label.GetComponent(Il2CppType.Of<TextMeshProUGUI>()).Cast<TextMeshProUGUI>().text = name;
  }

  static string SlotKey(BattleSetup.Slot slot) => slot.BattleSlotId.ToString();

  /// <summary>Another faction for an AI player: its colour list gets that faction's schemes.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(PlayerSlotViewModel), nameof(PlayerSlotViewModel.OnFactionChanged))]
  static void FactionChanged(PlayerSlotViewModel __instance) => Colors(__instance);

  /// <summary>After the lobby lists an AI player's colours: the switched-on schemes of its faction too.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(PlayerSlotViewModel), nameof(PlayerSlotViewModel.RefreshAvailableColors))]
  static void Colors(PlayerSlotViewModel __instance)
  {
    try
    {
      var setup = __instance.AssignedSetupSlot;
      var slot = setup?.BattleSetup;
      var dropdown = __instance.ColorSetting;
      var entries = dropdown?.AvailableEntries;
      if (setup == null || slot == null || dropdown == null || entries == null || !setup.IsOccupiedByAI || slot.AIType != AIType.Skirmish)
      {
        return;
      }
      // Entries of another faction go first (an AI switched from Space Marines to Orks).
      for (var i = entries.Count - 1; i >= 0; i--)
      {
        if (OurEntries.ContainsKey(entries[i].Pointer))
        {
          entries.RemoveAt(i);
        }
      }
      var mine = List.Where(e => e.Faction == slot.ChosenFaction.ToString()).ToList();
      // A scheme chosen for this slot that isn't of its faction any more is dropped.
      if (Chosen.TryGetValue(SlotKey(slot), out var chosen) && mine.All(e => e.Id != chosen))
      {
        Chosen.Remove(SlotKey(slot));
        if (slot.SetSchemeIdentifier == chosen)
        {
          slot.SetSchemeIdentifier = null;
        }
      }
      if (mine.Count == 0)
      {
        return;
      }
      DropDownImageEntry? selected = dropdown.SelectedEntry;
      foreach (var e in mine)
      {
        var entry = new DropDownImageEntry(Abbrev(e.Title), "", Marker(e.Id));
        entry.HasColor = true;
        entry.TooltipTitle = e.Title;
        entry.TooltipContent = "Your scheme for this AI army (DoW4 Painter mod). Only your screen shows it.";
        entries.Add(entry);
        OurEntries[entry.Pointer] = e.Id;
        if (Chosen.TryGetValue(SlotKey(slot), out var id) && id == e.Id)
        {
          selected = entry;
        }
      }
      // The list is observable: the dropdown shows the new entries by itself. A scheme chosen earlier stays selected.
      if (selected != null && OurEntries.ContainsKey(selected.Pointer))
      {
        dropdown.UpdateSelectedEntry(selected);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("AI schemes: lobby colours: " + e.Message);
    }
  }

  /// <summary>One of ours picked: the AI slot gets the scheme (the game's own colour handling is skipped). A colour
  /// picked: back to the game's.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(PlayerSlotViewModel), nameof(PlayerSlotViewModel.OnColorChanged))]
  static bool ColorChanged(PlayerSlotViewModel __instance, DropDownImageEntry entry)
  {
    try
    {
      var slot = __instance.AssignedSetupSlot?.BattleSetup;
      if (slot == null)
      {
        return true;
      }
      var key = SlotKey(slot);
      if (entry != null && OurEntries.TryGetValue(entry.Pointer, out var id))
      {
        Chosen[key] = id;
        // The box shows the choice (the game's own colour handling, skipped here, would set it).
        __instance.ColorSetting?.UpdateSelectedEntry(entry);
        slot.SetSchemeIdentifier = id;
        Plugin.Logger.LogInfo($"AI schemes: slot {key} ({slot.ChosenFaction}) gets scheme {id}");
        return false;
      }
      if (Chosen.Remove(key, out var was) && slot.SetSchemeIdentifier == was)
      {
        slot.SetSchemeIdentifier = null;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("AI schemes: colour change: " + e.Message);
    }
    return true;
  }

  /// <summary>The battle is set up: every AI slot with a chosen scheme keeps it, whatever the setup did in between.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.SetupBattleSlots))]
  static void Setup(BattleSetup battleSetup)
  {
    try
    {
      var slots = battleSetup?.Slots;
      for (var i = 0; slots != null && i < slots.Count; i++)
      {
        var s = slots[i];
        if (s.AIType == AIType.Skirmish && Chosen.TryGetValue(SlotKey(s), out var id))
        {
          s.SetSchemeIdentifier = id;
          Plugin.Logger.LogInfo($"AI schemes: battle slot {SlotKey(s)} ({s.ChosenFaction}) painted with {id}");
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("AI schemes: battle setup: " + e.Message);
    }
  }
}
