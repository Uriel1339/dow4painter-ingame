// Editor script of the shader project (C:\Users\Andreas Lopez\dow4-shaders, made by mod/shaders/build.sh): builds the
// mod's AssetBundles for Windows (DirectX 12): "dow4painter-shaders" with the shaders in Assets/Shaders and
// "dow4-beamcolours" with those in Assets/BeamShaders (mod/BeamColours/shaders), each with one material per shader
// (named like the shader's last part, e.g. "AnimeLook", "Lightning"). Run in batch mode:
//   Unity.exe -batchmode -quit -projectPath <project> -executeMethod BuildBundles.Build
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public static class BuildBundles
{
  const string Out = "Bundles";
  const string Name = "dow4painter-shaders";
  const string BeamName = "dow4-beamcolours";

  public static void Build()
  {
    // HDRP must be the project's pipeline: without it HDRP's build stripping removes every variant of our shaders
    // (Dec 11: "After scriptable stripping: 0", and the game reported the shader as unsupported).
    var hdrp = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/HDRP.asset");
    if (hdrp == null)
    {
      hdrp = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();
      AssetDatabase.CreateAsset(hdrp, "Assets/HDRP.asset");
    }
    GraphicsSettings.defaultRenderPipeline = hdrp;
    QualitySettings.renderPipeline = hdrp;
    // The game runs on DirectX 12.
    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
    PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D12, GraphicsDeviceType.Direct3D11 });
    AssetDatabase.SaveAssets();
    var builds = new[]
    {
      new AssetBundleBuild { assetBundleName = Name, assetNames = Entries("Assets/Shaders", "Assets/Materials") },
      // Beam Colours (shared by the Painter and the standalone mod): the Necron lightning arcs.
      new AssetBundleBuild { assetBundleName = BeamName, assetNames = Entries("Assets/BeamShaders", "Assets/Materials/BeamColours") },
    };
    AssetDatabase.SaveAssets();
    Directory.CreateDirectory(Out);
    var manifest = BuildPipeline.BuildAssetBundles(Out, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
      BuildTarget.StandaloneWindows64);
    Debug.Log(manifest == null ? "BuildBundles: FAILED" : "BuildBundles: built " + Path.Combine(Out, Name) + " and " + Path.Combine(Out, BeamName));
    if (manifest == null)
    {
      EditorApplication.Exit(1);
    }
  }

  /// <summary>The shaders in a folder and one material per shader (named like the shader's last part), as bundle
  /// entries.</summary>
  static string[] Entries(string shaders, string materials)
  {
    Directory.CreateDirectory(materials);
    if (!Directory.Exists(shaders))
    {
      return new string[0];
    }
    var assets = AssetDatabase.FindAssets("t:Shader", new[] { shaders })
      .Select(AssetDatabase.GUIDToAssetPath)
      .ToList();
    var names = assets.ToList();
    foreach (var path in assets)
    {
      var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
      var matPath = materials + "/" + shader.name.Split('/').Last() + ".mat";
      var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
      if (mat == null)
      {
        AssetDatabase.CreateAsset(new Material(shader), matPath);
      }
      else
      {
        mat.shader = shader;
        EditorUtility.SetDirty(mat);
      }
      names.Add(matPath);
      Debug.Log("BuildBundles: " + shader.name + " -> " + matPath);
    }
    return names.ToArray();
  }
}
