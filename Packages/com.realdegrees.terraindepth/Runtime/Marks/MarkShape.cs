#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainDepth.Marks
{
  /// <summary>
  /// The shape a mark leaves in the ground: a footprint, a burrow, a drag. It has one or more looks of the same shape
  /// (the ground around it breaks differently each time), one taken per mark. A look's shade is the multiplier the
  /// ground's colour takes (mid grey leaves it as it is, darker shades it, lighter lifts it), its alpha where it
  /// applies, and its normal the impression. A shape is drawn pointing up its texture; a mirrored mark (a left foot)
  /// flips it.
  /// </summary>
  [CreateAssetMenu(menuName = "Terrain Depth/Mark Shape", fileName = "MarkShape")]
  public class MarkShape : ScriptableObject
  {
    [Serializable]
    public struct Look
    {
      [Tooltip("The mark's shade, linear (sRGB off): mid grey is neutral, darker shades the ground, lighter lifts it. " +
               "Alpha is where it applies.")]
      public Texture2D? shade;
      [Tooltip("The impression, as a tangent-space normal map.")]
      public Texture2D? normal;
    }

    [SerializeField, Tooltip("The shape's looks, one taken per mark.")]
    Look[] looks = Array.Empty<Look>();
    [SerializeField, Tooltip("Width and length of the texture in metres, at scale 1.")]
    Vector2 size = new(0.13f, 0.3f);
    [SerializeField, Min(0f), Tooltip("How deep the darkest of the shade presses the ground in at full strength, in " +
                                      "metres, on a terrain that shows depth (lighter than mid grey pushes it up as far " +
                                      "in proportion). 0 leaves the mark a decal only.")]
    float depth = 0.03f;

    public IReadOnlyList<Look> Looks => looks;
    public Vector2 Size => size;
    public float Depth => depth;
  }
}
