using Assets.Code.UI.com.kingart.dow.ui.Views;
using Il2CppInterop.Runtime;
using KingArt.UI.Views;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// The campaign colours switches (Andreas, Dec 11: "there should be a checkbox somewhere when clicking campaign, or in
/// the settings menu or such. it should be off by default"): a small box in the bottom right of the campaign screens
/// (New / Load Campaign and Play Mission) with ArmyColours' two campaign settings. Both off until ticked; the same
/// settings are in MCM (MODS, DoW4 Painter In-Game, Armies) and the .cfg.
/// </summary>
internal static class CampaignSwitch
{
  static GameObject? _root;
  static Image? _own;
  static Image? _others;

  /// <summary>Off the campaign screens (Driver checks the game's screen name first, without a scene-wide look).</summary>
  internal static void Hide()
  {
    if (_root != null && !_root.WasCollected && _root.activeSelf)
    {
      _root.SetActive(false);
    }
  }

  /// <summary>Twice a second on the campaign screens: shown while a campaign view is up.</summary>
  internal static void Tick(string ui)
  {
    if (!CampaignScreen(ui))
    {
      Hide();
      return;
    }
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    _root!.SetActive(!PopUps.Open);
    PanelPlaces.Watch();
    Place();
    Refresh();
  }

  static RectTransform? _box;

  /// <summary>The bottom right corner of the screen, or where the player dragged the box.</summary>
  static void Place()
  {
    if (_box == null || _box.WasCollected)
    {
      return;
    }
    _box.anchorMin = new Vector2(1, 0);
    _box.anchorMax = new Vector2(1, 0);
    _box.pivot = new Vector2(1, 0);
    _box.anchoredPosition = new Vector2(-14, 14);
    PanelPlaces.Apply(_box, PanelPlaces.Campaign);
  }

  // The campaign view found last, checked directly: a scene-wide look for one costs 20-45 ms on slower PCs (Dan [RC]'s
  // report, Dec 14: 33-44 ms twice a second on the campaign screens, a stutter on the half second). New looks: on every
  // tick for 3 s after the game's screen changes (the view comes up a moment after the screen name), then every 10 s
  // while none is up.
  static Behaviour? _view;
  static string? _screen;
  static float _lookUntil;
  static float _nextLook;

  static bool CampaignScreen(string ui)
  {
    if (_view != null && !_view.WasCollected && _view.isActiveAndEnabled)
    {
      return true;
    }
    var now = Time.unscaledTime;
    if (ui != _screen)
    {
      _screen = ui;
      _lookUntil = now + 3f;
    }
    if (now > _lookUntil && now < _nextLook)
    {
      return false;
    }
    _nextLook = now + 10f;
    // the screen's own view first: each look is a scene-wide search, so the other one only when that finds nothing
    var campaign = Il2CppType.Of<CampaignSelectionView>();
    var mission = Il2CppType.Of<CampaignMissionSelectionView>();
    var missionFirst = ui.Contains("Mission");
    _view = Showing(missionFirst ? mission : campaign) ?? Showing(missionFirst ? campaign : mission);
    return _view != null;
  }

  static Behaviour? Showing(Il2CppSystem.Type type)
  {
    foreach (var o in Object.FindObjectsByType(type, FindObjectsSortMode.None))
    {
      if (o.TryCast<Behaviour>() is { isActiveAndEnabled: true } view)
      {
        return view;
      }
    }
    return null;
  }

  static void Build()
  {
    Font ??= GameFont();
    _root = new GameObject("DoW4Painter_CampaignColours");
    Object.DontDestroyOnLoad(_root);
    var canvas = Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    canvas.sortingOrder = 4980;
    var scaler = Add<CanvasScaler>(_root);
    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    scaler.referenceResolution = new Vector2(1920, 1080);
    scaler.matchWidthOrHeight = 1f;
    Add<GraphicRaycaster>(_root);
    var box = Node("Box", _root.transform);
    _box = box;
    box.sizeDelta = new Vector2(300, 0);
    Place();
    Add<Image>(box.gameObject).color = PanelColor;
    Frame(box.gameObject, FrameColor);
    var v = Add<VerticalLayoutGroup>(box.gameObject);
    v.padding = new RectOffset(10, 10, 8, 8);
    v.spacing = 4;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;
    Add<ContentSizeFitter>(box.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    // The title drags the box (PanelPlaces).
    var headRow = Row(box, 18);
    var head = Label(headRow, "DoW4 Painter: campaign colours", 13, Gold);
    Flex(head.gameObject, true);
    PanelPlaces.Grip(headRow, box, PanelPlaces.Campaign, Place);
    var own = Row(box, 24);
    _own = Check(own, "Your army wears your scheme", () => Flip(Plugin.Cfg.CampaignOwnScheme));
    var others = Row(box, 24);
    _others = Check(others, "Other armies wear your schemes", () => Flip(Plugin.Cfg.CampaignOtherArmies));
    var hint = Label(box, "Your active scheme of each army's faction, instead of the story colours. Your own faction's allies keep theirs.", 11, Muted);
    hint.enableWordWrapping = true;
    Height(hint.gameObject, 30);
    Plugin.Logger.LogInfo("Campaign colours switches built");
  }

  static void Flip(BepInEx.Configuration.ConfigEntry<bool> setting)
  {
    setting.Value = !setting.Value;
    Plugin.Logger.LogInfo($"Campaign colours: {setting.Definition.Key} {(setting.Value ? "on" : "off")}");
    Refresh();
  }

  static void Refresh()
  {
    if (_own != null)
    {
      _own.color = Plugin.Cfg.CampaignOwnScheme.Value ? Gold : Clear;
    }
    if (_others != null)
    {
      _others.color = Plugin.Cfg.CampaignOtherArmies.Value ? Gold : Clear;
    }
  }
}
