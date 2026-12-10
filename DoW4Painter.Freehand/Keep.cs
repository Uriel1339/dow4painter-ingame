using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>Freehand's own textures, materials and meshes are referenced from C# only, so the game's unloading of unused
/// assets on scene changes destroyed them (a battle's paint texture was gone in the next battle, 2026-12-09). This flag
/// keeps them.</summary>
internal static class Keep
{
  internal static void Asset(UnityEngine.Object o) => o.hideFlags |= HideFlags.DontUnloadUnusedAsset;
}
