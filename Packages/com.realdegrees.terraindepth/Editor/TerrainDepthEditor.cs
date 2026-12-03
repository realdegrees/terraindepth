#nullable enable
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainDepth.Editor
{
  [CustomEditor(typeof(TerrainDepth))]
  sealed class TerrainDepthEditor : UnityEditor.Editor
  {
    // The parallax and tile breakup the bundled shader starts with.
    static readonly string[] Keywords = { "_TILEBREAK_HEX", "_TERRAIN_PARALLAX" };

    public override void OnInspectorGUI()
    {
      var depth = (TerrainDepth)target;
      var material = depth.Terrain.materialTemplate;
      if (depth.Supported)
      {
        EditorGUILayout.HelpBox($"Real depth: \"{material!.shader.name}\" traces the track map. Ruts, prints and cracks " +
                                "sink into the ground with walls and shadow.", MessageType.Info);
      }
      else
      {
        string shader = material != null ? $"\"{material.shader.name}\"" : "The terrain's default material";
        EditorGUILayout.HelpBox($"Decals only: {shader} does not trace the track map, so marks and tracks show as " +
                                "decals without depth. Switch to the bundled shader, or add support to your own " +
                                "(see the package README).", MessageType.Warning);
        if (GUILayout.Button("Use Terrain Depth shader")) UseBundled(depth, material);
      }
      if (depth.Previous != null && GUILayout.Button($"Restore \"{depth.Previous.name}\""))
      {
        Undo.RecordObjects(new Object[] { depth, depth.Terrain }, "Restore terrain material");
        depth.Restore();
      }
    }

    // A material on the bundled shader beside the scene, with every property and keyword the old material shares with
    // it, plus parallax and tile breakup.
    static void UseBundled(TerrainDepth depth, Material? old)
    {
      var shader = Shader.Find(TerrainDepth.ShaderName);
      if (shader == null)
      {
        Debug.LogError($"[TerrainDepth] shader \"{TerrainDepth.ShaderName}\" not found");
        return;
      }
      var material = new Material(shader) { name = $"{depth.name} Terrain Depth" };
      if (old != null)
      {
        material.CopyMatchingPropertiesFromMaterial(old);
        foreach (var keyword in old.shaderKeywords) material.EnableKeyword(keyword);
      }
      foreach (var keyword in Keywords) material.EnableKeyword(keyword);

      string scene = depth.gameObject.scene.path;
      string folder = string.IsNullOrEmpty(scene) ? "Assets" : Path.GetDirectoryName(scene)!.Replace('\\', '/');
      string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{material.name}.mat");
      AssetDatabase.CreateAsset(material, path);

      Undo.RecordObjects(new Object[] { depth, depth.Terrain }, "Use Terrain Depth shader");
      depth.Use(material);
      EditorUtility.SetDirty(depth);
      EditorUtility.SetDirty(depth.Terrain);
    }
  }
}
