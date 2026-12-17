using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Studio setups (Andreas, Dec 13: "a 'Copy Studio Setup Code' button ... basically anything in 'Diorama', 'Effects',
  /// 'Photo Studio', 'Adjust Light', 'Light', 'Pose', 'Camera', 'Parade'"). A setup is the diorama (parade copies,
  /// effects, camera, light preset, backdrop) plus the photo studio (background, your lights, the Painter's lights), the
  /// light sliders, the model's pose, its tilt and lift, and the anime look. Copy uploads it to dow4painter.com and puts
  /// its 5-character code on the clipboard (the game's scheme codes have 6); logged in, it shows in the site's Studio
  /// Room. Load reads a code (or a setup page's address) from the clipboard and puts it all back; units from another
  /// army fill the places with the army open now. A scheme code made after copying a setup carries the setup's code.
  /// </summary>
  internal static class Setup
  {
    internal sealed class LampPart
    {
      public bool Spot { get; set; }
      public float Turn { get; set; }
      public float Height { get; set; }
      public float Distance { get; set; }
      public float Strength { get; set; }
      public string Colour { get; set; } = "White";
    }

    internal sealed class PhotoPart
    {
      public string Background { get; set; } = "Scene";
      public bool PainterLightsOff { get; set; }
      public List<LampPart> Lamps { get; set; } = new();
    }

    internal sealed class AdjustPart
    {
      public float Brightness { get; set; }
      public float Saturation { get; set; }
      public float Warmth { get; set; }
      public float SunStrength { get; set; } = 1f;
      // Null: as the light has it.
      public float? SunHeight { get; set; }
      public float? SunTurn { get; set; }
    }

    internal sealed class PosePart
    {
      // Null: the Painter's default animation.
      public string? Label { get; set; }
      public double Time { get; set; }
      public bool Paused { get; set; }
      public float Speed { get; set; } = 1f;
    }

    internal sealed class CameraPart
    {
      public float Tilt { get; set; }
      public float Lift { get; set; }
      public float Speed { get; set; } = 2f;
    }

    internal sealed class LookPart
    {
      public bool Anime { get; set; }
      public bool Comic { get; set; }
      public bool Rim { get; set; }
      public bool WholePicture { get; set; }
    }

    internal sealed class Data
    {
      public int Version { get; set; } = 1;
      public Diorama.File Diorama { get; set; } = new();
      public PhotoPart Photo { get; set; } = new();
      public AdjustPart Adjust { get; set; } = new();
      public PosePart Pose { get; set; } = new();
      public CameraPart Camera { get; set; } = new();
      public LookPart Look { get; set; } = new();
    }

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    static readonly Regex CodePattern = new(@"(?:^|/)([A-Za-z0-9]{5})/?$");

    static bool _busy;

    /// <summary>The setup code copied last, and the scheme it was made with (a scheme code made next carries it).</summary>
    internal static string LastCode { get; private set; } = "";
    internal static string LastScheme { get; private set; } = "";

    /// <summary>A setup code a redeemed scheme carries: Load uses it when the clipboard has no code.</summary>
    internal static string Offered = "";

    // --- Capture ---

    internal static Data Capture()
    {
      var (label, time, paused) = Pose.Current();
      return new Data
      {
        Diorama = Diorama.Capture("Studio setup"),
        Photo = new PhotoPart
        {
          Background = PhotoStudio.BackgroundName,
          PainterLightsOff = PhotoStudio.PainterLightsOff,
          Lamps = PhotoStudio.Lamps.Select(l => new LampPart
          {
            Spot = l.Spot,
            Turn = l.Turn,
            Height = l.Height,
            Distance = l.Distance,
            Strength = l.Strength,
            Colour = PhotoStudio.Colours[Math.Clamp(l.Colour, 0, PhotoStudio.Colours.Length - 1)].Name,
          }).ToList(),
        },
        Adjust = new AdjustPart
        {
          Brightness = Lighting.Brightness,
          Saturation = Lighting.Saturation,
          Warmth = Lighting.Warmth,
          SunStrength = Lighting.SunStrength,
          SunHeight = float.IsNaN(Lighting.SunHeight) ? null : Lighting.SunHeight,
          SunTurn = float.IsNaN(Lighting.SunTurn) ? null : Lighting.SunTurn,
        },
        Pose = new PosePart { Label = label, Time = time, Paused = paused, Speed = Pose.Speed },
        Camera = new CameraPart { Tilt = Tilt.Pitch, Lift = Tilt.Lift, Speed = FreeCam.Speed },
        Look = new LookPart { Anime = Anime.Wanted, Comic = Anime.Comic, Rim = Anime.RimLight, WholePicture = Anime.WholePicture },
      };
    }

    internal static string ToJson(Data d) => JsonSerializer.Serialize(d, Json);

    /// <summary>What the site shows on the setup's page (it stores the setup as it is and reads only this).</summary>
    static Dictionary<string, object> Summary(Data d)
    {
      var names = Parade.Roster().GroupBy(e => e.Archetype).ToDictionary(g => g.Key, g => g.First().Name);
      var units = d.Diorama.Pieces.Where(p => p.Kind == "unit").ToList();
      return new Dictionary<string, object>
      {
        ["units"] = units.Select(p => names.TryGetValue(p.Archetype, out var n) && n != "" ? n : p.Archetype).Where(n => n != "").Distinct().Take(30).ToList(),
        ["copies"] = units.Count,
        ["effects"] = d.Diorama.Pieces.Count(p => p.Kind == "effect"),
        ["lights"] = d.Photo.Lamps.Count,
        ["light"] = d.Diorama.Light,
        ["background"] = d.Photo.Background,
        ["pose"] = d.Pose.Label ?? "",
        ["scheme"] = d.Diorama.Scheme,
        ["anime"] = d.Look.Anime,
      };
    }

    // --- Copy: upload, code on the clipboard ---

    internal static void Copy() => Copy(null, false);

    /// <summary>The last upload's answer, for the dev bridge ("CODE status" or "refused: why"; "" while none).</summary>
    internal static string LastAnswer { get; private set; } = "";

    /// <summary>Copy with a title of its own and, held, pending until a moderator approves it (the dev bridge's example
    /// setups for the Studio Room: Andreas approves them in wp-admin). A held upload leaves the clipboard and the code a
    /// scheme code carries alone.</summary>
    internal static void Copy(string? ownTitle, bool hold)
    {
      if (Painter == null || Scene == null)
      {
        StudioPanel.Say("Open the Painter first.");
        return;
      }
      if (_busy)
      {
        StudioPanel.Say("Still saving the last setup…");
        return;
      }
      var d = Capture();
      var json = ToJson(d);
      var summary = JsonSerializer.Serialize(Summary(d));
      var title = string.IsNullOrWhiteSpace(ownTitle) ? Title(d) : ownTitle.Trim();
      var picture = Picture();
      var key = DecalShare.Key;
      var scheme = Painter?.SelectedPreset?.SchemeData?.Identifier ?? "";
      _busy = true;
      LastAnswer = "";
      StudioPanel.Say("Saving the studio setup on dow4painter.com…");
      Task.Run(async () =>
      {
        try
        {
          var (code, url, message, status) = await SiteApi.PutSetup(title, json, summary, "", key, picture, hold).ConfigureAwait(false);
          Plugin.Logger.LogInfo($"Studio setup: {code ?? "refused"} ({json.Length / 1024} KB{(hold ? ", held" : "")}, status {status}, '{title}'): {message}");
          LastAnswer = code != null ? $"{code} {status} {url} '{title}'" : "refused: " + message;
          DecalShare.Post(() =>
          {
            _busy = false;
            if (code == null)
            {
              StudioPanel.Say("Setup not saved: " + message);
              return;
            }
            if (hold)
            {
              StudioPanel.Say($"Example setup {code} saved ({status}): it waits for a moderator.");
              return;
            }
            LastCode = code;
            LastScheme = scheme;
            StudioPanel.Say(Native.CopyText(code)
              ? $"Studio setup code {code} copied. Anyone loads it with Studio Room > Load setup code."
              : $"Studio setup code: {code} (the clipboard was busy).");
          });
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo("Studio setup: upload failed: " + e.Message);
          LastAnswer = "refused: " + e.Message;
          DecalShare.Post(() =>
          {
            _busy = false;
            StudioPanel.Say("Setup not saved: " + e.Message);
          });
        }
      });
    }

    static string Title(Data d)
    {
      var scheme = string.IsNullOrWhiteSpace(d.Diorama.Scheme) ? "Painter" : d.Diorama.Scheme.Trim();
      var copies = d.Diorama.Pieces.Count(p => p.Kind == "unit");
      var title = copies > 0 ? $"{scheme}: {copies} unit{(copies == 1 ? "" : "s")}" : $"{scheme} studio";
      return title.Length > 80 ? title[..80] : title.Length < 3 ? "Studio setup" : title;
    }

    /// <summary>The picture for the setup's page: the view without the UI, at most 1600 pixels wide, as JPEG.</summary>
    static byte[]? Picture()
    {
      byte[]? png;
      try
      {
        png = Studio.Photo.Png();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Studio setup: no picture: " + e.Message);
        return null;
      }
      if (png == null)
      {
        return null;
      }
      var src = new Texture2D(2, 2);
      try
      {
        if (!ImageConversion.LoadImage(src, png))
        {
          return null;
        }
        var scale = Mathf.Min(1f, 1600f / src.width);
        int w = Mathf.Max(1, (int)(src.width * scale)), h = Mathf.Max(1, (int)(src.height * scale));
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var before = RenderTexture.active;
        var small = new Texture2D(w, h, TextureFormat.RGB24, false);
        try
        {
          Graphics.Blit(src, rt);
          RenderTexture.active = rt;
          small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
          small.Apply();
          return ImageConversion.EncodeToJPG(small, 90).ToArray();
        }
        finally
        {
          RenderTexture.active = before;
          RenderTexture.ReleaseTemporary(rt);
          Object.Destroy(small);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Studio setup: picture not made: " + e.Message);
        return null;
      }
      finally
      {
        Object.Destroy(src);
      }
    }

    // --- Load: a code from the clipboard ---

    /// <summary>A setup code in the text (the code alone, or a setup page's address), or "".</summary>
    internal static string CodeIn(string text)
    {
      var m = CodePattern.Match(text.Trim());
      return m.Success ? m.Groups[1].Value : "";
    }

    internal static void LoadFromClipboard()
    {
      var code = CodeIn(Native.PasteText());
      if (code == "")
      {
        code = Offered;
      }
      if (code == "")
      {
        StudioPanel.Say("Copy a studio setup code first (5 letters and digits, from the site's Studio Room or a friend).");
        return;
      }
      Load(code);
    }

    internal static void Load(string code)
    {
      if (Painter == null || Model == null)
      {
        StudioPanel.Say("Open the Painter first.");
        return;
      }
      if (_busy || Parade.Busy)
      {
        StudioPanel.Say("Busy: wait for the last step to finish.");
        return;
      }
      _busy = true;
      StudioPanel.Say($"Loading studio setup {code}…");
      Task.Run(async () =>
      {
        try
        {
          var answer = await SiteApi.GetSetup(code).ConfigureAwait(false);
          DecalShare.Post(() =>
          {
            _busy = false;
            if (answer == null)
            {
              StudioPanel.Say($"No studio setup with the code {code}.");
              return;
            }
            Data? d;
            try
            {
              using var doc = JsonDocument.Parse(answer);
              d = doc.RootElement.TryGetProperty("setup", out var s) && s.ValueKind == JsonValueKind.Object ? s.Deserialize<Data>(Json) : null;
            }
            catch (Exception e)
            {
              StudioPanel.Say($"Studio setup {code} unreadable: {e.Message}");
              return;
            }
            if (d == null)
            {
              StudioPanel.Say($"Studio setup {code} is empty.");
              return;
            }
            Apply(d, code);
          });
        }
        catch (Exception e)
        {
          DecalShare.Post(() =>
          {
            _busy = false;
            StudioPanel.Say($"Couldn't load {code}: {e.Message}");
          });
        }
      });
    }

    /// <summary>A setup put back (also the dev bridge's setupapply).</summary>
    internal static void Apply(Data d, string name)
    {
      if (Painter == null || Model == null || Parade.Busy)
      {
        return;
      }
      Driver.Instance?.StartCoroutine(Run(d, name));
    }

    static IEnumerator Run(Data d, string name)
    {
      var f = d.Diorama ?? new Diorama.File();
      f.Pieces ??= new();
      f.Name = name;
      var here = Parade.Army(Parade.Archetype);
      var units = f.Pieces.Where(p => p.Kind == "unit").ToList();
      // Another army's units: the army open now fills their places.
      var asLayout = units.Any(p => p.Archetype == "" || Parade.Army(p.Archetype) != here);
      yield return Parade.LoadRun(f, asLayout);

      if (d.Camera is { } c)
      {
        Tilt.SetPitch(c.Tilt);
        Tilt.SetLift(c.Lift);
        FreeCam.Speed = Mathf.Clamp(c.Speed, 0.25f, 40f);
      }

      if (d.Adjust is { } a)
      {
        Lighting.Brightness = Mathf.Clamp(a.Brightness, -2f, 2f);
        Lighting.Saturation = Mathf.Clamp(a.Saturation, -50f, 50f);
        Lighting.Warmth = Mathf.Clamp(a.Warmth, -40f, 40f);
        Lighting.SunStrength = Mathf.Clamp(a.SunStrength, 0.25f, 4f);
        Lighting.SunHeight = a.SunHeight ?? float.NaN;
        Lighting.SunTurn = a.SunTurn ?? float.NaN;
        Lighting.Adjusted(true);
      }

      if (d.Photo is { } photo)
      {
        PhotoStudio.UseBackground(photo.Background);
        PhotoStudio.ClearLamps();
        foreach (var l in (photo.Lamps ?? new()).Take(4))
        {
          PhotoStudio.Add(l.Spot);
          if (PhotoStudio.Picked is not { } lamp)
          {
            continue;
          }
          lamp.Turn = l.Turn;
          lamp.Height = Mathf.Clamp(l.Height, -10f, 90f);
          lamp.Distance = Mathf.Clamp(l.Distance, 0.5f, 15f);
          lamp.Strength = Mathf.Clamp(l.Strength, 0.01f, 2f);
          lamp.Colour = Math.Max(0, Array.FindIndex(PhotoStudio.Colours, x => x.Name.Equals(l.Colour, StringComparison.OrdinalIgnoreCase)));
          PhotoStudio.Adjusted();
        }
        PhotoStudio.SetPainterLights(photo.PainterLightsOff);
      }

      if (d.Look is { } look)
      {
        if (look.Anime != Anime.Wanted)
        {
          Anime.Toggle();
        }
        if (look.Comic != Anime.Comic)
        {
          Anime.ToggleComic();
        }
        if (look.Rim != Anime.RimLight)
        {
          Anime.ToggleRim();
        }
        if (look.WholePicture != Anime.WholePicture)
        {
          Anime.ToggleScope();
        }
      }

      if (d.Pose is { } p)
      {
        if (p.Label != null)
        {
          yield return Pose.Hold(p.Label, p.Time);
          Pose.SetPaused(p.Paused);
        }
        if (p.Speed > 0 && Mathf.Abs(Pose.Speed - p.Speed) > 0.01f)
        {
          Pose.ChangeSpeed(p.Speed / Pose.Speed);
        }
      }
      StudioPanel.Say($"Studio setup {name} loaded" + (units.Count > 0 ? $" ({units.Count} unit copies in it)." : "."));
    }

    /// <summary>A new scheme code: a setup copied for this scheme goes with it (extras kind "studio").</summary>
    internal static string? ExtrasFor(string schemeId) =>
      LastCode != "" && LastScheme == schemeId ? "{\"setup\":" + JsonSerializer.Serialize(LastCode) + "}" : null;
  }
}
