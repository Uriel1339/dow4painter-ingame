using System.Text.Json;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DoW4Painter.Freehand;

/// <summary>
/// Where the player dragged the brush bar and the colour picker by their Move tabs (a player with a 49" screen, Dec 20:
/// "if menu toggles would be able to freely move around on screen would be cool"). Kept in
/// BepInEx/config/DoW4Painter/panel-places.json with the painter mod's panels (its PanelPlaces): "freehand-bar" and
/// "freehand-picker" are [x, y], x how far across the room the panel has (0: at the left edge, 1: at the right edge), y
/// its bottom as a share of the screen height. Each write takes the file as it is on disk and changes only its own
/// entry. The Studio's Reset panel places deletes the file and counts up an AppDomain value; Freehand then forgets its
/// places. Unity thread only.
/// </summary>
internal static class HudPlaces
{
  internal const string Bar = "freehand-bar";
  internal const string Picker = "freehand-picker";

  /// <summary>The painter mod counts it up with each Reset panel places.</summary>
  const string ResetSignal = "DoW4Painter.PanelPlaces.Reset";

  static readonly string FilePath = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "panel-places.json");
  static Dictionary<string, float[]>? _all;
  static int _resetSeen;
  static Sprite? _dots;

  static Dictionary<string, float[]> All
  {
    get
    {
      if (_all == null)
      {
        _resetSeen = Signal();
        _all = Read();
      }
      return _all;
    }
  }

  static int Signal() => AppDomain.CurrentDomain.GetData(ResetSignal) is int i ? i : 0;

  static Dictionary<string, float[]> Read()
  {
    try
    {
      if (File.Exists(FilePath) && JsonSerializer.Deserialize<Dictionary<string, float[]>>(File.ReadAllText(FilePath)) is { } read)
      {
        return read;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: couldn't read " + FilePath + ": " + e.Message);
    }
    return new();
  }

  /// <summary>The place the player dragged a panel to, or null: its default place.</summary>
  internal static Vector2? Get(string key) => All.TryGetValue(key, out var p) && p is { Length: 2 } ? new Vector2(p[0], p[1]) : null;

  /// <summary>A place while the panel is dragged (to disk with <see cref="Save"/> when the drag ends).</summary>
  internal static void Set(string key, Vector2 at) => All[key] = new[] { at.x, at.y };

  /// <summary>Back in its default place.</summary>
  internal static void Forget(string key)
  {
    All.Remove(key);
    Save(key);
  }

  /// <summary>One panel's place to disk; the painter mod's entries are kept as they are on disk now.</summary>
  internal static void Save(string key)
  {
    try
    {
      var disk = Read();
      if (All.TryGetValue(key, out var place))
      {
        disk[key] = place;
      }
      else if (!disk.Remove(key))
      {
        return;
      }
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(disk));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: couldn't write " + FilePath + ": " + e.Message);
    }
  }

  /// <summary>The Studio's Reset panel places happened since the last look: every place forgotten (the file is gone).</summary>
  internal static bool ResetSeen()
  {
    if (_all == null)
    {
      return false;
    }
    var n = Signal();
    if (n == _resetSeen)
    {
      return false;
    }
    _resetSeen = n;
    _all = new();
    Plugin.Logger.LogInfo("Freehand: the brush bar and the colour picker are back in their default places");
    return true;
  }

  /// <summary>One uGUI event of an EventTrigger; an exception stays in here (it would stop the bar's Tick).</summary>
  internal static void On(EventTrigger trigger, EventTriggerType type, Action<PointerEventData> act)
  {
    var entry = new EventTrigger.Entry { eventID = type };
    entry.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)new Action<BaseEventData>(data =>
    {
      try
      {
        if (data?.TryCast<PointerEventData>() is { } e)
        {
          act(e);
        }
      }
      catch (Exception ex)
      {
        Plugin.Logger.LogWarning("Freehand: moving a panel: " + ex.Message);
      }
    }));
    trigger.triggers.Add(entry);
  }

  /// <summary>Six dots, two by three, white on clear: the sign of a handle to drag (the painter mod's panels have it).</summary>
  internal static Sprite Dots()
  {
    if (_dots != null && !_dots.WasCollected)
    {
      return _dots;
    }
    const int w = 10, h = 16;
    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DoW4Freehand_grip" };
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var a = 0f;
        foreach (var cx in new[] { 2.5f, 7f })
        {
          foreach (var cy in new[] { 2.5f, 8f, 13.5f })
          {
            a = Mathf.Max(a, Mathf.Clamp01(2.1f - Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy))));
          }
        }
        tex.SetPixel(x, y, new Color(1, 1, 1, a));
      }
    }
    tex.Apply(false, true);
    Keep.Asset(tex);
    _dots = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
    Keep.Asset(_dots);
    return _dots;
  }
}
