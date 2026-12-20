using Il2CppInterop.Runtime;
using UnityEngine;
using Blittable = UnityEngine.ParticleSystem.MinMaxGradientBlittable;

namespace DoW4.BeamColours;

/// <summary>
/// Particle colours the game's interop no longer exposes (colour over lifetime, colour by speed, trail colours, custom
/// data colours). Their managed wrappers were stripped from the build, but the engine still registers the native
/// calls. Unity 6 declares them as (pointer to the module struct, arguments, pointer to a MinMaxGradientBlittable); the
/// module struct holds just the ParticleSystem reference. Before any use, the same kind of call for the start colour
/// is checked against the game's own start colour getter; on any mismatch these colours stay stock.
/// </summary>
internal static unsafe class Modules
{
  internal enum Slot
  {
    ColourOverLifetime,
    ColourBySpeed,
    TrailOverLifetime,
    TrailOverTrail,
    Custom1,
    Custom2,
  }

  internal static readonly Slot[] All = (Slot[])Enum.GetValues(typeof(Slot));

  static readonly string[] GetNames =
  {
    "ColorOverLifetimeModule::get_colorBlittable_Injected",
    "ColorBySpeedModule::get_colorBlittable_Injected",
    "TrailModule::get_colorOverLifetimeBlittable_Injected",
    "TrailModule::get_colorOverTrailBlittable_Injected",
  };

  static readonly string[] SetNames =
  {
    "ColorOverLifetimeModule::set_colorBlittable_Injected",
    "ColorBySpeedModule::set_colorBlittable_Injected",
    "TrailModule::set_colorOverLifetimeBlittable_Injected",
    "TrailModule::set_colorOverTrailBlittable_Injected",
  };

  static readonly IntPtr[] Getters = new IntPtr[4];
  static readonly IntPtr[] Setters = new IntPtr[4];
  static IntPtr _customGet, _customSet, _customMode, _mainGet, _mainSet;

  internal static bool Tested { get; private set; }
  internal static bool Ready { get; private set; }
  internal static string State { get; private set; } = "not tested yet (runs on the first recoloured particle effect)";

  static IntPtr Resolve(string name) => IL2CPP.il2cpp_resolve_icall("UnityEngine.ParticleSystem/" + name);

  /// <summary>Resolves the native calls and checks the calling convention on one particle system. Runs once.</summary>
  internal static void Test(ParticleSystem ps)
  {
    if (Tested)
    {
      return;
    }
    Tested = true;
    try
    {
      var missing = new List<string>();
      for (var i = 0; i < GetNames.Length; i++)
      {
        Getters[i] = Resolve(GetNames[i]);
        Setters[i] = Resolve(SetNames[i]);
        if (Getters[i] == IntPtr.Zero)
        {
          missing.Add(GetNames[i]);
        }
        if (Setters[i] == IntPtr.Zero)
        {
          missing.Add(SetNames[i]);
        }
      }
      _customGet = Resolve("CustomDataModule::GetColorInternal_Injected");
      _customSet = Resolve("CustomDataModule::SetColorInternal_Injected");
      _customMode = Resolve("CustomDataModule::GetMode");
      _mainGet = Resolve("MainModule::get_startColorBlittable_Injected");
      _mainSet = Resolve("MainModule::set_startColorBlittable_Injected");
      foreach (var (p, n) in new[] { (_customGet, "custom get"), (_customSet, "custom set"), (_customMode, "custom mode"), (_mainGet, "main get"), (_mainSet, "main set") })
      {
        if (p == IntPtr.Zero)
        {
          missing.Add(n);
        }
      }
      if (missing.Count > 0)
      {
        State = "off: native calls not found: " + string.Join(", ", missing);
        return;
      }

      // Same call shape as the module colours: read the start colour natively, compare with the game's own getter.
      var self = ps.Pointer;
      Blittable native;
      ((delegate* unmanaged<IntPtr*, Blittable*, void>)_mainGet)(&self, &native);
      var game = ps.main.startColorBlittable;
      if (!Same(native, game))
      {
        State = $"off: start colour check failed (native mode {native.m_Mode} {native.m_ColorMin}..{native.m_ColorMax}, game mode {game.m_Mode} {game.m_ColorMin}..{game.m_ColorMax})";
        return;
      }
      // The setter shape, with the value it already has (colour modes only, nothing visible changes).
      if (game.m_Mode == ParticleSystemGradientMode.Color || game.m_Mode == ParticleSystemGradientMode.TwoColors)
      {
        ((delegate* unmanaged<IntPtr*, Blittable*, void>)_mainSet)(&self, &game);
        var again = ps.main.startColorBlittable;
        if (!Same(again, game))
        {
          State = "off: start colour write check failed";
          return;
        }
      }
      Ready = true;
      State = $"on (checked on {ps.gameObject.name}: mode {game.m_Mode})";
    }
    catch (Exception e)
    {
      State = "off: " + e.Message;
    }
    finally
    {
      Host.Logger.LogInfo("Beam Colours: particle module colours " + State);
    }
  }

  // The low colour only counts in TwoColors mode: in Color mode it is unused and the two getters disagree on it (every
  // session failed the check on it until Dec 20, so colour over lifetime was never recoloured).
  static bool Same(Blittable a, Blittable b) =>
    a.m_Mode == b.m_Mode && Near(a.m_ColorMax, b.m_ColorMax)
    && (a.m_Mode != ParticleSystemGradientMode.TwoColors || Near(a.m_ColorMin, b.m_ColorMin));

  static bool Near(Color a, Color b) =>
    Math.Abs(a.r - b.r) < 1e-4f && Math.Abs(a.g - b.g) < 1e-4f && Math.Abs(a.b - b.b) < 1e-4f && Math.Abs(a.a - b.a) < 1e-4f;

  /// <summary>The colour of one module slot as a managed copy, or null when the slot is unused.</summary>
  internal static Grad? Read(ParticleSystem ps, Slot slot)
  {
    if (!Ready)
    {
      return null;
    }
    var self = ps.Pointer;
    Blittable b;
    if (slot >= Slot.Custom1)
    {
      var stream = slot - Slot.Custom1;
      // ParticleSystemCustomDataMode.Color = 2
      if (((delegate* unmanaged<IntPtr*, int, int>)_customMode)(&self, stream) != 2)
      {
        return null;
      }
      ((delegate* unmanaged<IntPtr*, int, Blittable*, void>)_customGet)(&self, stream, &b);
    }
    else
    {
      ((delegate* unmanaged<IntPtr*, Blittable*, void>)Getters[(int)slot])(&self, &b);
    }
    // The gradients in b point into the particle system; Grad.Read copies their keys at once.
    var m = Blittable.ToMinMaxGradient(ref b);
    return Grad.Read(m);
  }

  internal static void Write(ParticleSystem ps, Slot slot, ParticleSystem.MinMaxGradient value)
  {
    if (!Ready)
    {
      return;
    }
    var self = ps.Pointer;
    var b = Blittable.FromMixMaxGradient(ref value);
    if (slot >= Slot.Custom1)
    {
      ((delegate* unmanaged<IntPtr*, int, Blittable*, void>)_customSet)(&self, slot - Slot.Custom1, &b);
    }
    else
    {
      ((delegate* unmanaged<IntPtr*, Blittable*, void>)Setters[(int)slot])(&self, &b);
    }
    // The native side copies the gradients during the call; keep ours alive until then.
    GC.KeepAlive(value);
  }
}
