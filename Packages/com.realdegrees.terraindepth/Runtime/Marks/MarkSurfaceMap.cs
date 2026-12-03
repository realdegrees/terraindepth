#nullable enable
using System;
using UnityEngine;

namespace TerrainDepth.Marks
{
  /// <summary>
  /// Which mark surface lies where, as an asset: each terrain layer's surface, and one for everything else. On a terrain
  /// the surface is the one of the most heavily painted layer, and its share of the ground is the summed weight of every
  /// layer that maps to it, so where mud blends into stone a mark is only partly as deep. For a project without a surface
  /// system of its own; one with one implements <see cref="IMarkSurfaces"/> instead.
  /// </summary>
  [CreateAssetMenu(menuName = "Terrain Depth/Mark Surface Map", fileName = "MarkSurfaceMap")]
  public sealed class MarkSurfaceMap : ScriptableObject, IMarkSurfaces
  {
    [Serializable]
    public struct LayerSurface
    {
      public TerrainLayer? layer;
      public MarkSurface? surface;
    }

    [SerializeField, Tooltip("The surface each terrain layer takes marks as.")]
    LayerSurface[] layers = Array.Empty<LayerSurface>();
    [SerializeField, Tooltip("The surface for any ground that is not a mapped terrain layer. Empty takes no marks there.")]
    MarkSurface? fallback;

    public IMarkSurface? Resolve(Collider? collider, Vector3 point, out float share)
    {
      share = 1f;
      if (collider is TerrainCollider && collider.TryGetComponent(out Terrain terrain) && OnTerrain(terrain, point, out share)
            is { } surface)
        return surface;
      share = 1f;
      return fallback;
    }

    MarkSurface? For(TerrainLayer? layer)
    {
      if (layer == null) return null;
      foreach (var entry in layers)
        if (entry.layer == layer) return entry.surface;
      return null;
    }

    MarkSurface? OnTerrain(Terrain terrain, Vector3 point, out float share)
    {
      share = 1f;
      var data = terrain.terrainData;
      if (data == null) return null;
      var local = point - terrain.transform.position;
      int x = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(local.x / Mathf.Max(data.size.x, 0.001f)) * (data.alphamapWidth - 1)),
        0, data.alphamapWidth - 1);
      int z = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(local.z / Mathf.Max(data.size.z, 0.001f)) * (data.alphamapHeight - 1)),
        0, data.alphamapHeight - 1);
      var weights = data.GetAlphamaps(x, z, 1, 1);
      var terrainLayers = data.terrainLayers;
      int best = -1;
      for (int i = 0; i < terrainLayers.Length; i++)
        if (best < 0 || weights[0, 0, i] > weights[0, 0, best]) best = i;
      if (best < 0) return null;
      var surface = For(terrainLayers[best]);
      if (surface == null) return null;
      float total = 0f;
      for (int i = 0; i < terrainLayers.Length; i++)
        if (For(terrainLayers[i]) == surface) total += weights[0, 0, i];
      share = Mathf.Clamp01(total);
      return surface;
    }
  }
}
