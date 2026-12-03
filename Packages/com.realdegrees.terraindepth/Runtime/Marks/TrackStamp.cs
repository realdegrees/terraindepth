#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace TerrainDepth.Marks
{
  /// <summary>
  /// A drawn shape read once into memory, at most <see cref="MaxSide"/> texels on a side (the track map is far coarser
  /// than any source texture, so detail finer than that would only alias). Values are read raw from the texture through
  /// the GPU, so any import works: 50% grey is half, whatever the colour space, compression or readability.
  /// </summary>
  public sealed class TrackStamp
  {
    const int MaxSide = 128;
    static readonly Dictionary<int, TrackStamp> Cache = new();

    readonly int _width, _height;
    readonly float[] _grey;
    readonly float[] _alpha;
    readonly float _deepestPress;
    readonly Hash128 _hash;

    TrackStamp(Texture2D texture, Hash128 hash)
    {
      _hash = hash;
      int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(texture.width, texture.height) / (float)MaxSide));
      _width = Mathf.Max(1, texture.width / step);
      _height = Mathf.Max(1, texture.height / step);
      var pixels = Read(texture, _width, _height);
      _grey = new float[pixels.Length];
      _alpha = new float[pixels.Length];
      // A one-channel texture carries its grey in red (or in alpha, for an alpha-only format); the rest read as 0.
      var format = texture.graphicsFormat;
      bool alphaOnly = GraphicsFormatUtility.IsAlphaOnlyFormat(format);
      bool oneChannel = !alphaOnly && GraphicsFormatUtility.GetComponentCount(format) == 1;
      for (int i = 0; i < pixels.Length; i++)
      {
        var p = pixels[i];
        _grey[i] = alphaOnly ? p.a / 255f : oneChannel ? p.r / 255f : (p.r + p.g + p.b) / (3f * 255f);
        _alpha[i] = alphaOnly || oneChannel ? 1f : p.a / 255f;
        _deepestPress = Mathf.Max(_deepestPress, (0.5f - _grey[i]) * 2f * _alpha[i]);
      }
    }

    // The texture's own values at the stamp's size: drawn into a target of the same colour space, so an sRGB texture
    // comes back as stored rather than linearised.
    static Color32[] Read(Texture2D texture, int width, int height)
    {
      bool srgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
      var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
        srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
      var copy = new Texture2D(width, height, TextureFormat.RGBA32, false, !srgb);
      var active = RenderTexture.active;
      try
      {
        UnityEngine.Graphics.Blit(texture, target);
        RenderTexture.active = target;
        copy.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
        copy.Apply(false);
        return copy.GetPixels32();
      }
      finally
      {
        RenderTexture.active = active;
        RenderTexture.ReleaseTemporary(target);
        Object.DestroyImmediate(copy);
      }
    }

    /// <summary>How far the stamp's darkest point presses, before <see cref="Pressed"/> scales it to 1.</summary>
    public float DeepestPress => _deepestPress;

    /// <summary>The stamp for a texture, or null when there is none. Main thread only.</summary>
    public static TrackStamp? For(Texture? texture)
    {
      if (texture == null || texture is not Texture2D texture2D) return null;
#if UNITY_EDITOR
      var hash = texture2D.imageContentsHash;
#else
      var hash = default(Hash128);
#endif
      int id = texture2D.GetInstanceID();
      if (Cache.TryGetValue(id, out var stamp) && stamp._hash == hash) return stamp;
      stamp = new TrackStamp(texture2D, hash);
      Cache[id] = stamp;
      return stamp;
    }

    /// <summary>
    /// Depth 0 to 1 drawn white on black: white is untouched ground, black the full depth, transparent counts as white.
    /// x across and y along, both 0 to 1; y repeats when asked.
    /// </summary>
    public float Depth(float x, float y, bool repeatY)
    {
      Bilinear(x, y, repeatY, out float grey, out float alpha);
      return (1f - grey) * alpha;
    }

    /// <summary>
    /// A shade drawn around mid grey, as a foot mark's: darker than mid grey is pressed in, to 1 at its darkest, and
    /// lighter is pushed up as far in proportion, only where its alpha says it applies.
    /// </summary>
    public float Pressed(float x, float y)
    {
      Bilinear(x, y, false, out float grey, out float alpha);
      return _deepestPress > 1e-3f ? Mathf.Max((0.5f - grey) * 2f * alpha / _deepestPress, -1f) : 0f;
    }

    void Bilinear(float x, float y, bool repeatY, out float grey, out float alpha)
    {
      float fx = Mathf.Clamp01(x) * (_width - 1);
      float fy = repeatY ? (y - Mathf.Floor(y)) * _height : Mathf.Clamp01(y) * (_height - 1);
      int x0 = (int)fx, y0 = (int)fy;
      float tx = fx - x0, ty = fy - y0;
      int x1 = Mathf.Min(x0 + 1, _width - 1);
      int y1 = repeatY ? (y0 + 1) % _height : Mathf.Min(y0 + 1, _height - 1);
      y0 = repeatY ? y0 % _height : y0;
      int a = y0 * _width + x0, b = y0 * _width + x1, c = y1 * _width + x0, d = y1 * _width + x1;
      grey = Mathf.Lerp(Mathf.Lerp(_grey[a], _grey[b], tx), Mathf.Lerp(_grey[c], _grey[d], tx), ty);
      alpha = Mathf.Lerp(Mathf.Lerp(_alpha[a], _alpha[b], tx), Mathf.Lerp(_alpha[c], _alpha[d], tx), ty);
    }
  }
}
