using System.Collections;
using System.Reflection;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Saved dioramas (Andreas, Dec 8: "you don't want to lose all the animation picks, the background, the VFX, the
  /// animation loops ... a standard parade layout ... re-using it across multiple sessions ... default layouts"). A file
  /// holds every piece of the parade (unit, variant, animation, time, playing or still, speed; effects), where it stands,
  /// the camera, the light and the backdrop. Places are kept relative to the camera's direction, so a layout fits any
  /// stage. Load puts the same units back (in the army and scheme open now); Fill layout fills the places with the
  /// army open now (heroes, infantry, vehicles each in theirs). Files: BepInEx/config/DoW4Painter/dioramas; built-in
  /// layouts ship with the mod (Resources/dioramas).
  /// </summary>
  internal static class Diorama
  {
    internal sealed class Piece
    {
      public string Kind { get; set; } = "unit";
      public string Role { get; set; } = "";
      public string Archetype { get; set; } = "";
      public string SubModel { get; set; } = "";
      public string Unit { get; set; } = "";
      public string? Pose { get; set; }
      public double Time { get; set; }
      public bool Playing { get; set; } = true;
      public float Speed { get; set; } = 1f;
      public float[] Place { get; set; } = { 0, 0, 0 };
      public float Turn { get; set; }
      public float Size { get; set; } = 2f;
      public string EffectKey { get; set; } = "";
    }

    internal sealed class File
    {
      public int Version { get; set; } = 1;
      public string Name { get; set; } = "";
      public string Scheme { get; set; } = "";
      public string Backdrop { get; set; } = "";
      public string Light { get; set; } = "Painter";
      public bool ModelHidden { get; set; }
      public bool EffectsFrozen { get; set; }
      public float[]? Camera { get; set; }
      public float[]? LookAt { get; set; }
      public List<Piece> Pieces { get; set; } = new();
    }

    static readonly string Dir = Path.Combine(Paths.ConfigPath, "DoW4Painter", "dioramas");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    static List<(string Name, bool BuiltIn, File Data)>? _list;
    static int _index;

    static List<(string Name, bool BuiltIn, File Data)> List
    {
      get
      {
        if (_list != null)
        {
          return _list;
        }
        _list = new();
        var asm = Assembly.GetExecutingAssembly();
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith("dioramas/")).OrderBy(n => n))
        {
          try
          {
            using var s = asm.GetManifestResourceStream(res)!;
            var f = JsonSerializer.Deserialize<File>(s, Json);
            if (f != null)
            {
              _list.Add(("Layout: " + f.Name, true, f));
            }
          }
          catch (Exception e)
          {
            Plugin.Logger.LogInfo($"Diorama: {res}: {e.Message}");
          }
        }
        if (Directory.Exists(Dir))
        {
          foreach (var path in Directory.GetFiles(Dir, "*.json").OrderByDescending(System.IO.File.GetLastWriteTimeUtc))
          {
            try
            {
              var f = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(path), Json);
              if (f != null)
              {
                _list.Add((f.Name, false, f));
              }
            }
            catch (Exception e)
            {
              Plugin.Logger.LogInfo($"Diorama: {Path.GetFileName(path)}: {e.Message}");
            }
          }
        }
        return _list;
      }
    }

    internal static string Current => List.Count == 0 ? "None saved" : List[Math.Clamp(_index, 0, List.Count - 1)].Name;

    internal static void Next(int by)
    {
      if (List.Count > 0)
      {
        _index = (_index + by + List.Count) % List.Count;
      }
    }

    // --- The camera's frame: right, up and away from the camera, so places fit any stage and direction ---

    static (Vector3 Right, Vector3 Back) Frame(Vector3 toCam)
    {
      var back = -toCam;
      back.y = 0;
      back = back.sqrMagnitude < 0.01f ? Vector3.forward : back.normalized;
      return (Vector3.Cross(Vector3.up, -back).normalized, back);
    }

    static float[] Local(Vector3 world, Vector3 origin, Vector3 toCam)
    {
      var (right, back) = Frame(toCam);
      var d = world - origin;
      return new[] { Vector3.Dot(d, right), d.y, Vector3.Dot(d, back) };
    }

    static Vector3 World(float[] local, Vector3 origin, Vector3 toCam)
    {
      var (right, back) = Frame(toCam);
      return origin + right * local[0] + Vector3.up * local[1] + back * local[2];
    }

    static float FacingCamera(Vector3 toCam) => Quaternion.LookRotation(new Vector3(toCam.x, 0, toCam.z).sqrMagnitude < 0.01f ? Vector3.back : new Vector3(toCam.x, 0, toCam.z)).eulerAngles.y;

    // --- Saving ---

    /// <summary>The diorama saved when the Painter closes with copies or effects in it (loaded like any other).</summary>
    internal const string AutosaveName = "Autosave (Painter closed)";

    internal static void Save() => Save(null);

    /// <summary>The parade, camera, light and backdrop now as a diorama (also a studio setup's part).</summary>
    internal static File Capture(string? name)
    {
      var (origin, toCam) = Parade.Frame();
      var title = Painter?.SelectedPreset?.SchemeData?.Title ?? "Diorama";
      var f = new File
      {
        Name = name ?? $"{title} {DateTime.Now:yyyy-MM-dd HH-mm}",
        Scheme = title,
        Backdrop = Plugin.Cfg.Backdrop.Value,
        Light = Lighting.Current,
        ModelHidden = Parade.ModelHidden,
        EffectsFrozen = Parade.EffectsFrozen,
        Pieces = Parade.Pieces(origin, toCam, FacingCamera(toCam)),
      };
      if (Cam is { } cam)
      {
        f.Camera = Local(cam.transform.position, origin, toCam);
        f.LookAt = Local(cam.transform.position + cam.transform.forward * 10f, origin, toCam);
      }
      return f;
    }

    internal static bool Save(string? name)
    {
      var f = Capture(name);
      if (f.Pieces.Count == 0)
      {
        StudioPanel.Say("Add copies or effects first, then save the diorama.");
        return false;
      }
      Directory.CreateDirectory(Dir);
      var bad = Path.GetInvalidFileNameChars();
      var file = Path.Combine(Dir, new string(f.Name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()) + ".json");
      System.IO.File.WriteAllText(file, JsonSerializer.Serialize(f, Json));
      _list = null;
      _index = List.FindIndex(x => !x.BuiltIn && x.Name == f.Name);
      StudioPanel.Say($"Saved \"{f.Name}\" ({f.Pieces.Count} pieces)");
      return true;
    }

    internal static void Delete()
    {
      if (List.Count == 0)
      {
        return;
      }
      var (name, builtIn, _) = List[Math.Clamp(_index, 0, List.Count - 1)];
      if (builtIn)
      {
        StudioPanel.Say("Built-in layouts stay.");
        return;
      }
      foreach (var path in Directory.GetFiles(Dir, "*.json"))
      {
        try
        {
          if (JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(path), Json)?.Name == name)
          {
            System.IO.File.Delete(path);
          }
        }
        catch (Exception)
        {
          // An unreadable file stays where it is.
        }
      }
      _list = null;
      _index = Math.Max(0, _index - 1);
      StudioPanel.Say($"Deleted \"{name}\"");
    }

    // --- Loading ---

    /// <summary>A saved diorama or built-in layout by its name ("Parade line" or "Layout: Parade line").</summary>
    internal static File? Find(string name) =>
      List.FirstOrDefault(e => e.Data.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Data;

    internal static void Load(bool asLayout)
    {
      if (List.Count == 0 || Parade.Busy || Painter == null || Model == null)
      {
        return;
      }
      var f = List[Math.Clamp(_index, 0, List.Count - 1)].Data;
      Driver.Instance?.StartCoroutine(Parade.LoadRun(f, asLayout || f.Pieces.Any(p => p.Kind == "unit" && p.Archetype == "")));
    }

    internal static (Vector3 Camera, Vector3 LookAt)? CameraOf(File f, Vector3 origin, Vector3 toCam) =>
      f.Camera is { Length: 3 } c && f.LookAt is { Length: 3 } l ? (World(c, origin, toCam), World(l, origin, toCam)) : null;

    internal static Vector3 WorldOf(Piece p, Vector3 origin, Vector3 toCam) => World(p.Place, origin, toCam);

    internal static float TurnOf(Piece p, Vector3 toCam) => FacingCamera(toCam) + p.Turn;

    internal static float[] LocalOf(Vector3 world, Vector3 origin, Vector3 toCam) => Local(world, origin, toCam);

    /// <summary>A hero (named character): the game's ids for them carry "uniq".</summary>
    internal static bool IsHero(string archetype, string subModel) => subModel.Contains("uniq", StringComparison.OrdinalIgnoreCase) || archetype.Contains("uniq", StringComparison.OrdinalIgnoreCase);
  }

  internal static partial class Parade
  {
    /// <summary>The parade's frame: its origin and the direction to the camera (from the model and the camera now when
    /// there's no parade yet).</summary>
    internal static (Vector3 Origin, Vector3 ToCam) Frame()
    {
      if (Statues.Count > 0)
      {
        return (_origin, _toCam);
      }
      var origin = Model?.position ?? Vector3.zero;
      var cam = Cam;
      var toCam = cam == null ? Vector3.back : cam.transform.position - origin;
      toCam.y = 0;
      return (origin, toCam.sqrMagnitude < 0.01f ? Vector3.back : toCam.normalized);
    }

    internal static List<Diorama.Piece> Pieces(Vector3 origin, Vector3 toCam, float facing) =>
      Statues.Where(s => !s.Preview).Select(s => new Diorama.Piece
      {
        Kind = s.IsEffect ? "effect" : "unit",
        Role = s.IsEffect ? "" : Diorama.IsHero(s.Archetype, s.SubModel) ? "hero" : s.Size > 4.5f ? "vehicle" : "infantry",
        Archetype = s.Archetype,
        SubModel = s.SubModel,
        Unit = s.Unit,
        Pose = s.Pose,
        Time = s.Animator != null ? s.Time : s.PoseTime,
        Playing = s.Playing,
        Speed = s.Speed,
        Place = Diorama.LocalOf(s.Root.transform.position, origin, toCam),
        Turn = Mathf.DeltaAngle(facing, s.Root.transform.eulerAngles.y),
        Size = s.Size,
        EffectKey = s.EffectKey,
      }).ToList();

    /// <summary>Builds a saved diorama: the same units (Load), or the army open now in its places (Fill layout).</summary>
    internal static IEnumerator LoadRun(Diorama.File f, bool asLayout)
    {
      Begin(asLayout ? "Filling the layout…" : "Loading the diorama…");
      var placed = 0;
      var skipped = 0;
      try
      {
        Clear();
        var (origin, toCam) = Frame();
        _origin = origin;
        _toCam = toCam;
        Lighting.Apply(string.IsNullOrEmpty(f.Light) ? "Painter" : f.Light);
        var units = f.Pieces.Where(p => p.Kind == "unit").ToList();
        if (!asLayout)
        {
          foreach (var p in units)
          {
            if (_cancel)
            {
              yield break;
            }
            if (Army(p.Archetype) != Army(CurrentArchetype))
            {
              skipped++;
              continue;
            }
            Activity = $"Loading the diorama: {placed + 1} of {units.Count}…";
            yield return GoTo(p.Archetype, p.SubModel);
            if (CurrentArchetype != p.Archetype || Painter?.SelectedSubModel != p.SubModel)
            {
              skipped++;
              continue;
            }
            var before = Statues.Count;
            yield return Put(p, p.Pose, origin, toCam);
            placed += Statues.Count - before;
          }
        }
        else
        {
          // Only the units the places need, picked from the Painter's list (Andreas, Dec 8: walking the army loaded the
          // Thunderhawk and the Drop Pod on the way).
          var cast = Cast(units);
          foreach (var (slot, unit) in cast)
          {
            if (_cancel)
            {
              yield break;
            }
            Activity = $"Filling the layout: {placed + 1} of {cast.Count}…";
            yield return GoTo(unit.Archetype, null);
            if (CurrentArchetype != unit.Archetype)
            {
              continue;
            }
            yield return Studio.Pose.EnsureLoaded();
            var before = Statues.Count;
            yield return Put(slot, slot.Pose, origin, toCam);
            placed += Statues.Count - before;
          }
          skipped = units.Count - placed;
        }
        foreach (var p in f.Pieces.Where(x => x.Kind == "effect"))
        {
          Effects.PlaceAt(p.EffectKey, Diorama.WorldOf(p, origin, toCam), Diorama.TurnOf(p, toCam), p.Playing);
        }
        Studio.Pose.Default();
        ShowModel(!(f.ModelHidden || asLayout));
        if (f.EffectsFrozen != _effectsFrozen)
        {
          FreezeEffects();
        }
        if (Diorama.CameraOf(f, origin, toCam) is { } view)
        {
          if (asLayout)
          {
            // The layout's side and angle, backed off until the army fits (layouts don't know its size).
            var d = view.Camera - view.LookAt;
            var elevation = Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            // Framed for a picture (UI off): most of the width, and high enough to clear the stage's trees.
            FreeCam.Fit(Mathf.Clamp(elevation, 18f, 85f), view.Camera, 0.8f);
          }
          else
          {
            FreeCam.Start(view.Camera, Quaternion.LookRotation(view.LookAt - view.Camera, Vector3.up));
          }
        }
      }
      finally
      {
        var backdrop = !string.IsNullOrEmpty(f.Backdrop) && f.Backdrop != Plugin.Cfg.Backdrop.Value ? $" It was made on {f.Backdrop} (Scene, then restart)." : "";
        End($"{(asLayout ? "Filled" : "Loaded")} \"{f.Name}\": {placed} copies" + (skipped > 0 ? $", {skipped} {(asLayout ? "places left empty" : "from another army or not found")}" : "") + "." + backdrop);
      }
    }

    /// <summary>The Painter's framing distance past which a unit counts as a vehicle (infantry and heroes 16, walkers
    /// 32, tanks about 50).</summary>
    const float VehicleDistance = 24f;

    /// <summary>A unit's kind in a layout, from the Painter's list: hero, vehicle, infantry, or "" for none (structures:
    /// the Thunderhawk, the Drop Pod).</summary>
    internal static string RoleOf(Entry e) =>
      e.Structure ? ""
      : Diorama.IsHero(e.Archetype, e.Shown) ? "hero"
      : e.Distance > VehicleDistance ? "vehicle" : "infantry";

    /// <summary>Which unit takes each place of a layout: heroes, vehicles and infantry in the Painter's order, each unit
    /// once; hero places left over go to infantry not used yet.</summary>
    static List<(Diorama.Piece Place, Entry Unit)> Cast(List<Diorama.Piece> places)
    {
      var pools = Roster().GroupBy(RoleOf).ToDictionary(g => g.Key, g => new Queue<Entry>(g));
      var cast = new List<(Diorama.Piece Place, Entry Unit)>();
      foreach (var p in places)
      {
        if (pools.TryGetValue(p.Role, out var pool) && pool.Count > 0)
        {
          cast.Add((p, pool.Dequeue()));
        }
      }
      foreach (var p in places.Where(p => p.Role == "hero" && cast.All(c => c.Place != p)))
      {
        if (pools.TryGetValue("infantry", out var pool) && pool.Count > 0)
        {
          cast.Add((p, pool.Dequeue()));
        }
      }
      return cast;
    }

    /// <summary>The model on show, in the piece's animation, copied to the piece's place.</summary>
    static IEnumerator Put(Diorama.Piece p, string? pose, Vector3 origin, Vector3 toCam)
    {
      if (pose != null)
      {
        yield return Studio.Pose.Hold(pose, p.Time);
      }
      else
      {
        Studio.Pose.Default();
      }
      yield return null;
      var s = Take();
      if (s == null)
      {
        yield break;
      }
      s.Root.transform.SetPositionAndRotation(Diorama.WorldOf(p, origin, toCam), Quaternion.Euler(0, Diorama.TurnOf(p, toCam), 0));
      s.Placed = true;
      s.Playing = p.Playing;
      s.Speed = p.Speed;
      s.Time = p.Time;
      Statues.Add(s);
    }
  }
}
