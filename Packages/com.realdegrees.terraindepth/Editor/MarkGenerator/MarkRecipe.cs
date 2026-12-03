#nullable enable
using TerrainDepth.Marks;
using UnityEngine;

namespace TerrainDepth.Editor
{
  /// <summary>Which part of a mesh's underside presses the ground.</summary>
  public enum MarkSide
  {
    Whole,
    Right,
    Left,
  }

  /// <summary>
  /// How a mark's textures are generated: its shape from a mesh's underside or a drawn outline, and the ground it breaks
  /// (a crumbly floor, a lip pushed up in clumps, cracks running out from its edge), in several looks, whole and as the
  /// variants a step can leave.
  /// </summary>
  [CreateAssetMenu(menuName = "Terrain Depth/Mark Recipe", fileName = "MarkRecipe")]
  public sealed class MarkRecipe : ScriptableObject
  {
    [Header("Shape")]
    [Tooltip("A mesh or prefab whose underside presses the ground (a boot, a foot, a hoof), pointing along +Z. Its lowest " +
             "parts press deepest, so its tread comes from the geometry.")]
    public GameObject? Sole;
    [Tooltip("How far up from its lowest point the underside presses, in centimetres.")]
    public float ContactCm = 1.5f;
    [Tooltip("Which part of the mesh presses: all of it, or only the half on its right (+X) or left side, for a mesh " +
             "that holds a pair of feet.")]
    public MarkSide Side;
    [Tooltip("Or a drawn outline: white (or opaque) where it presses, grey for shallower, its top the front. Used when " +
             "there is no Sole.")]
    public Texture2D? Outline;
    [Tooltip("Width and length the outline covers, in metres.")]
    public Vector2 OutlineSize = new(0.11f, 0.28f);
    [Tooltip("Draw the shape mirrored, so a left foot's mesh gives a right foot's print (prints are drawn as the right " +
             "foot and mirrored for the left).")]
    public bool Mirror;

    [Header("Looks")]
    [Min(1)] public int Looks = 4;
    public int Seed = 7;
    [Tooltip("How strongly the shade and impression are drawn; a surface's mark strength scales it back.")]
    public float Contrast = 2f;

    [Header("Ground")]
    [Tooltip("Cracks running out from a mark's edge (from, to).")]
    public Vector2Int Cracks = new(6, 10);
    [Tooltip("Length of a crack, in centimetres (from, to).")]
    public Vector2 CrackLengthCm = new(6f, 12f);
    [Tooltip("Width of a crack where it starts, in centimetres (from, to).")]
    public Vector2 CrackWidthCm = new(0.7f, 1.1f);
    [Range(0f, 1f), Tooltip("How much of the lip around the mark is broken into clumps.")]
    public float Clumps = 0.5f;

    [Header("Variants")]
    [Tooltip("Also the mark with only its front pressed, fading toward the middle (a step landing on its toes).")]
    public bool Front;
    [Tooltip("Also the mark with only its back pressed (a step landing on its heel).")]
    public bool Heel;
    [Tooltip("Also the mark pressed by a braking foot: deeper, the ground broken wider and cracked farther.")]
    public bool Brake;

    [Header("Result")]
    [Tooltip("The mark shape the whole mark's looks are written to; made beside the recipe on the first run. A shape " +
             "of a type derived from Mark Shape (a project's own print type) works too.")]
    public MarkShape? Shape;
    public MarkShape? FrontShape;
    public MarkShape? HeelShape;
    public MarkShape? BrakeShape;
  }
}
