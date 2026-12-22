using UnityEngine.InputSystem;

namespace DoW4Painter.Freehand;

/// <summary>
/// Brush size, opacity and hardness from stylus or mouse side buttons (DblArchangel, Discord Dec 21: Ctrl + a pen
/// button for size, Alt + for opacity, Shift + for hardness, a third button back to the start values).
/// - Buttons: the mouse's side and middle buttons (Windows virtual keys: Back = XButton1, Forward = XButton2, Middle) and
///   the pen's barrel buttons and eraser end as Unity's Input System sees them (Pen.current: Pen1 to Pen4, Eraser).
///   Tablet drivers often send a barrel button as a mouse button, so both kinds are read.
/// - Up / Down: with Ctrl the size (x1.25, as ] and [), with Alt the opacity (+-10%), with Shift the hardness (+-10%).
///   Without a modifier they do nothing (the buttons stay the game's).
/// - Reset: with Ctrl the size, Alt the opacity, Shift the hardness, alone all three go back to the [Brush] start values.
/// - [Pen] LogButtons: every press of these buttons while the brush is on goes to the log once (button, modifiers),
///   so a player can tell which name their button has. At most 60 lines a session.
/// </summary>
internal static class PenKeys
{
  internal enum Act { Up, Down, Reset }

  static readonly Dictionary<string, bool> Was = new();
  static int _logged;
  static bool _penSaid;
  internal static string Last = "";

  /// <summary>The names a binding may use, with how each is read.</summary>
  static bool Held(string name)
  {
    switch (name)
    {
      case "back":
        return Native.KeyHeld(0x05);
      case "forward":
        return Native.KeyHeld(0x06);
      case "middle":
        return Native.KeyHeld(0x04);
      case "right":
        return Native.KeyHeld(0x02);
    }
    try
    {
      var pen = Pen.current;
      if (pen == null)
      {
        return false;
      }
      return name switch
      {
        "pen1" => pen.firstBarrelButton?.isPressed ?? false,
        "pen2" => pen.secondBarrelButton?.isPressed ?? false,
        "pen3" => pen.thirdBarrelButton?.isPressed ?? false,
        "pen4" => pen.fourthBarrelButton?.isPressed ?? false,
        "eraser" => pen.eraser?.isPressed ?? false,
        _ => false,
      };
    }
    catch (Exception)
    {
      return false;
    }
  }

  static readonly string[] All = { "back", "forward", "middle", "right", "pen1", "pen2", "pen3", "pen4", "eraser" };

  static List<string> Names(string cfg) => cfg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(s => s.ToLowerInvariant()).Where(s => All.Contains(s)).ToList();

  static bool Pressed(string name)
  {
    var held = Held(name);
    Was.TryGetValue(name, out var was);
    Was[name] = held;
    return held && !was;
  }

  /// <summary>Every frame while the brush is on and the keys are free (Brush.Keys).</summary>
  internal static void Tick(bool ctrl)
  {
    var alt = Native.KeyHeld(0x12);
    var shift = Native.KeyHeld(0x10);
    if (!_penSaid)
    {
      _penSaid = true;
      string pen;
      try
      {
        pen = Pen.current is { } p ? $"'{p.displayName}' ({p.layout})" : "none";
      }
      catch (Exception e)
      {
        pen = "unreadable: " + e.GetType().Name;
      }
      Plugin.Logger.LogInfo($"Pen keys: pen device {pen}; Up = {Plugin.Cfg.PenUp.Value}, Down = {Plugin.Cfg.PenDown.Value}, Reset = {Plugin.Cfg.PenReset.Value}");
    }
    var up = Names(Plugin.Cfg.PenUp.Value);
    var down = Names(Plugin.Cfg.PenDown.Value);
    var reset = Names(Plugin.Cfg.PenReset.Value);
    foreach (var name in All)
    {
      if (!Pressed(name))
      {
        continue;
      }
      var mods = (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "");
      var act = up.Contains(name) ? Act.Up : down.Contains(name) ? Act.Down : reset.Contains(name) ? Act.Reset : (Act?)null;
      var did = act is { } a ? Do(a, ctrl, alt, shift) : "not bound";
      if (act != null && (ctrl || alt || shift || act == Act.Reset))
      {
        // The brush bar's status line says what the button did.
        Brush.LastStamp = "pen button: " + did;
      }
      if (Plugin.Cfg.PenLog.Value && _logged < 60)
      {
        _logged++;
        Plugin.Logger.LogInfo($"Pen keys: button '{name}' pressed with {(mods == "" ? "no modifier" : mods.TrimEnd('+'))}: {did}");
      }
    }
  }

  /// <summary>One press of a bound button (also the dev bridge's "penkey").</summary>
  internal static string Do(Act act, bool ctrl, bool alt, bool shift)
  {
    if (act == Act.Reset)
    {
      var any = ctrl || alt || shift;
      if (ctrl || !any)
      {
        Brush.Size = Plugin.Cfg.Size.Value;
      }
      if (alt || !any)
      {
        Brush.Opacity = Math.Clamp(Plugin.Cfg.Opacity.Value, 0.05f, 1f);
      }
      if (shift || !any)
      {
        Brush.Hardness = Math.Clamp(Plugin.Cfg.Hardness.Value, 0f, 1f);
      }
      return Last = $"reset: size {Brush.Size:0} px, opacity {Brush.Opacity * 100:0}%, hardness {Brush.Hardness * 100:0}%";
    }
    var sign = act == Act.Up ? 1 : -1;
    if (ctrl)
    {
      Brush.Size = sign > 0 ? MathF.Min(400f, Brush.Size * 1.25f) : MathF.Max(1f, Brush.Size / 1.25f);
      return Last = $"size {Brush.Size:0} px";
    }
    if (alt)
    {
      Brush.Opacity = Math.Clamp(MathF.Round(Brush.Opacity + 0.1f * sign, 2), 0.05f, 1f);
      return Last = $"opacity {Brush.Opacity * 100:0}%";
    }
    if (shift)
    {
      Brush.Hardness = Math.Clamp(MathF.Round(Brush.Hardness + 0.1f * sign, 2), 0f, 1f);
      return Last = $"hardness {Brush.Hardness * 100:0}%";
    }
    return "no modifier: left to the game";
  }
}
