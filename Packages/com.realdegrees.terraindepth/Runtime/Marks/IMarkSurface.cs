#nullable enable
using UnityEngine;

namespace TerrainDepth.Marks
{
  /// <summary>How a surface takes marks: the decal material they are drawn with (none takes no marks), how deep they
  /// read, and how long they last.</summary>
  public interface IMarkSurface
  {
    /// <summary>A URP decal material; a mark replaces its maps with the look of its shape.</summary>
    Material? MarkMaterial { get; }

    /// <summary>How deep a mark reads here, 0 to 1: its opacity and the depth of its impression.</summary>
    float MarkStrength { get; }

    /// <summary>Seconds a mark takes to fade away.</summary>
    float MarkLife { get; }
  }

  /// <summary>What surface lies at a point of the world, and how much of the ground there it makes up (on a terrain
  /// where layers blend, a share of it).</summary>
  public interface IMarkSurfaces
  {
    IMarkSurface? Resolve(Collider? collider, Vector3 point, out float share);
  }
}
