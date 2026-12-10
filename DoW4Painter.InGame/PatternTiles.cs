using System.Reflection;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// Pictures and names on the pattern picker's tiles (Andreas, Dec 8: "clicking through each one as a user is kinda
/// annoying"; the game's tiles are blank). The pictures are Andreas's shots of a Blood Raven greave in each pattern,
/// black and white (Resources/patterns). Twice a second while the Painter is open.
/// </summary>
internal static class PatternTiles
{
  internal static ArmyPainterPatternPickerProperty? Picker;

  static readonly Dictionary<string, string> Designs = new()
  {
    ["checks"] = "Checks",
    ["hazard"] = "Hazard",
    ["stripes"] = "Stripes",
    ["dots"] = "Dots",
    ["diamonds"] = "Diamonds",
    ["camo"] = "Camo",
  };

  static readonly Dictionary<string, string> Names = new Dictionary<string, string>
  {
    ["default"] = "None",
    ["leather"] = "Leather",
    ["metal"] = "Metal",
    ["paintedmetal"] = "Painted metal",
  }.Concat(PatternLibrary.DesignNames.SelectMany(d => PatternLibrary.Sizes.Select(s =>
    new KeyValuePair<string, string>($"dow4p_{d}{s.Suffix}", $"{Designs[d]} {s.Label}")))).ToDictionary(kv => kv.Key, kv => kv.Value);

  static readonly Dictionary<string, Sprite?> Pictures = new();

  /// <summary>A design's name as the tiles show it ("Checks").</summary>
  internal static string DesignName(string design) => Designs.TryGetValue(design, out var n) ? n : design;
  const string PictureName = "DoW4Painter_Picture";
  const string LabelName = "DoW4Painter_Name";

  internal static void Tick()
  {
    var picker = Picker;
    var patterns = picker == null || picker.WasCollected ? null : picker.Patterns;
    var grid = GameObject.Find("PatternSelector")?.transform.Find("MenuModule_SettingsList(Root)/Content/ContentGrid");
    if (patterns == null || grid == null)
    {
      return;
    }
    var n = 0;
    for (var i = 0; i < grid.childCount && n < patterns.Count; i++)
    {
      var tile = grid.GetChild(i);
      if (!tile.gameObject.activeSelf)
      {
        continue;
      }
      var key = patterns[n++]?.Pattern ?? "";
      Dress(tile, key);
    }
  }

  static void Dress(Transform tile, string key)
  {
    // Inside the tile's own picture area (AnimScalingGroup/BaseContent/background), above its Texture image.
    var area = tile.Find("AnimScalingGroup/BaseContent/background") ?? tile;
    var picture = area.Find(PictureName);
    if (picture == null)
    {
      var rt = Node(PictureName, area);
      rt.anchorMin = Vector2.zero;
      rt.anchorMax = Vector2.one;
      rt.offsetMin = rt.offsetMax = Vector2.zero;
      var img = Add<Image>(rt.gameObject);
      img.raycastTarget = false;
      img.preserveAspect = false;
      rt.SetAsLastSibling();
      picture = rt;
    }
    var image = picture.GetComponent(Il2CppType.Of<Image>()).Cast<Image>();
    var sprite = Picture(key);
    image.sprite = sprite;
    image.enabled = sprite != null;

    var label = tile.Find(LabelName);
    if (label == null)
    {
      var rt = Node(LabelName, tile);
      rt.anchorMin = new Vector2(0.04f, 0.02f);
      rt.anchorMax = new Vector2(0.96f, 0.3f);
      rt.offsetMin = rt.offsetMax = Vector2.zero;
      var back = Add<Image>(rt.gameObject);
      back.color = new Color(0, 0, 0, 0.6f);
      back.raycastTarget = false;
      var text = Label(rt, "", 12, TextColor, TextAlignmentOptions.Center);
      text.enableAutoSizing = true;
      text.fontSizeMin = 5;
      text.fontSizeMax = 40;
      text.raycastTarget = false;
      var tr = text.rectTransform;
      tr.anchorMin = Vector2.zero;
      tr.anchorMax = Vector2.one;
      tr.offsetMin = new Vector2(2, 0);
      tr.offsetMax = new Vector2(-2, 0);
      label = rt;
    }
    label.SetAsLastSibling();
    label.GetComponentInChildren(Il2CppType.Of<TextMeshProUGUI>(), true).Cast<TextMeshProUGUI>().text =
      Names.TryGetValue(key, out var shown) ? shown : key.Replace("_", " ");
  }

  static Sprite? Picture(string key)
  {
    if (Pictures.TryGetValue(key, out var cached) && (cached == null || !cached.WasCollected))
    {
      return cached;
    }
    Sprite? sprite = null;
    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"patterns/{key}.png");
    if (s != null)
    {
      using var ms = new MemoryStream();
      s.CopyTo(ms);
      var bytes = ms.ToArray();
      var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "DoW4Painter_" + key };
      if (ImageConversion.LoadImage(tex, (Il2CppStructArray<byte>)bytes, true))
      {
        Object.DontDestroyOnLoad(tex);
        sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        Object.DontDestroyOnLoad(sprite);
      }
    }
    // No photo (the sizes added after 0.6.0): the design as it repeats at that size.
    if (sprite == null && PatternLibrary.Tile(key) is { } tile)
    {
      sprite = Sprite.Create(tile, new Rect(0, 0, tile.width, tile.height), new Vector2(0.5f, 0.5f), 100f);
      Object.DontDestroyOnLoad(sprite);
    }
    Pictures[key] = sprite;
    return sprite;
  }
}
