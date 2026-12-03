#nullable enable
using UnityEngine;

namespace TerrainDepth
{
  /// <summary>
  /// Shows whether a terrain's shader takes Terrain Depth's tracks with real depth, and switches it over. A shader takes
  /// them when its SubShader carries the tag <c>"TerrainDepth" = "Tracks"</c>: the bundled Terrain Depth/Terrain Lit does,
  /// and so does any shader of your own that includes <c>Shaders/Tracks.hlsl</c> and declares it. Without it, marks and
  /// tracks still draw as decals, without depth.
  /// </summary>
  [ExecuteAlways]
  [RequireComponent(typeof(Terrain))]
  [DisallowMultipleComponent]
  public sealed class TerrainDepth : MonoBehaviour
  {
    /// <summary>The SubShader tag a shader declares when it traces the track map.</summary>
    public const string Tag = "TerrainDepth";

    /// <summary>The bundled terrain shader.</summary>
    public const string ShaderName = "Terrain Depth/Terrain Lit";

    [SerializeField, HideInInspector, Tooltip("The material the terrain had before it was switched to the bundled shader.")]
    Material? previous;

    public Terrain Terrain => GetComponent<Terrain>();

    /// <summary>Whether the terrain's material traces the track map.</summary>
    public bool Supported => Terrain.materialTemplate != null && Terrain.materialTemplate.GetTag(Tag, false) == "Tracks";

    /// <summary>The material the terrain had before it was switched, if it was.</summary>
    public Material? Previous => previous;

    /// <summary>Puts <paramref name="material"/> on the terrain and keeps the one it replaces to restore.</summary>
    public void Use(Material material)
    {
      previous = Terrain.materialTemplate;
      Terrain.materialTemplate = material;
    }

    /// <summary>Puts back the material the terrain had before it was switched.</summary>
    public void Restore()
    {
      Terrain.materialTemplate = previous;
      previous = null;
    }
  }
}
