using System.Runtime.CompilerServices;

namespace DoW4Painter.Freehand;

/// <summary>
/// Freehand's undo steps for DoW4 Painter's shared history (Studio.History, Dec 26: one Ctrl+Z for paint, styles, decals,
/// Armoury pieces, and freehand strokes, text and stencils). Found by name, so either DLL works without the other: with
/// no owner, or while the owner passes (null), the brush undoes its own strokes as before.
/// </summary>
public static class SharedUndo
{
  public const int ApiVersion = 1;

  /// <summary>The shared history: takes undo (false) and redo (true) from the brush's keys and buttons and says what it
  /// did; null when it isn't on (no scheme being edited).</summary>
  public static Func<bool, string?>? Owner { get; set; }

  /// <summary>Number of the newest step; goes up with every stroke, stamp, fill or clear.</summary>
  public static long Pushed { get; private set; }

  /// <summary>Number of the step the next undo takes back, or the next redo puts back; 0 for none.</summary>
  public static long TopUndo => IdOf(Store.TopUndo);
  public static long TopRedo => IdOf(Store.TopRedo);

  /// <summary>A stamp or fill still waits for its layout: undo drops that first.</summary>
  public static bool Waiting => StampRecords.Awaited;

  static readonly ConditionalWeakTable<object, object> Ids = new();
  static bool _inner;

  static long IdOf(object? step) => step != null && Ids.TryGetValue(step, out var id) ? (long)id : 0;

  internal static void Added(object step) => Ids.Add(step, ++Pushed);

  /// <summary>One step of Freehand's own, back or forward.</summary>
  public static string Step(bool redo)
  {
    _inner = true;
    try
    {
      return redo ? Brush.Redo() : Brush.Undo();
    }
    finally
    {
      _inner = false;
    }
  }

  /// <summary>Another change came after an undo: Freehand's undone strokes can't come back.</summary>
  public static void DropRedo() => Store.DropRedo();

  /// <summary>The owner's turn, unless it is the one asking.</summary>
  internal static string? Take(bool redo)
  {
    if (_inner || Owner == null)
    {
      return null;
    }
    try
    {
      return Owner(redo);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: shared undo: " + e.Message);
      return null;
    }
  }
}
