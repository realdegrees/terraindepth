#nullable enable
using UnityEngine;

namespace TerrainDepth.Marks
{
  /// <summary>A surface that takes marks, as an asset: the decal material they are drawn with, how deep they read and how
  /// long they last. For a project without a surface system of its own; one with one implements
  /// <see cref="IMarkSurface"/> on its own surface type instead.</summary>
  [CreateAssetMenu(menuName = "Terrain Depth/Mark Surface", fileName = "MarkSurface")]
  public sealed class MarkSurface : ScriptableObject, IMarkSurface
  {
    [SerializeField, Tooltip("A URP decal material (the Decal Shader Graph); a mark replaces its Base_Map and Normal_Map " +
                             "with its shape's look. Empty takes no marks.")]
    Material? material;
    [SerializeField, Range(0f, 1f), Tooltip("How deep a mark reads here: its opacity and the depth of its impression.")]
    float strength = 1f;
    [SerializeField, Min(1f), Tooltip("Seconds a mark takes to fade away.")]
    float life = 180f;

    public Material? MarkMaterial => material;
    public float MarkStrength => strength;
    public float MarkLife => life;
  }
}
