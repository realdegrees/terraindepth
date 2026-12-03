using UnityEngine;

namespace TerrainDepth.Tracks
{
  /// <summary>Small deterministic noise for drawing tracks: the same track draws the same every time it is rebuilt.</summary>
  public static class TrackNoise
  {
    public static float Hash(int a, int b, int seed)
    {
      unchecked
      {
        uint h = (uint)a * 0x8da6b343u ^ (uint)b * 0xd8163841u ^ (uint)seed * 0xcb1ab31fu;
        h ^= h >> 13;
        h *= 0x5bd1e995u;
        h ^= h >> 15;
        return (h & 0xffffff) / 16777216f;
      }
    }

    static float Smooth(float t) => t * t * (3f - 2f * t);

    /// <summary>Value noise along a line, 0 to 1.</summary>
    public static float Line(float x, int seed)
    {
      int i = Mathf.FloorToInt(x);
      float t = Smooth(x - i);
      return Mathf.Lerp(Hash(i, 0, seed), Hash(i + 1, 0, seed), t);
    }

    /// <summary>Value noise over a plane, 0 to 1.</summary>
    public static float Plane(float x, float y, int seed)
    {
      int i = Mathf.FloorToInt(x), j = Mathf.FloorToInt(y);
      float tx = Smooth(x - i), ty = Smooth(y - j);
      float a = Mathf.Lerp(Hash(i, j, seed), Hash(i + 1, j, seed), tx);
      float b = Mathf.Lerp(Hash(i, j + 1, seed), Hash(i + 1, j + 1, seed), tx);
      return Mathf.Lerp(a, b, ty);
    }

    /// <summary>
    /// Distance to the nearest edge between random cells, in cell units, and a random value for that edge, the same
    /// from both cells it divides: the lines of a crack network.
    /// </summary>
    public static float CellEdge(float x, float y, int seed, out float edgeRandom)
    {
      int ci = Mathf.FloorToInt(x), cj = Mathf.FloorToInt(y);
      float d1 = float.MaxValue, d2 = float.MaxValue;
      float p1x = 0, p1y = 0, p2x = 0, p2y = 0;
      int i1 = 0, j1 = 0, i2 = 0, j2 = 0;
      for (int j = cj - 1; j <= cj + 1; j++)
      for (int i = ci - 1; i <= ci + 1; i++)
      {
        float px = i + 0.15f + 0.7f * Hash(i, j, seed), py = j + 0.15f + 0.7f * Hash(i, j, seed + 7);
        float d = (px - x) * (px - x) + (py - y) * (py - y);
        if (d < d1) { d2 = d1; p2x = p1x; p2y = p1y; i2 = i1; j2 = j1; d1 = d; p1x = px; p1y = py; i1 = i; j1 = j; }
        else if (d < d2) { d2 = d; p2x = px; p2y = py; i2 = i; j2 = j; }
      }
      edgeRandom = Hash(Mathf.Min(i1, i2) * 92821 + Mathf.Max(i1, i2), Mathf.Min(j1, j2) * 68917 + Mathf.Max(j1, j2), seed + 13);
      float mx = (p1x + p2x) * 0.5f, my = (p1y + p2y) * 0.5f;
      float nx = p2x - p1x, ny = p2y - p1y;
      float len = Mathf.Sqrt(nx * nx + ny * ny);
      return len < 1e-6f ? 0f : Mathf.Abs((mx - x) * nx + (my - y) * ny) / len;
    }
  }
}
