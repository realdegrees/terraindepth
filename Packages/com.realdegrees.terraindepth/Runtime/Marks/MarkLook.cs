#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TerrainDepth.Marks
{
  /// <summary>
  /// How one mark sits and fades, shared by <see cref="MarkService"/> and anything that lays marks of its own, so they
  /// can never differ. A mark is a decal projected straight into the ground, its long axis along the way it points,
  /// mirrored on request (a left foot), and it lands only on renderers in the <see cref="RenderingLayer"/> rendering
  /// layer, so a body standing on the ground never wears it. How deep it reads and how long it lasts are the surface's;
  /// its shape is one of the looks of a <see cref="MarkShape"/> (the surface material's own maps when none is given),
  /// at a scale.
  /// </summary>
  public static class MarkLook
  {
    /// <summary>The rendering layer marks land on: the terrain and anything else whose surface takes them. Add it to the
    /// project's rendering layers and to those renderers.</summary>
    public const string RenderingLayer = "Ground Marks";

    // Width and length of a mark drawn from its surface material's own maps, and how far the projection reaches either
    // side of the ground.
    static readonly Vector2 DefaultSize = new(0.3575f, 0.5625f);
    const float Depth = 0.3f;
    const float DrawDistance = 45f;
    // Share of its life a mark keeps its full depth before it starts to fade.
    const float Hold = 0.5f;

    public static uint LayerMask => RenderingLayerMask.GetMask(RenderingLayer);

    /// <summary>Width and length of a shape's texture at scale 1 (the surface material's own maps' for none).</summary>
    public static Vector2 SizeOf(MarkShape? shape) => shape != null ? shape.Size : DefaultSize;

    /// <summary>The shade a mark of <paramref name="shape"/> takes in its look <paramref name="look"/> on a surface:
    /// the look's own, or the surface material's.</summary>
    public static Texture? ShadeOf(IMarkSurface surface, MarkShape? shape, int look)
    {
      if (shape != null && shape.Looks.Count > 0 && shape.Looks[Mathf.Abs(look) % shape.Looks.Count].shade is { } shade)
        return shade;
      return surface.MarkMaterial != null ? surface.MarkMaterial.GetTexture("Base_Map") : null;
    }

    public static DecalProjector Create(Transform parent)
    {
      var go = new GameObject("Mark");
      go.transform.SetParent(parent, false);
      go.SetActive(false);
      var projector = go.AddComponent<DecalProjector>();
      projector.size = new Vector3(DefaultSize.x, DefaultSize.y, Depth);
      projector.pivot = Vector3.zero;
      projector.drawDistance = DrawDistance;
      projector.startAngleFade = 50f;
      projector.endAngleFade = 70f;
      projector.renderingLayerMask = LayerMask;
      return projector;
    }

    /// <summary>Lay a mark: <paramref name="point"/> and <paramref name="normal"/> from the ground under it,
    /// <paramref name="forward"/> the way it points, <paramref name="mirrored"/> to flip it (a left foot),
    /// <paramref name="shape"/> its shape (null for the surface material's own maps) at <paramref name="scale"/>.
    /// <paramref name="size"/> replaces the shape's own width and length, for a streak drawn as long as the ground it
    /// covers. <paramref name="look"/> picks which of the shape's looks it takes (one at random when null).</summary>
    public static void Place(DecalProjector projector, Vector3 point, Vector3 normal, Vector3 forward, bool mirrored,
      IMarkSurface surface, MarkShape? shape, float scale, Vector2? size = null, int? look = null)
    {
      Vector3 along = Vector3.ProjectOnPlane(forward, normal);
      if (along.sqrMagnitude < 1e-6f) along = Vector3.ProjectOnPlane(Vector3.forward, normal);
      projector.transform.SetPositionAndRotation(point, Quaternion.LookRotation(-normal, along));
      projector.material = MaterialFor(surface.MarkMaterial!, shape, look);
      Vector2 extent = size ?? SizeOf(shape) * scale;
      projector.size = new Vector3(extent.x, extent.y, Depth);
      projector.uvScale = new Vector2(mirrored ? -1f : 1f, 1f);
      projector.uvBias = new Vector2(mirrored ? 1f : 0f, 0f);
    }

    // A surface's mark material with one look of a shape in place of its own maps, made once per surface, shape and
    // look so every mark of the same look on the same surface still draws instanced.
    static readonly Dictionary<(Material, MarkShape, int), Material> Printed = new();

    static Material MaterialFor(Material surface, MarkShape? shape, int? pick)
    {
      if (shape == null || shape.Looks.Count == 0) return surface;
      int index = pick is int chosen ? Mathf.Abs(chosen) % shape.Looks.Count : Random.Range(0, shape.Looks.Count);
      MarkShape.Look look = shape.Looks[index];
      if (look.shade == null) return surface;
      if (Printed.TryGetValue((surface, shape, index), out Material? made) && made != null) return made;
      made = new Material(surface) { name = $"{surface.name} ({shape.name} {index + 1})", hideFlags = HideFlags.DontSave };
      made.SetTexture("Base_Map", look.shade);
      // A look without an impression map lies flat rather than keeping the surface material's own impression.
      made.SetTexture("Normal_Map", look.normal);
      Printed[(surface, shape, index)] = made;
      return made;
    }

    /// <summary>How deep a mark reads <paramref name="age"/> seconds after it was left, where the surface makes up
    /// <paramref name="share"/> of the ground: full for the first half of the surface's mark life, then fading
    /// steadily to nothing over the rest, shade and impression together.</summary>
    public static float Fade(IMarkSurface surface, float share, float age) =>
      Fade(surface, share, age, surface.MarkLife);

    /// <summary>The same fade over a life of <paramref name="life"/> seconds instead of the surface's own.</summary>
    public static float Fade(IMarkSurface surface, float share, float age, float life)
    {
      float t = life > 0f ? age / life : 1f;
      return surface.MarkStrength * share * Mathf.Clamp01((1f - t) / (1f - Hold));
    }
  }
}
