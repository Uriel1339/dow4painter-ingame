using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Parade: frozen copies ("statues") of the model on show, in its pose and scheme, lined up next to it. Switch unit,
  /// scheme or pose and add more; Every unit / Variants add one of each. Arrange mode: click a copy to pick it, drag it to
  /// move it, Ctrl+drag to turn it; Replace puts the model on show (unit, pose, scheme) in its place. Repaint redoes every
  /// copy in the scheme on show (the Painter loads each copy's unit in turn). Copies own their textures (the Painter
  /// reuses its baked textures for the next unit, which twisted the earlier copies).
  /// </summary>
  internal static partial class Parade
  {
    sealed class Statue
    {
      public GameObject Root = null!;
      public float Size;
      public readonly List<Object> Owned = new();
      /// <summary>The Armoury's meshes the copy draws as they are (ArmouryParade.Keep), given back when it goes.</summary>
      public readonly List<Mesh> Kept = new();
      public string Archetype = "";
      public string SubModel = "";
      public string Unit = "";
      public string? Pose;
      public double PoseTime;
      public bool Placed;
      public long Bytes;
      // A live copy (StudioLive.cs): its own animator, clip and clock.
      public KingArt.Animations.WrappedAnimator? Animator;
      public AnimationClip? Clip;
      public List<Studio.Pose.Anim> Clips = new();
      public int ClipIndex = -1;
      public double Time;
      public bool Playing;
      public float Speed = 1f;
      // An effect (StudioEffects.cs): placed by hand, never arranged or repainted.
      public bool IsEffect;
      public string EffectKey = "";
      // An effect on preview (Effects.TogglePreview): not saved with a diorama, gone when the next one shows.
      public bool Preview;
    }

    static readonly List<Statue> Statues = new();

    /// <summary>The copies standing in the parade (effects left out), for Anime's model boxes.</summary>
    internal static IEnumerable<GameObject> Roots() =>
      Statues.Where(s => !s.IsEffect && s.Root != null && !s.Root.WasCollected && s.Root.activeInHierarchy).Select(s => s.Root).ToList();
    static GameObject? _holder;
    static Vector3 _origin;
    static Vector3 _toCam = Vector3.back;
    static Statue? _selected;
    internal static string Formation = "Line";
    internal static readonly string[] Formations = { "Line", "Wedge", "Block" };
    internal static bool Busy { get; private set; }
    internal static bool Arranging { get; private set; }
    internal static bool ModelHidden { get; private set; }
    internal static int Count => Statues.Count;
    internal static string Selected => _selected == null ? "" : _selected.Unit + (_selected.Pose != null ? " · " + _selected.Pose.Split(" · ").Last() : "");
    const int MaxStatues = 24;
    const int MaxTexture = 2048;

    /// <summary>The middle of the parade and how far it reaches (for the battlefield view); null without a parade.</summary>
    internal static (Vector3 Center, float Reach)? Extent()
    {
      if (Statues.Count == 0)
      {
        return null;
      }
      var b = new Bounds(_origin, Vector3.one);
      foreach (var s in Statues)
      {
        b.Encapsulate(s.Root.transform.position);
      }
      return (b.center, Mathf.Max(b.size.x, b.size.z));
    }

    static Transform Holder()
    {
      if (_holder == null || _holder.WasCollected)
      {
        _holder = new GameObject("DoW4Painter_Parade");
        Object.DontDestroyOnLoad(_holder);
      }
      return _holder.transform;
    }

    /// <summary>The graphics memory the copies' textures take, in MB.</summary>
    internal static long MemoryMb => Statues.Sum(s => s.Bytes) / (1024 * 1024);

    /// <summary>Over the graphics memory budget (Studio.ParadeMemoryMB; 0: a quarter of the card's memory, at least 1.5 GB).</summary>
    static bool OverBudget()
    {
      var budget = Plugin.Cfg.ParadeMemoryMb.Value;
      if (budget <= 0)
      {
        budget = Math.Max(1536, SystemInfo.graphicsMemorySize / 4);
      }
      return MemoryMb >= budget;
    }

    static long TextureBytes(Texture t)
    {
      try
      {
        var format = t.graphicsFormat;
        long top = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.ComputeMipmapSize(t.width, t.height, format);
        return t.mipmapCount > 1 ? top * 4 / 3 : top;
      }
      catch (Exception)
      {
        return (long)t.width * t.height * 4;
      }
    }

    /// <summary>Everything the parade's copies cover; null without a parade.</summary>
    internal static Bounds? Bounds()
    {
      Bounds? all = null;
      // Effects stay out: their particle bounds can be huge (a framing 200 m out).
      foreach (var s in Statues.Where(x => !x.IsEffect))
      {
        foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
        {
          var b = c.Cast<Renderer>().bounds;
          if (all is { } a)
          {
            a.Encapsulate(b);
            all = a;
          }
          else
          {
            all = b;
          }
        }
      }
      return all;
    }

    /// <summary>The model went to another stage (buildings stand apart): the parade goes along.</summary>
    internal static void Shift(Vector3 d)
    {
      _origin += d;
      if (_holder != null && !_holder.WasCollected)
      {
        _holder.transform.position += d;
      }
    }

    internal static string Describe() => string.Join("\n", Statues.Select(s => $"{s.Unit} [{s.Archetype} / {s.SubModel}] pose {s.Pose ?? "default"} at {s.Root.transform.position} size {s.Size:0.0} parts {s.Root.transform.childCount}"
      + (ArmouryOf(s) is { Length: > 0 } pieces ? $" Armoury [{pieces}]" : "")));

    /// <summary>Dev: the Armoury pieces a copy draws, with the meshes it keeps ("kept 3").</summary>
    static string ArmouryOf(Statue s)
    {
      if (s.Root == null || s.Root.WasCollected)
      {
        return "";
      }
      var names = new List<string>();
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
      {
        var r = c.Cast<Renderer>();
        var n = r.gameObject.name.Replace("(Clone)", "");
        if (n.StartsWith("Armoury_", StringComparison.Ordinal) && r.enabled)
        {
          var mesh = r.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>().sharedMesh;
          names.Add(n.Substring("Armoury_".Length) + (mesh == null || mesh.WasCollected ? " (no mesh)" : ""));
        }
      }
      return names.Count == 0 ? "" : string.Join(", ", names) + $"; kept {s.Kept.Count}";
    }

    internal static void AddCopy()
    {
      if (Statues.Count >= MaxStatues || OverBudget())
      {
        if (Statues.Count < MaxStatues)
        {
          StudioPanel.Say($"The parade uses {MemoryMb} MB of graphics memory, its limit (Studio.ParadeMemoryMB). Remove a copy first.");
          return;
        }
        StudioPanel.Say($"The parade is full ({MaxStatues}).");
        return;
      }
      var s = Take();
      if (s == null)
      {
        return;
      }
      if (Statues.Count == 0)
      {
        _origin = Model!.position;
        var cam = Cam;
        var toCam = cam == null ? Vector3.back : cam.transform.position - _origin;
        toCam.y = 0;
        _toCam = toCam.sqrMagnitude < 0.01f ? Vector3.back : toCam.normalized;
      }
      Statues.Add(s);
      Arrange(false);
      StudioPanel.Say($"Parade: {Statues.Count} copies ({MemoryMb} MB of graphics memory)");
    }

    /// <summary>A statue of the model on show, with what it is (unit, variant, pose) for Repaint and Replace.</summary>
    static Statue? Take()
    {
      var model = Model;
      if (model == null)
      {
        StudioPanel.Say("No model on show.");
        return null;
      }
      var s = TakeLive(model) ?? Snapshot(model);
      if (s == null)
      {
        StudioPanel.Say("Nothing to copy on this model.");
        return null;
      }
      var (pose, time, _) = Studio.Pose.Current();
      s.Archetype = Scene?._archetype?.Identifier ?? "";
      s.SubModel = Painter?.SelectedSubModel ?? "";
      s.Unit = model.name.Replace("(Clone)", "");
      s.Pose = pose;
      s.PoseTime = time;
      return s;
    }

    static void Destroy(Statue s)
    {
      try
      {
        s.Animator?.Dispose();
      }
      catch (Exception)
      {
        // Already gone with its object.
      }
      s.Animator = null;
      foreach (var o in s.Owned)
      {
        if (o != null && !o.WasCollected)
        {
          Object.Destroy(o);
        }
      }
      if (s.Root != null && !s.Root.WasCollected)
      {
        Object.Destroy(s.Root);
      }
      // The Armoury's meshes the copy drew (its pieces, a body trimmed under a helmet): the Armoury's again.
      foreach (var mesh in s.Kept)
      {
        ArmouryParade.Release(mesh);
      }
      s.Kept.Clear();
    }

    /// <summary>The Painter closes: copies and effects are saved as the autosave diorama and cleared, so the Painter opens
    /// clean next time (Garessta, Dec 10: after closing and opening the Painter "the minis just wont load" until Clear).</summary>
    internal static void PainterClosed()
    {
      if (Statues.Count == 0)
      {
        return;
      }
      try
      {
        var saved = Diorama.Save(Diorama.AutosaveName);
        Plugin.Logger.LogInfo($"Parade: {Statues.Count} pieces {(saved ? "saved as \"" + Diorama.AutosaveName + "\" and " : "")}cleared as the Painter closed");
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Parade: autosave failed: " + e.Message);
      }
      Clear();
    }

    internal static void Clear()
    {
      foreach (var s in Statues)
      {
        Destroy(s);
      }
      Statues.Clear();
      _selected = null;
      SetArranging(false);
      ShowModel(true);
    }

    internal static void RemoveLast()
    {
      var s = _selected ?? (Statues.Count > 0 ? Statues[^1] : null);
      if (s == null)
      {
        return;
      }
      Statues.Remove(s);
      Destroy(s);
      _selected = null;
      Arrange(false);
      FreeCam.FollowParade();
    }

    internal static void NextFormation()
    {
      Formation = Formations[(Array.IndexOf(Formations, Formation) + 1) % Formations.Length];
      Arrange(true);
    }

    /// <summary>Hides the model on show, so only the parade stands (the Painter shows it again when it closes).</summary>
    internal static void ShowModel(bool show)
    {
      var model = Model;
      ModelHidden = !show;
      if (model == null)
      {
        return;
      }
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
      {
        c.Cast<Renderer>().forceRenderingOff = !show;
      }
    }

    // --- Copies ---

    /// <summary>A static copy of every visible mesh of the model, in its current pose.</summary>
    static Statue? Snapshot(Transform model)
    {
      var s = new Statue { Root = new GameObject("DoW4Painter_Statue_" + model.name.Replace("(Clone)", "")) };
      s.Root.transform.SetParent(Holder(), false);
      s.Root.transform.SetPositionAndRotation(model.position, model.rotation);
      var bounds = new Bounds(model.position, Vector3.zero);
      var parts = 0;
      // The model's own renderers and what the Armoury draws beside it (skinned pieces, stand-ins for trimmed skins).
      var all = new List<Renderer>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
      {
        all.Add(c.Cast<Renderer>());
      }
      all.AddRange(ArmouryParade.Beside());
      foreach (var r in all)
      {
        if (!r.enabled || !r.gameObject.activeInHierarchy)
        {
          continue;
        }
        Mesh? mesh = null;
        var kept = false;
        var scale = r.transform.lossyScale;
        var smr = r.TryCast<SkinnedMeshRenderer>();
        if (smr != null)
        {
          if (smr.sharedMesh == null)
          {
            continue;
          }
          mesh = new Mesh();
          smr.BakeMesh(mesh, false);   // as large as it's drawn (a Titan stands here smaller than modelled)
          scale = Vector3.one;
        }
        else if (r.TryCast<MeshRenderer>() != null)
        {
          var mf = r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>();
          if (mf?.sharedMesh == null)
          {
            continue;
          }
          // An Armoury piece's mesh: drawn as it is, kept until the copy goes (the Armoury still reads it).
          kept = ArmouryParade.Keep(mf.sharedMesh);
          mesh = kept ? mf.sharedMesh : Object.Instantiate(mf.sharedMesh).Cast<Mesh>();
        }
        if (mesh == null)
        {
          continue;
        }
        if (kept)
        {
          s.Kept.Add(mesh);
        }
        else
        {
          // The copy is only drawn, never read: its vertices live in graphics memory only.
          mesh.UploadMeshData(true);
          s.Owned.Add(mesh);
        }
        var part = new GameObject(r.name);
        part.layer = r.gameObject.layer;
        part.transform.SetParent(s.Root.transform, false);
        part.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
        part.transform.localScale = scale;
        part.AddComponent(Il2CppType.Of<MeshFilter>()).Cast<MeshFilter>().sharedMesh = mesh;
        var pr = part.AddComponent(Il2CppType.Of<MeshRenderer>()).Cast<MeshRenderer>();
        var mats = r.sharedMaterials;
        var copies = new Material[mats.Length];
        for (var i = 0; i < mats.Length; i++)
        {
          copies[i] = mats[i] == null ? null! : CopyMaterial(mats[i], s);
        }
        pr.sharedMaterials = copies;
        if (r.HasPropertyBlock())
        {
          var block = new MaterialPropertyBlock();
          r.GetPropertyBlock(block);
          if (mats.Length > 0 && mats[0] != null)
          {
            CopyTextures(mats[0].shader, name => block.GetTexture(name), (name, t) => block.SetTexture(name, t), s);
          }
          pr.SetPropertyBlock(block);
        }
        pr.shadowCastingMode = r.shadowCastingMode;
        pr.receiveShadows = r.receiveShadows;
        bounds.Encapsulate(r.bounds);
        parts++;
      }
      if (parts == 0)
      {
        Object.Destroy(s.Root);
        return null;
      }
      s.Size = Mathf.Max(bounds.size.x, bounds.size.z);
      return s;
    }

    static Material CopyMaterial(Material m, Statue s)
    {
      var copy = new Material(m);
      s.Owned.Add(copy);
      CopyTextures(m.shader, name => m.GetTexture(name), (name, t) => copy.SetTexture(name, t), s);
      return copy;
    }

    /// <summary>Every 2D texture the material shows gets the statue's own copy: an exact GPU copy (same size, format and
    /// mipmaps, so copies look as sharp as the model on show; Andreas, Dec 8: the 768 px copies without mipmaps looked
    /// worse), else a full-size copy with mipmaps.</summary>
    static void CopyTextures(Shader shader, Func<string, Texture?> get, Action<string, Texture> set, Statue s)
    {
      for (var i = 0; i < shader.GetPropertyCount(); i++)
      {
        if (shader.GetPropertyType(i) != ShaderPropertyType.Texture)
        {
          continue;
        }
        var name = shader.GetPropertyName(i);
        Texture? tex;
        try
        {
          tex = get(name);
        }
        catch (Exception)
        {
          continue;
        }
        if (tex == null || tex.dimension != TextureDimension.Tex2D || tex.width < 8)
        {
          continue;
        }
        var copy = ExactCopy(tex) ?? BlitCopy(tex);
        s.Bytes += TextureBytes(copy);
        copy.filterMode = tex.filterMode;
        copy.anisoLevel = Mathf.Max(tex.anisoLevel, 4);
        copy.wrapMode = tex.wrapMode;
        s.Owned.Add(copy);
        set(name, copy);
      }
    }

    static Texture? ExactCopy(Texture tex)
    {
      try
      {
        if (tex.TryCast<RenderTexture>() is { } rt)
        {
          var desc = rt.descriptor;
          desc.msaaSamples = 1;
          var copy = new RenderTexture(desc);
          copy.Create();
          if (rt.antiAliasing > 1)
          {
            Graphics.Blit(rt, copy);
          }
          else
          {
            Graphics.CopyTexture(rt, copy);
          }
          return copy;
        }
        if (tex.TryCast<Texture2D>() is { } t2)
        {
          var flags = UnityEngine.Experimental.Rendering.TextureCreationFlags.DontInitializePixels
            | (t2.mipmapCount > 1 ? UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain : UnityEngine.Experimental.Rendering.TextureCreationFlags.None);
          var copy = new Texture2D(t2.width, t2.height, t2.graphicsFormat, t2.mipmapCount, flags);
          // Graphics memory only: no CPU-side pixels (18 copies kept 2.9 GB of RAM for nothing).
          copy.Apply(false, true);
          Graphics.CopyTexture(t2, copy);
          return copy;
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Studio: {tex.name} ({tex.width}x{tex.height}) copied by drawing it instead: {e.Message}");
      }
      return null;
    }

    static Texture BlitCopy(Texture tex)
    {
      var scale = Mathf.Min(1f, (float)MaxTexture / Mathf.Max(tex.width, tex.height));
      var rt = new RenderTexture(Mathf.Max(4, (int)(tex.width * scale)), Mathf.Max(4, (int)(tex.height * scale)), 0, RenderTextureFormat.ARGB32,
        tex.isDataSRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = true };
      rt.Create();
      Graphics.Blit(tex, rt);
      return rt;
    }

    // --- Placing ---

    /// <summary>Places the statues next to and behind the model: big ones (vehicles) at the back. Copies the player
    /// moved stay where they are unless <paramref name="all"/>.</summary>
    internal static void Arrange(bool all)
    {
      if (Statues.Count == 0)
      {
        return;
      }
      if (all)
      {
        foreach (var st in Statues)
        {
          st.Placed = false;
        }
      }
      var right = Vector3.Cross(Vector3.up, _toCam).normalized;
      var back = -_toCam;
      // Infantry, bikes and characters in front; vehicles and buildings (over 4.5 m) in rows behind them. The spacing
      // comes from the small ones only (a Drop Pod next to one Intercessor set a 25 m gap).
      const float Big = 4.5f;
      var small = Statues.Where(x => !x.IsEffect && x.Size <= Big).ToList();
      var big = Statues.Where(x => !x.IsEffect && x.Size > Big).OrderBy(x => x.Size).ToList();
      var sizes = small.Select(x => x.Size).OrderBy(x => x).ToList();
      var median = sizes.Count > 0 ? sizes[sizes.Count / 2] : 2f;
      var gap = Mathf.Max(1.2f, median * 1.1f);
      // Room for the model on show in the middle (Andreas, Dec 8: with the Drop Pod on show, the copies stood inside it).
      var live = 0f;
      if (!ModelHidden && Scene?._animation?._model is { } m)
      {
        var mb = KingArt.Dow.Pool.ModelInstance.GetBounds(m);
        live = Mathf.Max(mb.size.x, mb.size.z);
      }
      var clear = Mathf.Max(gap, live / 2f + gap / 2f);
      var slot = 0;
      var smallBack = live / 2f;
      foreach (var st in small)
      {
        var offset = Place(slot++, gap, clear, right, back);
        smallBack = Mathf.Max(smallBack, Vector3.Dot(offset, back) + st.Size / 2f);
        if (!st.Placed)
        {
          st.Root.transform.position = _origin + offset;
        }
      }
      var depth = smallBack + gap;
      var row = new List<Statue>();
      var rowWidth = 0f;
      var widest = small.Count > 0 ? (small.Count + 1) * gap : gap * 6;
      void Flush()
      {
        if (row.Count == 0)
        {
          return;
        }
        var deep = row.Max(x => x.Size);
        var x0 = -rowWidth / 2;
        foreach (var st in row)
        {
          if (!st.Placed)
          {
            st.Root.transform.position = _origin + right * (x0 + st.Size / 2) + back * (depth + deep / 2);
          }
          x0 += st.Size * 1.05f;
        }
        depth += deep * 1.05f;
        row.Clear();
        rowWidth = 0;
      }
      foreach (var st in big)
      {
        if (row.Count > 0 && rowWidth + st.Size > Mathf.Max(widest, st.Size * 2.5f))
        {
          Flush();
        }
        row.Add(st);
        rowWidth += st.Size * 1.05f;
      }
      Flush();
      FreeCam.FollowParade();
    }

    /// <summary>Where the <paramref name="n"/>th small copy stands, <paramref name="clear"/> metres or more from the
    /// model on show.</summary>
    static Vector3 Place(int n, float gap, float clear, Vector3 right, Vector3 back)
    {
      switch (Formation)
      {
        case "Wedge":
        {
          var row = n / 2 + 1;
          var side = n % 2 == 0 ? 1 : -1;
          return right * side * (clear + (row - 1) * gap * 0.75f) + back * row * gap * 0.8f;
        }
        case "Block":
        {
          const int width = 5;
          var row = n / width + 1;
          var col = n % width - width / 2;
          return right * col * gap + back * (clear + (row - 1) * gap);
        }
        default:
        {
          var k = n / 2 + 1;
          return right * (clear + (k - 1) * gap) * (n % 2 == 0 ? 1 : -1);
        }
      }
    }

    internal static void SetArranging(bool on)
    {
      Arranging = on && Statues.Count > 0;
      if (!Arranging)
      {
        _dragging = false;
      }
      StudioPanel.ShowBlocker(Arranging);
      if (on && Statues.Count == 0)
      {
        StudioPanel.Say("Add copies first, then arrange them.");
      }
    }

    static bool _dragging;
    static bool _rotating;
    static Vector3 _grab;
    static float _lastX;
    static float _lastY;

    /// <summary>Arrange mode, every frame: left click picks a copy, dragging moves it, Ctrl+drag turns it.</summary>
    internal static void Pointer(bool down, bool ctrl, Vector2 at, List<string>? log = null)
    {
      var cam = Cam;
      if (!Arranging || cam == null)
      {
        log?.Add($"not arranging ({Arranging}) or no camera");
        return;
      }
      if (down && !_dragging)
      {
        if (StudioPanel.Over(at))
        {
          return;
        }
        _selected = Pick(cam, at);
        _dragging = _selected != null;
        _rotating = ctrl;
        _lastX = at.x;
        _lastY = at.y;
        if (_selected != null && Ground(cam, at, _selected.Root.transform.position.y) is { } hit)
        {
          _grab = _selected.Root.transform.position - hit;
        }
        return;
      }
      if (!down)
      {
        _dragging = false;
        return;
      }
      if (_selected == null)
      {
        return;
      }
      _selected.Placed = true;
      if (_rotating)
      {
        _selected.Root.transform.Rotate(Vector3.up, (at.x - _lastX) * 0.5f, Space.World);
        _lastX = at.x;
      }
      else if (HeightUnlocked)
      {
        Raise(cam, at.y - _lastY);
        _lastY = at.y;
      }
      else if (Ground(cam, at, _selected.Root.transform.position.y) is { } hit)
      {
        var before = _selected.Root.transform.position;
        _selected.Root.transform.position = hit + _grab;
        log?.Add($"moved {before} -> {_selected.Root.transform.position} (ground {hit}, grab {_grab})");
      }
      else
      {
        log?.Add("no ground under the pointer");
      }
    }

    /// <summary>The copy nearest the pointer on screen (within its own size).</summary>
    static Statue? Pick(Camera cam, Vector2 at)
    {
      Statue? best = null;
      var bestD = float.MaxValue;
      foreach (var s in Statues)
      {
        var p = s.Root.transform.position;
        var foot = cam.WorldToScreenPoint(p);
        var head = cam.WorldToScreenPoint(p + Vector3.up * Mathf.Max(1.5f, s.Size));
        if (foot.z < 0)
        {
          continue;
        }
        var center = (new Vector2(foot.x, foot.y) + new Vector2(head.x, head.y)) / 2;
        var reach = Mathf.Max(40f, Mathf.Abs(head.y - foot.y) * 0.6f);
        var d = (center - at).magnitude;
        if (d < reach && d < bestD)
        {
          best = s;
          bestD = d;
        }
      }
      return best;
    }

    static Vector3? Ground(Camera cam, Vector2 at, float y)
    {
      var ray = cam.ScreenPointToRay(new Vector3(at.x, at.y, 0));
      var plane = new Plane(Vector3.up, new Vector3(0, y, 0));
      return plane.Raycast(ray, out var d) ? ray.GetPoint(d) : null;
    }

    internal static void Turn(float degrees)
    {
      if (_selected != null)
      {
        _selected.Root.transform.Rotate(Vector3.up, degrees, Space.World);
        _selected.Placed = true;
      }
    }

    /// <summary>The picked copy becomes the model on show: its unit, pose and scheme, where the copy stood.</summary>
    internal static void Replace()
    {
      if (_selected == null)
      {
        StudioPanel.Say("Arrange: click a copy first.");
        return;
      }
      var s = Take();
      if (s == null)
      {
        return;
      }
      s.Root.transform.SetPositionAndRotation(_selected.Root.transform.position, _selected.Root.transform.rotation);
      s.Placed = true;
      var i = Statues.IndexOf(_selected);
      Destroy(_selected);
      Statues[i] = s;
      _selected = s;
      StudioPanel.Say("Replaced with the model on show");
    }

    /// <summary>A copy is picked that the Pose buttons can pose: one of the army on show.</summary>
    internal static bool HasPicked => Arranging && _selected != null && !_selected.IsEffect && (_selected.Animator != null || !OtherArmy(_selected));

    /// <summary>The picked copy is from another army (the Pose buttons pose the model on show instead).</summary>
    internal static bool PickedFromOtherArmy => Arranging && _selected != null && _selected.Animator == null && !_selected.IsEffect && _selected.Archetype != "" && OtherArmy(_selected);

    internal static string PickedPose => _selected?.Pose ?? "Default (the Painter's)";

    // --- Jobs that walk through units (Every unit, Variants, Repaint, posing a copy) ---

    static bool _cancel;

    /// <summary>What the running job is doing, for the panel's status line.</summary>
    internal static string Activity { get; private set; } = "";

    /// <summary>The Stop button: the running job ends at its next step (Andreas, Dec 8: a job that kept switching units
    /// couldn't be stopped).</summary>
    internal static void Cancel()
    {
      if (Busy)
      {
        _cancel = true;
        Activity = "Stopping…";
      }
    }

    static void Begin(string activity)
    {
      Busy = true;
      _cancel = false;
      Activity = activity;
    }

    static void End(string message)
    {
      Busy = false;
      Activity = "";
      StudioPanel.Say(_cancel ? "Stopped. " + message : message);
      _cancel = false;
    }

    static string CurrentArchetype => Scene?._archetype?.Identifier ?? "";

    /// <summary>The unit on show (its archetype), and back to it (the screenshot run's group shots).</summary>
    internal static string Archetype => CurrentArchetype;

    internal static IEnumerator Back(string archetype) => GoTo(archetype, null);

    /// <summary>Back to a unit after a scheme was put on show by OnSchemeDownloaded, which moves the Painter to the
    /// army's first unit a few frames later: wait for that move (up to 3 s), then go back.</summary>
    internal static IEnumerator BackAfterReset(string archetype)
    {
      // The move can come more than once (the scheme list, then the scheme's load): for 10 s, back whenever it left.
      var moves = 0;
      for (var waited = 0f; waited < 10f && !_cancel; waited += 0.5f)
      {
        yield return new WaitForSecondsRealtime(0.5f);
        if (PopUps.Busy || Model == null || CurrentArchetype == archetype || CurrentArchetype == "")
        {
          continue;
        }
        moves++;
        yield return GoTo(archetype, null);
      }
      Plugin.Logger.LogInfo($"Studio: back to {archetype} after {moves} move(s): on {CurrentArchetype}");
    }

    /// <summary>The army a unit belongs to, from its id ("spm_intercessor" -> "spm").</summary>
    internal static string Army(string archetype) => archetype.Split('_')[0];

    /// <summary>A copy from another army than the one in the Painter can't be posed or repainted from here.</summary>
    static bool OtherArmy(Statue s) => Army(s.Archetype) != Army(CurrentArchetype);

    /// <summary>The picked copy in another animation (<paramref name="by"/> = ±1) or another frame of its own
    /// (<paramref name="frames"/>): the Painter shows its unit in that pose, and the copy is taken again where it stands.</summary>
    internal static void Repose(int by, int frames)
    {
      if (_selected == null || Busy || Painter == null)
      {
        return;
      }
      if (_selected.Archetype == "" || _selected.SubModel == "")
      {
        StudioPanel.Say("This copy doesn't know its unit; add it again.");
        return;
      }
      // A live copy has its own animations: no unit to load.
      if (_selected.Animator != null)
      {
        ReposeLive(_selected, by, frames);
        return;
      }
      if (OtherArmy(_selected))
      {
        StudioPanel.Say("This copy is from another army: switch the Painter to that army to pose it.");
        return;
      }
      Driver.Instance?.StartCoroutine(ReposeRun(_selected, by, frames));
    }

    static IEnumerator ReposeRun(Statue s, int by, int frames)
    {
      Begin("Posing the copy…");
      var message = "";
      try
      {
        yield return GoTo(s.Archetype, s.SubModel);
        if (_cancel || CurrentArchetype != s.Archetype || Painter?.SelectedSubModel != s.SubModel)
        {
          message = _cancel ? "" : "Couldn't load this copy's unit.";
          yield break;
        }
        yield return Studio.Pose.EnsureLoaded();
        var label = by != 0 ? Studio.Pose.LabelAfter(s.Pose, by) : s.Pose;
        if (label == null)
        {
          message = by != 0 ? "This unit has no other animations." : "Pick an animation for this copy first (the arrows).";
          yield break;
        }
        var time = by != 0 ? 0 : Math.Max(0, s.PoseTime + frames / 30.0);
        yield return Studio.Pose.Hold(label, time);
        // One frame for the pose to reach the skin before it's baked.
        yield return null;
        var fresh = Take();
        if (fresh != null && Statues.Contains(s))
        {
          fresh.Root.transform.SetPositionAndRotation(s.Root.transform.position, s.Root.transform.rotation);
          fresh.Placed = s.Placed;
          fresh.Pose = label;
          fresh.PoseTime = time;
          Statues[Statues.IndexOf(s)] = fresh;
          Destroy(s);
          if (_selected == s)
          {
            _selected = fresh;
          }
        }
        message = frames != 0 ? $"Frame {Math.Round(time * 30)}" : label + Studio.Pose.Position(label);
      }
      finally
      {
        End(message);
      }
    }

    static IEnumerator Loaded()
    {
      yield return new WaitForSecondsRealtime(0.5f);
      var waited = 0f;
      while ((PopUps.Busy || Model == null) && waited < 15f && !_cancel)
      {
        waited += 0.25f;
        yield return new WaitForSecondsRealtime(0.25f);
      }
      yield return new WaitForSecondsRealtime(0.6f);
    }

    /// <summary>Until the Armoury has put the pieces of the scheme on show on and painted them (ArmouryParade.Settled; at
    /// once without the Armoury), at most 8 s.</summary>
    static IEnumerator ArmouryOn()
    {
      var waited = 0f;
      while (!ArmouryParade.Settled() && waited < 8f && !_cancel)
      {
        waited += 0.25f;
        yield return new WaitForSecondsRealtime(0.25f);
      }
      if (waited > 0f)
      {
        // the pieces' first paint lands with the next frames
        yield return new WaitForSecondsRealtime(0.3f);
      }
    }

    /// <summary>Squad looks' Preview squad: a copy per scheme id in turn (one per squad slot), in Block formation, then
    /// back to the scheme that was on show.</summary>
    internal static void Squad(List<string> schemes, string home)
    {
      if (Busy || Painter == null || schemes.Count == 0)
      {
        return;
      }
      Driver.Instance?.StartCoroutine(SquadRun(schemes, home));
    }

    static IEnumerator SquadRun(List<string> schemes, string home)
    {
      Begin("Squad preview…");
      var done = 0;
      var message = "";
      var shown = home;
      Formation = "Block";
      try
      {
        foreach (var id in schemes)
        {
          if (_cancel)
          {
            yield break;
          }
          if (Statues.Count >= MaxStatues || OverBudget())
          {
            message = "; the parade is full";
            break;
          }
          Activity = $"Squad preview: {done + 1} of {schemes.Count}…";
          if (id != shown)
          {
            if (!SquadLooks.Show(id))
            {
              message = "; a look isn't in your list any more";
              break;
            }
            shown = id;
            yield return Loaded();
          }
          // The look's own Armoury pieces (Andreas, Dec 22): on and painted before the copy is taken.
          yield return ArmouryOn();
          AddCopy();
          done++;
        }
        if (!_cancel && shown != home && SquadLooks.Show(home))
        {
          yield return Loaded();
        }
      }
      finally
      {
        End($"Squad preview: {done} copies" + message);
      }
    }

    internal static void EveryUnit(bool variants)
    {
      if (Busy || Painter == null)
      {
        return;
      }
      Driver.Instance?.StartCoroutine(EveryUnitRun(variants));
    }

    static IEnumerator EveryUnitRun(bool variants)
    {
      Begin(variants ? "Adding every variant…" : "Adding every unit…");
      var painter = Painter;
      var seen = new HashSet<string>();
      var added = 0;
      try
      {
        for (var guard = 0; guard < 40 && painter != null && !painter.WasCollected && !_cancel; guard++)
        {
          yield return Loaded();
          var key = painter.SelectedSubModel ?? "";
          if (_cancel || Statues.Count >= MaxStatues || OverBudget() || key == "" || !seen.Add(key))
          {
            break;
          }
          AddCopy();
          added++;
          Activity = $"Adding every {(variants ? "variant" : "unit")}: {added} so far…";
          if (variants)
          {
            painter.NextSubUnit();
          }
          else
          {
            painter.NextUnit();
          }
        }
      }
      finally
      {
        End($"Parade: added {added} {(variants ? "variants" : "units")}");
      }
    }

    /// <summary>The poster page the Poster shots open (Dec 25: built on the site, not live yet).</summary>
    internal const string PosterPage = "https://dow4painter.com/poster/";

    /// <summary>
    /// Poster shots (Andreas, Dec 25: the poster maker "has everything we need", next is getting it into the game): every
    /// unit of the army on show, one after the other, in the scheme on show, as transparent PNGs (the Photo studio's
    /// Transparent background: over black and over white) into one new folder, Pictures\DoW4 Painter\Poster &lt;scheme&gt;
    /// &lt;time&gt;; then the folder and the poster page open. Buildings are left out. The background and the unit on show come
    /// back afterwards. Stop ends it at the next unit.
    /// </summary>
    internal static void PosterShots()
    {
      if (Busy || Painter == null || Scene == null)
      {
        StudioPanel.Say(Painter == null ? "Open the Painter first." : "Wait for the running job, or press Stop.");
        return;
      }
      Driver.Instance?.StartCoroutine(PosterRun());
    }

    static IEnumerator PosterRun()
    {
      Begin("Poster shots…");
      var home = CurrentArchetype;
      var background = PhotoStudio.BackgroundName;
      var title = Painter?.SelectedPreset?.SchemeData?.Title ?? "Scheme";
      var bad = Path.GetInvalidFileNameChars();
      var safe = new string(title.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim();
      var folder = Path.Combine(Photo.Folder, $"Poster {(safe == "" ? "Scheme" : safe)} {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
      var saved = 0;
      var failed = 0;
      try
      {
        Directory.CreateDirectory(folder);
        PhotoStudio.UseBackground("Transparent");
        // Dec 25 in game: the unit already on show came out empty (alpha 0 everywhere) after 0.6 s; the others were fine
        yield return new WaitForSecondsRealtime(1.5f);
        var units = Roster().Where(e => !e.Structure && e.Archetype != "").ToList();
        for (var i = 0; i < units.Count && !_cancel && Painter != null; i++)
        {
          var e = units[i];
          Activity = $"Poster shots: {i + 1} of {units.Count} ({SquadLooks.UnitName(e.Archetype)})…";
          if (CurrentArchetype != e.Archetype)
          {
            yield return GoTo(e.Archetype, null);
          }
          if (_cancel || CurrentArchetype != e.Archetype)
          {
            failed++;
            continue;
          }
          yield return ArmouryOn();
          // the fill pass and the backdrop's hiding catch up with the new unit (PhotoStudio.Tick runs twice a second)
          yield return new WaitForSecondsRealtime(0.6f);
          PhotoStudio.Refresh();
          yield return null;
          var png = PosterPng();
          if (png != null && png.Length < EmptyPng)
          {
            // nothing drawn yet (an empty 2560x1440 picture is about 64 KB, a unit 450 KB and up): one more try
            yield return new WaitForSecondsRealtime(1f);
            png = PosterPng();
          }
          if (png == null || png.Length < EmptyPng)
          {
            failed++;
            continue;
          }
          // the Painter's own unit name ("Assault Intercessor"), the archetype's as the fallback
          var name = new string((e.Name != "" ? e.Name : SquadLooks.UnitName(e.Archetype)).Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim();
          File.WriteAllBytes(Path.Combine(folder, $"{i + 1:00} {name}.png"), png);
          saved++;
        }
      }
      finally
      {
        PhotoStudio.UseBackground(background);
        End(saved == 0 ? "Poster shots: no picture could be made" : $"Poster shots: {saved} transparent pictures in Pictures\\DoW4 Painter\\{Path.GetFileName(folder)}{(failed > 0 ? $" ({failed} skipped)" : "")}");
      }
      if (home != "" && CurrentArchetype != home)
      {
        yield return GoTo(home, null);
      }
      if (saved > 0)
      {
        try
        {
          System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
          Plugin.Logger.LogInfo("Poster shots: folder not opened: " + ex.Message);
        }
        Native.OpenInBrowser(PosterPage);
      }
    }

    /// <summary>Below this many bytes a poster picture holds no unit (an empty full-screen PNG is about 64 KB).</summary>
    const int EmptyPng = 120_000;

    /// <summary>The unit on show over black and over white: a PNG with alpha (PhotoStudio.TransparentPng), or null.</summary>
    static byte[]? PosterPng()
    {
      var scene = Scene;
      if (scene == null)
      {
        return null;
      }
      var temp = Path.Combine(Path.GetTempPath(), "DoW4Painter");
      Directory.CreateDirectory(temp);
      var wasOff = Vignettes.Hidden;
      Vignettes.Hide();
      var n = 0;
      try
      {
        return PhotoStudio.TransparentPng(() =>
        {
          var tmp = "poster-" + DateTime.Now.Ticks + "-" + n++;
          var tex = scene.CaptureScreenShotNoFraming(Screen.width, Screen.height, tmp, temp);
          try
          {
            File.Delete(Path.Combine(temp, tmp + ".png"));
          }
          catch (Exception)
          {
          }
          return tex;
        });
      }
      catch (Exception ex)
      {
        Plugin.Logger.LogWarning("Poster shots: " + ex.Message);
        return null;
      }
      finally
      {
        if (!wasOff)
        {
          Vignettes.Show();
        }
      }
    }

    /// <summary>A unit in the Painter's list, known without loading it.</summary>
    internal sealed class Entry
    {
      public string Name = "";
      public string Archetype = "";
      public float Distance;
      public bool Structure;
      public List<(string Id, bool Default)> Variants = new();

      /// <summary>The variant the Painter shows first.</summary>
      public string Shown => Variants.FirstOrDefault(v => v.Default).Id ?? Variants.FirstOrDefault().Id ?? "";
    }

    /// <summary>The army's units in the Painter's order, from its own lists: nothing is loaded.</summary>
    internal static List<Entry> Roster()
    {
      var list = new List<Entry>();
      var painter = Painter;
      var models = painter?.AvailableModels;
      var configs = painter?._currentConfigDataDictionary;
      var variants = painter?._modelSubModelIdentifierMapping;
      if (models == null || configs == null)
      {
        return list;
      }
      for (var i = 0; i < models.Count; i++)
      {
        var name = models[i];
        if (name == null || !configs.TryGetValue(name, out var config) || config == null)
        {
          continue;
        }
        var e = new Entry { Name = name, Archetype = config.Identifier ?? "", Distance = config.CameraDistance, Structure = config.UseStructureRoot };
        if (variants != null && variants.TryGetValue(config, out var subs) && subs != null)
        {
          for (var j = 0; j < subs.Count; j++)
          {
            e.Variants.Add((subs[j]?.ModelIdentifier ?? "", subs[j]?.IsDefaultVariant ?? false));
          }
        }
        list.Add(e);
      }
      return list;
    }

    /// <summary>Picks the unit in the Painter's own list, as its unit menu does; false when it isn't in the list.</summary>
    static bool Jump(string archetype)
    {
      var e = Roster().FirstOrDefault(x => x.Archetype == archetype);
      if (e == null || Painter == null)
      {
        return false;
      }
      Painter.SelectedModel = e.Name;
      return true;
    }

    /// <summary>Goes to a unit (by its archetype) and variant in the Painter: straight there through its list, else by
    /// walking. Gives up after one lap of the army's units or variants (Andreas, Dec 8: a copy from another army sent the
    /// Painter round and round).</summary>
    static IEnumerator GoTo(string archetype, string? subModel)
    {
      var painter = Painter;
      if (CurrentArchetype != archetype && Jump(archetype))
      {
        yield return Loaded();
      }
      var units = new HashSet<string>();
      for (var i = 0; i < 40 && painter != null && !_cancel && CurrentArchetype != archetype; i++)
      {
        if (!units.Add(CurrentArchetype))
        {
          yield break;
        }
        painter.NextUnit();
        yield return Loaded();
      }
      var variants = new HashSet<string>();
      for (var i = 0; i < 30 && subModel != null && painter != null && !_cancel && CurrentArchetype == archetype && painter.SelectedSubModel != subModel; i++)
      {
        if (!variants.Add(painter.SelectedSubModel ?? ""))
        {
          yield break;
        }
        painter.NextSubUnit();
        yield return Loaded();
      }
    }

    /// <summary>Every copy again in the scheme on show, in its own unit, variant and pose; then back to where you were.
    /// Copies from another army stay as they are.</summary>
    internal static void Repaint()
    {
      if (Busy || Painter == null || Statues.Count == 0)
      {
        return;
      }
      Driver.Instance?.StartCoroutine(RepaintRun());
    }

    static IEnumerator RepaintRun()
    {
      Begin("Repainting…");
      var wasHidden = ModelHidden;
      ShowModel(true);
      var homeArch = CurrentArchetype;
      var homeSub = Painter?.SelectedSubModel ?? "";
      var done = 0;
      var mine = Statues.Where(s => s.Archetype != "" && s.SubModel != "" && !OtherArmy(s)).ToList();
      var others = Statues.Count(s => s.Archetype != "" && OtherArmy(s));
      try
      {
        // Unit by unit, in the Painter's order from here, so each unit loads once.
        foreach (var group in mine.GroupBy(s => s.Archetype))
        {
          foreach (var s in group.OrderBy(x => x.SubModel))
          {
            if (_cancel)
            {
              yield break;
            }
            Activity = $"Repainting {done + 1} of {mine.Count}…";
            yield return GoTo(s.Archetype, s.SubModel);
            if (_cancel || CurrentArchetype != s.Archetype || Painter?.SelectedSubModel != s.SubModel)
            {
              continue;
            }
            if (s.Pose != null)
            {
              yield return Studio.Pose.Hold(s.Pose, s.Animator != null ? s.Time : s.PoseTime);
            }
            var fresh = Take();
            if (fresh != null && Statues.Contains(s))
            {
              fresh.Root.transform.SetPositionAndRotation(s.Root.transform.position, s.Root.transform.rotation);
              fresh.Placed = s.Placed;
              fresh.Pose = s.Pose;
              fresh.PoseTime = s.PoseTime;
              fresh.Playing = s.Playing;
              fresh.Speed = s.Speed;
              var i = Statues.IndexOf(s);
              Destroy(s);
              Statues[i] = fresh;
              if (_selected == s)
              {
                _selected = fresh;
              }
              done++;
            }
            Studio.Pose.Default();
          }
        }
        if (!_cancel)
        {
          yield return GoTo(homeArch, homeSub);
        }
      }
      finally
      {
        ShowModel(!wasHidden);
        End($"Repainted {done} copies" + (others > 0 ? $"; {others} from another army stay as they were (switch army to repaint them)" : ""));
      }
    }
  }
}
