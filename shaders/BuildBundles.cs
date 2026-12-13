// Editor script of the shader project (C:\Users\Andreas Lopez\dow4-shaders, made by mod/shaders/build.sh): builds the
// mod's AssetBundle "dow4painter-shaders" for Windows (DirectX 12) with the shaders in Assets/Shaders and one material
// per shader (named like the shader's last part, e.g. "AnimeLook"). Run in batch mode:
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
    Directory.CreateDirectory("Assets/Materials");
    var assets = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Shaders" })
      .Select(AssetDatabase.GUIDToAssetPath)
      .ToList();
    var names = assets.ToList();
    foreach (var path in assets)
    {
      var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
      var matPath = "Assets/Materials/" + shader.name.Split('/').Last() + ".mat";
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
    AssetDatabase.SaveAssets();
    Directory.CreateDirectory(Out);
    var build = new AssetBundleBuild { assetBundleName = Name, assetNames = names.ToArray() };
    var manifest = BuildPipeline.BuildAssetBundles(Out, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
      BuildTarget.StandaloneWindows64);
    Debug.Log(manifest == null ? "BuildBundles: FAILED" : "BuildBundles: built " + Path.Combine(Out, Name));
    if (manifest == null)
    {
      EditorApplication.Exit(1);
    }
  }
}
