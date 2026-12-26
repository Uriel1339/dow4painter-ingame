using System.Text.Json;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Movable panels (a player with a 49" screen, Dec 20: "if menu toggles would be able to freely move around on screen
/// would be cool"): the Studio, the DoW4Painter.com panel and the campaign colours box are dragged by their title bars
/// (Freehand's brush bar and colour picker by their own tabs, in Freehand's copy of this). The title bar takes uGUI's
/// drag, so a button the press started on is not clicked, and while the mouse button is down a clear layer over the
/// screen keeps the game's camera and selection out of it.
///
/// The places are kept in BepInEx/config/DoW4Painter/panel-places.json, shared with Freehand ({"studio": [x, y], ...}):
/// x is how far across the room the panel has (0: at the left edge, 1: at the right edge), y its top as a share of the
/// screen height (Freehand's "freehand-bar" and "freehand-picker": their bottom), so a panel stays at its edge after a
/// change of resolution or window shape. Applied places are kept on
/// screen. A panel without an entry sits where it always did; Reset panel places (Studio) empties the file and tells
/// Freehand through the AppDomain value below. Unity thread only.
/// </summary>
internal static class PanelPlaces
{
  internal const string Studio = "studio";
  internal const string Site = "site";
  internal const string Campaign = "campaign";
  internal const string DecalNotice = "decal-notice";
  internal const string Desk = "desk";

  /// <summary>Goes up by one with each reset; Freehand forgets its places when it changes.</summary>
  const string ResetSignal = "DoW4Painter.PanelPlaces.Reset";

  static readonly string FilePath = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "panel-places.json");
  static Dictionary<string, float[]>? _all;
  // Each panel's own placing (its default place, then Apply), run again while it is dragged and after a reset.
  static readonly Dictionary<string, Action> Placers = new();
  static GameObject? _shield;
  static Sprite? _dots;
  // Takes the pointer without showing: not quite clear, so no culling of transparent meshes can drop it from raycasts.
  static readonly Color Catch = new(0, 0, 0, 0.004f);

  static string _dragKey = "";
  static RectTransform? _dragPanel;
  static Vector2 _startTopLeft, _pressAt, _size;
  static float _keep;

  /// <summary>A panel is being dragged (the mouse button is still down).</summary>
  internal static bool Dragging => _dragKey != "";

  static Dictionary<string, float[]> All => _all ??= Read();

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
      Plugin.Logger.LogWarning("Panel places: couldn't read " + FilePath + ": " + e.Message);
    }
    return new();
  }

  /// <summary>One panel's place to disk. Freehand writes the same file: its entries are taken as they are on disk now.</summary>
  static void Write(string key)
  {
    try
    {
      var disk = Read();
      if (All.TryGetValue(key, out var place))
      {
        disk[key] = place;
      }
      else
      {
        disk.Remove(key);
      }
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(disk));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Panel places: couldn't write " + FilePath + ": " + e.Message);
    }
  }

  /// <summary>The place the player dragged a panel to, or null: its default place.</summary>
  internal static Vector2? Get(string key) => All.TryGetValue(key, out var p) && p is { Length: 2 } ? new Vector2(p[0], p[1]) : null;

  /// <summary>
  /// Puts a moved panel at its place: its top left corner there, kept on screen (the whole panel, or its top
  /// <paramref name="keepUnits"/> canvas units for a panel that fits its height to the screen itself). The anchors keep
  /// their spread, so a panel as wide (or tall) as a share of the screen stays so. Nothing happens without a place.
  /// </summary>
  internal static void Apply(RectTransform panel, string key, float keepUnits = 0)
  {
    if (Get(key) is not { } at || panel == null || panel.WasCollected)
    {
      return;
    }
    var size = PixelSize(panel);
    float sw = Mathf.Max(1, Screen.width), sh = Mathf.Max(1, Screen.height);
    var keep = KeepPixels(panel, size, keepUnits);
    var left = Mathf.Clamp01(at.x) * Mathf.Max(0, sw - size.x);
    var top = Mathf.Clamp(at.y * sh, 0, Mathf.Max(0, sh - keep));
    var dx = panel.anchorMax.x - panel.anchorMin.x;
    var dy = panel.anchorMax.y - panel.anchorMin.y;
    panel.pivot = new Vector2(0, 1);
    panel.anchorMin = new Vector2(left / sw, 1f - top / sh - dy);
    panel.anchorMax = new Vector2(left / sw + dx, 1f - top / sh);
    panel.anchoredPosition = Vector2.zero;
  }

  /// <summary>
  /// Makes <paramref name="head"/> (a panel's title row) the handle that drags <paramref name="panel"/>: grip dots at its
  /// left, a clear raycast target over it, and uGUI's drag events. <paramref name="place"/> is the panel's own placing
  /// (default place, then Apply), run while it moves and after a reset.
  /// </summary>
  internal static void Grip(RectTransform head, RectTransform panel, string key, Action place, float keepUnits = 0)
  {
    Placers[key] = place;
    var dots = Node("Grip", head);
    dots.SetAsFirstSibling();
    var img = Add<Image>(dots.gameObject);
    img.sprite = _dots ??= DotsSprite();
    img.preserveAspect = true;
    img.color = Muted;
    img.raycastTarget = false;
    Width(dots.gameObject, 10);
    // The title text doesn't take the pointer: the row's own clear image does.
    if (head.GetComponent<Graphic>() is { } g)
    {
      g.raycastTarget = true;
    }
    else
    {
      Add<Image>(head.gameObject).color = Catch;
    }
    var t = Add<EventTrigger>(head.gameObject);
    On(t, EventTriggerType.BeginDrag, e => Begin(e, panel, key, keepUnits));
    On(t, EventTriggerType.Drag, Move);
    On(t, EventTriggerType.EndDrag, _ => End());
  }

  static void On(EventTrigger trigger, EventTriggerType type, Action<PointerEventData> act)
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
        Plugin.Logger.LogWarning("Panel places: " + ex.Message);
      }
    }));
    trigger.triggers.Add(entry);
  }

  static void Begin(PointerEventData e, RectTransform panel, string key, float keepUnits)
  {
    if (e.button != PointerEventData.InputButton.Left || panel == null || panel.WasCollected)
    {
      return;
    }
    // Nothing under the press is clicked when the button comes up.
    e.eligibleForClick = false;
    var r = ScreenRect(panel);
    _size = r.size;
    _startTopLeft = new Vector2(r.xMin, r.yMax);
    _pressAt = e.pressPosition;
    _keep = KeepPixels(panel, _size, keepUnits);
    _dragPanel = panel;
    _dragKey = key;
    Shield(true);
  }

  static void Move(PointerEventData e)
  {
    if (!Dragging)
    {
      return;
    }
    if (_dragPanel == null || _dragPanel.WasCollected)
    {
      End();
      return;
    }
    float sw = Mathf.Max(1, Screen.width), sh = Mathf.Max(1, Screen.height);
    var topLeft = _startTopLeft + (e.position - _pressAt);
    var room = sw - _size.x;
    var x = room > 1 ? Mathf.Clamp01(topLeft.x / room) : 0f;
    var y = Mathf.Clamp((sh - topLeft.y) / sh, 0f, Mathf.Max(0, sh - _keep) / sh);
    All[_dragKey] = new[] { x, y };
    if (Placers.TryGetValue(_dragKey, out var place))
    {
      place();
    }
  }

  /// <summary>The drag ends (the button came up): the place goes to disk and the clear layer goes.</summary>
  static void End()
  {
    Shield(false);
    if (!Dragging)
    {
      return;
    }
    var key = _dragKey;
    _dragKey = "";
    _dragPanel = null;
    Write(key);
    if (Get(key) is { } at)
    {
      Plugin.Logger.LogInfo($"Panel places: {key} moved to {at.x:0.###} across, top at {at.y:0.###}");
    }
  }

  /// <summary>Twice a second from the panels' ticks: a drag whose end never came (its panel hidden mid-drag) ends once
  /// the left button is up.</summary>
  internal static void Watch()
  {
    if (Dragging && !Native.KeyHeld(0x01))
    {
      End();
    }
  }

  /// <summary>Every panel back in its default place (Studio: Reset panel places), Freehand's too.</summary>
  internal static void ResetAll()
  {
    End();
    All.Clear();
    try
    {
      if (File.Exists(FilePath))
      {
        File.Delete(FilePath);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Panel places: couldn't delete " + FilePath + ": " + e.Message);
    }
    var n = AppDomain.CurrentDomain.GetData(ResetSignal) is int i ? i + 1 : 1;
    AppDomain.CurrentDomain.SetData(ResetSignal, n);
    foreach (var (key, place) in Placers.ToList())
    {
      try
      {
        place();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Panel places: {key} not put back yet: {e.Message}");
      }
    }
    Plugin.Logger.LogInfo("Panel places: every panel back in its default place");
  }

  /// <summary>The panel's rectangle in screen pixels (overlay canvases: world units are pixels).</summary>
  static Rect ScreenRect(RectTransform rt)
  {
    var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
    rt.GetWorldCorners(corners);
    return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
  }

  static Vector2 PixelSize(RectTransform rt) => ScreenRect(rt).size;

  static float KeepPixels(RectTransform panel, Vector2 size, float keepUnits)
  {
    if (keepUnits <= 0 || panel.rect.height < 1)
    {
      return size.y;
    }
    return Mathf.Min(size.y, keepUnits * size.y / panel.rect.height);
  }

  /// <summary>While a panel is dragged: a clear layer over the whole screen, under the mod's panels and over the game,
  /// so the game sees the pointer on a menu (no camera turn, no selection) even where the panel can't follow it. A
  /// click on it ends a drag that lost its end.</summary>
  static void Shield(bool on)
  {
    if (!on && (_shield == null || _shield.WasCollected))
    {
      return;
    }
    if (_shield == null || _shield.WasCollected)
    {
      _shield = new GameObject("DoW4Painter_DragShield");
      Object.DontDestroyOnLoad(_shield);
      var canvas = Add<Canvas>(_shield);
      canvas.renderMode = RenderMode.ScreenSpaceOverlay;
      canvas.sortingOrder = 4975;
      Add<GraphicRaycaster>(_shield);
      var cover = Node("Cover", _shield.transform);
      Stretch(cover, 0);
      Add<Image>(cover.gameObject).color = Catch;
      On(Add<EventTrigger>(cover.gameObject), EventTriggerType.PointerDown, _ => End());
    }
    if (_shield.activeSelf != on)
    {
      _shield.SetActive(on);
    }
  }

  /// <summary>Six dots, two by three, white on clear: the sign of a handle to drag.</summary>
  static Sprite DotsSprite()
  {
    const int w = 10, h = 16;
    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DoW4Painter_grip", hideFlags = HideFlags.DontUnloadUnusedAsset };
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
    var s = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
    s.hideFlags = HideFlags.DontUnloadUnusedAsset;
    return s;
  }
}
