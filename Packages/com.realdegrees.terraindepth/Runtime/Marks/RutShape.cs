#nullable enable
using UnityEngine;

namespace TerrainDepth.Marks
{
  /// <summary>
  /// The rut a wheel (or anything dragged) leaves as it rolls, laid at runtime through <see cref="MarkService.Roll"/>:
  /// how wide and deep it is, the lip pushed up beside it, how much darker its floor is, and its cross-section.
  /// </summary>
  [CreateAssetMenu(menuName = "Terrain Depth/Rut Shape", fileName = "RutShape")]
  public class RutShape : ScriptableObject
  {
    [SerializeField, Min(0.01f), Tooltip("Width of the rut, in metres.")]
    float width = 0.12f;
    [SerializeField, Min(0f), Tooltip("How deep the rut is at its deepest, in metres.")]
    float depth = 0.04f;
    [SerializeField, Min(0f), Tooltip("How high the ground is pushed up beside the rut, in metres.")]
    float lip = 0.01f;
    [SerializeField, Range(0f, 2f), Tooltip("How far the lip reaches out from each edge, as a share of the rut's width.")]
    float lipWidth = 0.5f;
    [SerializeField, Range(0f, 1f), Tooltip("How much darker the rut's floor is.")]
    float darken = 0.15f;
    [SerializeField, Tooltip("The rut's cross-section, linear (sRGB off): across is across the rut, up runs along it and " +
                             "repeats, so its top and bottom rows must match. White is untouched ground, black the full " +
                             "depth; transparent counts as white. Empty is a rounded rut.")]
    Texture2D? profile;
    [SerializeField, Min(0.01f), Tooltip("How long one repeat of the profile is along the rut, in metres.")]
    float profileLength = 1f;

    public float Width => width;
    public float Depth => depth;
    public float Lip => lip;
    public float LipWidth => lipWidth;
    public float Darken => darken;
    public Texture2D? Profile => profile;
    public float ProfileLength => profileLength;
  }
}
