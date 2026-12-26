using KingArt.KaosClient.Public;
using KingArt.OnlineServices.ClientApi.SignalR.Data;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// A small box on the multiplayer screens outside private lobbies (Andreas, Dec 26, moved decals in multiplayer: "default
/// on - let ppl turn it off manually; maybe add a little disclaimer or state flag or something in multiplayer modes
/// (outside private lobbies)"): other players see your moved decals, and where to turn that off. Shown in the lobby
/// browser, in a lobby that isn't private (or can't be read) and during a matchmaking search, while [Multiplayer] Decals
/// is on and the player has decal changes at all. Its own canvas: nothing of the game's screens is touched, only its
/// title bar takes the mouse (drag it, or Hide until the next start).
/// </summary>
internal static class DecalNotice
{
  const string Lobby = "MultiplayerLobby";
  const string Browser = "MultiplayerLobbyBrowser";
  /// <summary>A lobby's settings arrive a moment after its screen: this long without them before it counts as not private.</summary>
  const float Patience = 4f;

  static GameObject? _root;
  static RectTransform? _box;
  static bool _hidden;
  static string _screen = "";
  static float _screenAt;
  static float _next;
  static bool _show;
  static string _told = "";

  /// <summary>Twice a second with the game's screen name (Driver).</summary>
  internal static void Tick(string ui)
  {
    if (ui != _screen)
    {
      _screen = ui;
      _screenAt = Time.unscaledTime;
      _next = 0f;
      _show = false;
    }
    // Battles, loading and the Painter: nothing is read there.
    if (_hidden || !(ui.Contains("Multiplayer") || ui == "MainMenu") || !MultiplayerSwitch.DecalsOn || !Studio.DecalStore.Any)
    {
      Hide();
      return;
    }
    if (Time.unscaledTime >= _next)
    {
      _next = Time.unscaledTime + 1f;
      _show = Public(ui, out var why);
      if (_told != why)
      {
        _told = why;
        Plugin.Logger.LogInfo($"Decals: multiplayer notice {(_show ? "on" : "off")}: {why}");
      }
    }
    if (!_show || PopUps.Open)
    {
      Hide();
      return;
    }
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    _root!.SetActive(true);
    PanelPlaces.Watch();
    Place();
  }

  /// <summary>Is this a multiplayer screen outside a private lobby? The same reading as DoW4 Armoury's private-lobby
  /// check: private visibility and no rank name; anything unclear counts as not private.</summary>
  static bool Public(string ui, out string why)
  {
    var lobbyScreen = ui.Contains(Lobby) && !ui.Contains(Browser);
    try
    {
      var km = KingArt.GameCore.ServiceLocator.GetService<IKaosManager>();
      if (km?.Matchmaking is { MatchmakingStarted: true })
      {
        why = "matchmaking search";
        return true;
      }
      if (!lobbyScreen)
      {
        why = ui.Contains("Multiplayer") ? "screen " + ui : "no multiplayer screen";
        return ui.Contains("Multiplayer");
      }
      if (km?.Lobby is { IsConnected: true } lobby && !string.IsNullOrEmpty(lobby.LobbyId) && lobby.Settings is { } s)
      {
        var ranked = s.TryCast<LobbySettings>()?.RankName is { Length: > 0 };
        why = $"lobby {s.Visibility}{(ranked ? ", ranked" : "")}";
        return s.Visibility != LobbyVisibility.Private || ranked;
      }
      why = "lobby settings not there yet";
    }
    catch (Exception e)
    {
      why = "lobby not readable: " + e.Message;
    }
    return ui.Contains("Multiplayer") && (!lobbyScreen || Time.unscaledTime - _screenAt > Patience);
  }

  static void Hide()
  {
    if (_root != null && !_root.WasCollected && _root.activeSelf)
    {
      _root.SetActive(false);
    }
  }

  /// <summary>Top right between the menu's tabs and its settings button (top centre covered the Painter and Mods tabs,
  /// Dec 26), or where the player dragged it.</summary>
  static void Place()
  {
    if (_box == null || _box.WasCollected)
    {
      return;
    }
    _box.anchorMin = new Vector2(1, 1);
    _box.anchorMax = new Vector2(1, 1);
    _box.pivot = new Vector2(1, 1);
    _box.anchoredPosition = new Vector2(-185, -28);
    PanelPlaces.Apply(_box, PanelPlaces.DecalNotice);
  }

  static void Build()
  {
    Font ??= GameFont();
    _root = new GameObject("DoW4Painter_DecalNotice");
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
    box.sizeDelta = new Vector2(430, 0);
    var back = Add<Image>(box.gameObject);
    back.color = new Color(PanelColor.r, PanelColor.g, PanelColor.b, 0.85f);
    // Clicks go through to the game's own buttons under it.
    back.raycastTarget = false;
    Frame(box.gameObject, LineColor);
    var v = Add<VerticalLayoutGroup>(box.gameObject);
    v.padding = new RectOffset(10, 10, 5, 7);
    v.spacing = 2;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;
    Add<ContentSizeFitter>(box.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    var head = Row(box, 18);
    var title = Label(head, "DoW4 Painter: your moved decals are on", 12, Gold);
    Flex(title.gameObject, true);
    PanelPlaces.Grip(head, box, PanelPlaces.DecalNotice, Place);
    Btn(head, "Hide", () =>
    {
      _hidden = true;
      Hide();
    }, 64, Look.Link);
    var text = Label(box, MultiplayerSwitch.DecalNoticeText, 11, Muted, TextAlignmentOptions.TopLeft);
    text.enableWordWrapping = true;
    Height(text.gameObject, 44);
    Place();
    Plugin.Logger.LogInfo("Decals: multiplayer notice built");
  }

  /// <summary>Dev bridge: what it reads now.</summary>
  internal static string Describe() =>
    $"decal notice: setting {Plugin.Cfg.MultiplayerDecals.Value}, on {MultiplayerSwitch.DecalsOn}, decals recorded {Studio.DecalStore.Any}, screen '{_screen}', hidden by the player {_hidden}, showing {_root != null && !_root.WasCollected && _root.activeSelf}, last: {_told}";
}
