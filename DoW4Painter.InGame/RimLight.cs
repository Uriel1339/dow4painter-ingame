using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The game's rim light on units (the glow along their edges that makes them look lit from behind): the global shader
/// value _Model_FakeRimLight_Intensity (10 in a skirmish, Dec 13), scaled by the setting [Battle] RimLight (1 = the
/// game's, 0 = off, up to 2). Andreas, Dec 13: copy the functionality of the Rim Light Tweaker mod (Nexus 30) into
/// ours; written from its description, not its code. Twice a second the value is read: a value the game set (anything
/// but what we wrote) is the game's own, and its scaled value goes in. A setting change applies at once.
/// </summary>
internal static class RimLight
{
  static readonly int Id = Shader.PropertyToID("_Model_FakeRimLight_Intensity");
  static float _game = float.NaN;
  static float _written = float.NaN;
  static float _next;
  static bool _hooked;

  internal static void Tick()
  {
    if (!_hooked)
    {
      _hooked = true;
      Plugin.Cfg.RimLight.SettingChanged += (_, _) => _next = 0;
    }
    if (Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.5f;
    var now = Shader.GetGlobalFloat(Id);
    if (float.IsNaN(_written) || Mathf.Abs(now - _written) > 1e-4f)
    {
      // The game set it (a battle started, its settings changed): that is the game's value.
      if (float.IsNaN(_game) || Mathf.Abs(now - _game) > 1e-4f)
      {
        Plugin.Logger.LogInfo($"Rim light: the game's value {now}, the setting {Plugin.Cfg.RimLight.Value:0.00}");
      }
      _game = now;
    }
    var want = _game * Mathf.Clamp(Plugin.Cfg.RimLight.Value, 0f, 2f);
    if (Mathf.Abs(now - want) > 1e-4f)
    {
      Shader.SetGlobalFloat(Id, want);
    }
    _written = want;
  }

  internal static string Describe() => $"rim light: game {_game}, written {_written}, now {Shader.GetGlobalFloat(Id)}, setting {Plugin.Cfg.RimLight.Value}";
}
