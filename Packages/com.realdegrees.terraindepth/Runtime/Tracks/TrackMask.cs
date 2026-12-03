#nullable enable
using System.Collections.Generic;
using TerrainDepth.Marks;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Splines;

namespace TerrainDepth.Tracks
{
  /// <summary>
  /// Draws every <see cref="TrackPath"/> under this object into square pages of a top-down map and publishes them to the
  /// terrain (the package's Shaders/Tracks.hlsl): per texel, red is how far the ground sinks in metres (negative where it is pushed up),
  /// green how much darker it is, blue how fully it shows a rut surface and alpha which one (the surface layers are
  /// published beside the map, one slot each). Only pages a track reaches exist, and an edit redraws only the pages of the track
  /// that changed. A page carries a one-texel border copied from its neighbours, so filtering is seamless across pages,
  /// and the index holds, for every page, the deepest sink in it and around it: the depth the terrain's parallax must
  /// reach there.
  /// </summary>
  [ExecuteAlways]
  [DisallowMultipleComponent]
  public sealed class TrackMask : MonoBehaviour
  {
    static readonly int PagesId = Shader.PropertyToID("_TerrainTrackPages");
    static readonly int IndexId = Shader.PropertyToID("_TerrainTrackIndex");
    static readonly int GridId = Shader.PropertyToID("_TerrainTrackGrid");
    static readonly int ParamsId = Shader.PropertyToID("_TerrainTrackParams");
    static readonly int LayerAlbedoId = Shader.PropertyToID("_TerrainTrackLayerAlbedo");
    static readonly int LayerNormalId = Shader.PropertyToID("_TerrainTrackLayerNormal");
    static readonly int LayerMaskId = Shader.PropertyToID("_TerrainTrackLayerMask");
    static readonly int LayerStId = Shader.PropertyToID("_TerrainTrackLayerST");
    static readonly int LayerTintId = Shader.PropertyToID("_TerrainTrackLayerTint");
    static readonly int LayerParamsId = Shader.PropertyToID("_TerrainTrackLayerParams");

    // Matches TERRAIN_TRACK_LAYERS in Shaders/Tracks.hlsl.
    const int MaxLayers = 8;
    const int LayerSize = 1024;

    const int PageTexels = 128;
    const int Slice = PageTexels + 2;

    [Tooltip("Size of one texel of the map, in metres. Prints and cracks need it fine; every page costs " +
             "130 x 130 x 8 bytes.")]
    [SerializeField] float texelSize = 0.02f;
    [Tooltip("What prints and cracks land on, for a project that keeps its surfaces in a Mark Surface Map. A project " +
             "with its own surface system leaves it empty and hands its surfaces in through Surfaces.")]
    [SerializeField] MarkSurfaceMap? surfaceMap;

    static readonly HashSet<TrackPath> s_dirty = new();
    static bool s_all = true;

    sealed class Cache
    {
      public int Spline;
      public float[] X = System.Array.Empty<float>(), Z = System.Array.Empty<float>(), Along = System.Array.Empty<float>();
      public float Total, Reach;
      public float MinX, MinZ, MaxX, MaxZ;
      public readonly HashSet<long> Pages = new();
    }

    sealed class Page
    {
      public int Slice;
      public float Deepest;
    }

    readonly Dictionary<TrackPath, List<Cache>> _tracks = new();
    readonly Dictionary<long, Page> _pages = new();
    readonly Stack<int> _freeSlices = new();
    int _nextSlice;
    Texture2DArray? _array;
    Texture2D? _index;
    Texture2D? _staging;
    float _pageSize;

    readonly ushort[] _upload = new ushort[Slice * Slice * 4];
    readonly List<TerrainLayer> _layers = new();
    RenderTexture? _layerAlbedo, _layerNormal, _layerMask;

    // One page drawn on a worker thread, uploaded on the main thread.
    sealed class Raster
    {
      public readonly float[] Sink = new float[Slice * Slice];
      public readonly float[] Shade = new float[Slice * Slice];
      public readonly float[] Surface = new float[Slice * Slice];
      public readonly float[] Slot = new float[Slice * Slice];
      public float Deepest;
      public bool Marked;
    }

    sealed class Scratch
    {
      public readonly float[] Best = new float[Slice * Slice];
      public readonly float[] Across = new float[Slice * Slice];
      public readonly float[] AlongAt = new float[Slice * Slice];
    }

    /// <summary>A track changed; its pages are redrawn on the next update.</summary>
    public static void MarkDirty(TrackPath track) => s_dirty.Add(track);

    // Tracks are only drawn; a machine without graphics (a dedicated server) skips them.
    static bool Drawn => SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

    IMarkSurfaces? _surfaces;

    /// <summary>
    /// What a print or a crack lands on: the surface whose mark material draws it and how strongly. Without it a track
    /// draws its ruts but lays no marks. Either the mask's Surface Map, or handed in by a project with its own surface
    /// system (in play mode from wherever its surfaces are kept, and in the editor too, for tracks to show while they
    /// are edited); handed-in surfaces win.
    /// </summary>
    public IMarkSurfaces? Surfaces
    {
      get => _surfaces ?? (surfaceMap != null ? surfaceMap : null);
      set
      {
        if (ReferenceEquals(_surfaces, value)) return;
        _surfaces = value;
        s_all = true;
        if (isActiveAndEnabled && Drawn) Refresh();
      }
    }

    void OnValidate() => s_all = true;

    void OnEnable()
    {
      if (!Drawn) return;
#if UNITY_EDITOR
      UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
      UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += OnSceneSaved;
#endif
      Spline.Changed += OnSplineChanged;
      s_all = true;
      Refresh();
    }

    void OnDisable()
    {
#if UNITY_EDITOR
      UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
      UnityEditor.SceneManagement.EditorSceneManager.sceneSaved -= OnSceneSaved;
#endif
      Spline.Changed -= OnSplineChanged;
      Shader.SetGlobalVector(ParamsId, Vector4.zero);
      Release(ref _array);
      Release(ref _index);
      Release(ref _staging);
      ReleaseLayers();
      _layers.Clear();
      _tracks.Clear();
      _pages.Clear();
      _freeSlices.Clear();
      _nextSlice = 0;
    }

    static void Release<T>(ref T? texture) where T : Object
    {
      if (texture == null) return;
      if (Application.isPlaying) Destroy(texture); else DestroyImmediate(texture);
      texture = null;
    }

#if UNITY_EDITOR
    // The marks are drawn from the tracks, never stored: they leave the scene while it is written and come back after.
    void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
    {
      if (scene != gameObject.scene) return;
      foreach (var track in GetComponentsInChildren<TrackPath>(true)) track.ClearPrints();
    }

    void OnSceneSaved(UnityEngine.SceneManagement.Scene scene)
    {
      if (scene == gameObject.scene) s_all = true;
    }
#endif

    void OnSplineChanged(Spline spline, int knot, SplineModification modification)
    {
      foreach (var track in GetComponentsInChildren<TrackPath>())
        foreach (var s in track.Container.Splines)
          if (s == spline) s_dirty.Add(track);
    }

    void Update()
    {
      if (!Drawn) return;
#if UNITY_EDITOR
      if (!Application.isPlaying)
        foreach (var track in GetComponentsInChildren<TrackPath>())
          if (track.transform.hasChanged) { track.transform.hasChanged = false; s_dirty.Add(track); }
#endif
      if (s_all || s_dirty.Count > 0) Refresh();
    }

    void Refresh()
    {
      float pageSize = PageTexels * Mathf.Max(texelSize, 0.005f);
      if (!Mathf.Approximately(pageSize, _pageSize))
      {
        _pageSize = pageSize;
        _pages.Clear();
        _freeSlices.Clear();
        _nextSlice = 0;
        _tracks.Clear();
        s_all = true;
      }

      var live = new HashSet<TrackPath>(GetComponentsInChildren<TrackPath>());
      if (AssignSurfaces(live)) s_all = true;
      var changed = new HashSet<TrackPath>(s_all ? live : s_dirty);
      s_all = false;
      s_dirty.Clear();

      var dirtyPages = new HashSet<long>();
      foreach (var pair in new List<KeyValuePair<TrackPath, List<Cache>>>(_tracks))
      {
        if (pair.Key != null && live.Contains(pair.Key) && !changed.Contains(pair.Key)) continue;
        foreach (var c in pair.Value) dirtyPages.UnionWith(c.Pages);
        _tracks.Remove(pair.Key);
      }
      foreach (var track in live) track.Prepare();
      foreach (var track in changed)
      {
        if (track == null || !live.Contains(track) || !track.isActiveAndEnabled) continue;
        var caches = Sample(track);
        _tracks[track] = caches;
        foreach (var c in caches) dirtyPages.UnionWith(c.Pages);
      }

      var keys = new long[dirtyPages.Count];
      dirtyPages.CopyTo(keys);
      var rasters = new Raster[keys.Length];
      var tracks = new List<(TrackPath Track, Cache Cache)>();
      foreach (var pair in _tracks) foreach (var c in pair.Value) tracks.Add((pair.Key, c));
      float texel = _pageSize / PageTexels;
      System.Threading.Tasks.Parallel.For(0, keys.Length, () => new Scratch(),
        (i, _, scratch) => { rasters[i] = DrawPage(keys[i], tracks, texel, scratch); return scratch; }, _ => { });
      for (int i = 0; i < keys.Length; i++) Commit(keys[i], rasters[i]);
      Publish();
    }

    // The track's splines as polylines in the ground plane, with the pages they reach.
    List<Cache> Sample(TrackPath track)
    {
      var list = new List<Cache>();
      var container = track.Container;
      float margin = track.Reach + texelSize * 2f;
      for (int s = 0; s < container.Splines.Count; s++)
      {
        float length = container.CalculateLength(s);
        if (length < 0.01f) continue;
        int samples = Mathf.Max(2, Mathf.CeilToInt(length / 0.3f));
        var c = new Cache { Spline = s, X = new float[samples + 1], Z = new float[samples + 1], Along = new float[samples + 1], Reach = track.Reach };
        float along = 0f;
        for (int i = 0; i <= samples; i++)
        {
          float3 p = container.EvaluatePosition(s, i / (float)samples);
          if (i > 0) along += Mathf.Sqrt((p.x - c.X[i - 1]) * (p.x - c.X[i - 1]) + (p.z - c.Z[i - 1]) * (p.z - c.Z[i - 1]));
          c.X[i] = p.x; c.Z[i] = p.z; c.Along[i] = along;
        }
        c.Total = along;
        c.MinX = c.MaxX = c.X[0];
        c.MinZ = c.MaxZ = c.Z[0];
        for (int i = 0; i < c.X.Length; i++)
        {
          c.MinX = Mathf.Min(c.MinX, c.X[i]); c.MaxX = Mathf.Max(c.MaxX, c.X[i]);
          c.MinZ = Mathf.Min(c.MinZ, c.Z[i]); c.MaxZ = Mathf.Max(c.MaxZ, c.Z[i]);
          if (i == 0) continue;
          int px0 = Mathf.FloorToInt((Mathf.Min(c.X[i - 1], c.X[i]) - margin) / _pageSize);
          int px1 = Mathf.FloorToInt((Mathf.Max(c.X[i - 1], c.X[i]) + margin) / _pageSize);
          int pz0 = Mathf.FloorToInt((Mathf.Min(c.Z[i - 1], c.Z[i]) - margin) / _pageSize);
          int pz1 = Mathf.FloorToInt((Mathf.Max(c.Z[i - 1], c.Z[i]) + margin) / _pageSize);
          for (int pz = pz0; pz <= pz1; pz++)
          for (int px = px0; px <= px1; px++)
            c.Pages.Add(Key(px, pz));
        }
        c.MinX -= margin; c.MinZ -= margin; c.MaxX += margin; c.MaxZ += margin;
        list.Add(c);
        track.LayPrints(s, c.X, c.Z, c.Along, c.Total, Surfaces);
      }
      return list;
    }

    static long Key(int x, int z) => ((long)x << 32) | (uint)z;
    static int KeyX(long key) => (int)(key >> 32);
    static int KeyZ(long key) => (int)(uint)key;

    // Draws one page, border included, from every track that reaches it. Runs on worker threads: it reads only the
    // tracks' polylines and settings, which nothing changes while the pages are drawn.
    Raster DrawPage(long key, List<(TrackPath Track, Cache Cache)> tracks, float texel, Scratch scratch)
    {
      var raster = new Raster();
      // Texel i of the slice is centred at the page's corner + (i - 0.5) texels: index 0 is the border.
      float ox = KeyX(key) * _pageSize - texel, oz = KeyZ(key) * _pageSize - texel;
      foreach (var (track, c) in tracks)
        if (c.Pages.Contains(key))
          DrawTrack(track, c, ox, oz, texel, raster, scratch);
      for (int i = 0; i < raster.Sink.Length; i++)
      {
        raster.Deepest = Mathf.Max(raster.Deepest, raster.Sink[i]);
        raster.Marked |= raster.Sink[i] != 0f || raster.Shade[i] != 0f || raster.Surface[i] != 0f;
      }
      return raster;
    }

    // Uploads a drawn page into its slice, or frees the slice when nothing is left on it.
    void Commit(long key, Raster raster)
    {
      if (!raster.Marked)
      {
        if (_pages.TryGetValue(key, out var gone)) { _freeSlices.Push(gone.Slice); _pages.Remove(key); }
        return;
      }
      if (!_pages.TryGetValue(key, out var page))
      {
        page = new Page { Slice = _freeSlices.Count > 0 ? _freeSlices.Pop() : _nextSlice++ };
        _pages[key] = page;
      }
      page.Deepest = raster.Deepest;
      Upload(page.Slice, raster);
    }

    // One track into the page buffers: each texel near it takes the track's profile at its nearest point on the
    // polyline. Where tracks overlap, the deeper sink wins.
    static void DrawTrack(TrackPath track, Cache c, float ox, float oz, float texel, Raster raster, Scratch scratch)
    {
      float x1w = ox + Slice * texel, z1w = oz + Slice * texel;
      if (c.MaxX < ox || c.MinX > x1w || c.MaxZ < oz || c.MinZ > z1w) return;
      var best = scratch.Best;
      var acrossAt = scratch.Across;
      var alongAt = scratch.AlongAt;
      for (int i = 0; i < best.Length; i++) best[i] = float.MaxValue;
      float reach = c.Reach;

      for (int seg = 0; seg + 1 < c.X.Length; seg++)
      {
        float ax = c.X[seg], az = c.Z[seg], bx = c.X[seg + 1], bz = c.Z[seg + 1];
        float dx = bx - ax, dz = bz - az;
        float len = Mathf.Sqrt(dx * dx + dz * dz);
        if (len < 1e-5f) continue;
        dx /= len; dz /= len;
        int sx0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(ax, bx) - reach - ox) / texel));
        int sx1 = Mathf.Min(Slice - 1, Mathf.CeilToInt((Mathf.Max(ax, bx) + reach - ox) / texel));
        int sz0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(az, bz) - reach - oz) / texel));
        int sz1 = Mathf.Min(Slice - 1, Mathf.CeilToInt((Mathf.Max(az, bz) + reach - oz) / texel));
        if (sx0 > sx1 || sz0 > sz1) continue;
        float along0 = c.Along[seg];
        for (int z = sz0; z <= sz1; z++)
        {
          float wz = oz + (z + 0.5f) * texel;
          for (int x = sx0; x <= sx1; x++)
          {
            float wx = ox + (x + 0.5f) * texel;
            float t = (wx - ax) * dx + (wz - az) * dz;
            t = t < 0f ? 0f : t > len ? len : t;
            float ex = wx - (ax + dx * t), ez = wz - (az + dz * t);
            float dist = ex * ex + ez * ez;
            int i = z * Slice + x;
            if (dist >= best[i]) continue;
            best[i] = dist;
            acrossAt[i] = dx * (wz - az) - dz * (wx - ax);
            alongAt[i] = along0 + t;
          }
        }
      }

      float reach2 = reach * reach;
      for (int i = 0; i < best.Length; i++)
      {
        if (best[i] > reach2) continue;
        track.Evaluate(c.Spline, acrossAt[i], alongAt[i], c.Total, out float sink, out float shade, out float surface);
        // A track's surface slot covers all its reach, so filtering never blends it with another slot where it shows.
        if (track.SurfaceSlot > 0)
        {
          if (surface > raster.Surface[i]) { raster.Surface[i] = surface; raster.Slot[i] = track.SurfaceSlot; }
          else if (raster.Slot[i] == 0f) raster.Slot[i] = track.SurfaceSlot;
        }
        if (sink == 0f && shade == 0f) continue;
        float was = raster.Sink[i];
        if (sink > 0f ? sink > was : was <= 0f && sink < was) raster.Sink[i] = sink;
        if (shade > raster.Shade[i]) raster.Shade[i] = shade;
      }
    }

    void Upload(int slice, Raster raster)
    {
      for (int i = 0; i < raster.Sink.Length; i++)
      {
        _upload[i * 4] = Mathf.FloatToHalf(raster.Sink[i]);
        _upload[i * 4 + 1] = Mathf.FloatToHalf(raster.Shade[i]);
        _upload[i * 4 + 2] = Mathf.FloatToHalf(raster.Surface[i]);
        _upload[i * 4 + 3] = Mathf.FloatToHalf(raster.Slot[i]);
      }
      if (_staging == null)
        _staging = new Texture2D(Slice, Slice, GraphicsFormat.R16G16B16A16_SFloat, TextureCreationFlags.None)
          { name = "TerrainTrackStaging", hideFlags = HideFlags.HideAndDontSave };
      _staging.SetPixelData(_upload, 0);
      _staging.Apply(false, false);
      EnsureCapacity(slice + 1);
      UnityEngine.Graphics.CopyTexture(_staging, 0, 0, _array!, slice, 0);
    }

    void EnsureCapacity(int slices)
    {
      if (_array != null && _array.depth >= slices) return;
      int capacity = Mathf.Max(16, Mathf.NextPowerOfTwo(slices));
      var grown = new Texture2DArray(Slice, Slice, capacity, GraphicsFormat.R16G16B16A16_SFloat, TextureCreationFlags.None)
      {
        name = "TerrainTrackPages",
        hideFlags = HideFlags.HideAndDontSave,
        wrapMode = TextureWrapMode.Clamp,
        filterMode = FilterMode.Bilinear,
      };
      grown.Apply(false, true);
      if (_array != null)
      {
        foreach (var page in _pages.Values)
          if (page.Slice < _array.depth) UnityEngine.Graphics.CopyTexture(_array, page.Slice, 0, grown, page.Slice, 0);
        Release(ref _array);
      }
      _array = grown;
    }

    // Gives every rut surface in use a slot and its tracks that slot. Returns whether the slots changed, which redraws
    // every page and republishes the layers.
    bool AssignSurfaces(HashSet<TrackPath> live)
    {
      var layers = new List<TerrainLayer>();
      foreach (var track in live)
        if (track.RutSurface != null && !layers.Contains(track.RutSurface) && layers.Count < MaxLayers)
          layers.Add(track.RutSurface);
      foreach (var track in live)
        track.SurfaceSlot = track.RutSurface != null ? layers.IndexOf(track.RutSurface) + 1 : 0;
      if (layers.Count == _layers.Count && layers.TrueForAll(_layers.Contains)) return false;
      _layers.Clear();
      _layers.AddRange(layers);
      PublishLayers();
      return true;
    }

    // The rut surfaces as texture arrays, one slice each, with each layer's tiling, tint, normal strength and parallax
    // depth beside them.
    void PublishLayers()
    {
      ReleaseLayers();
      var st = new Vector4[MaxLayers];
      var tint = new Vector4[MaxLayers];
      var parameters = new Vector4[MaxLayers];
      if (_layers.Count > 0)
      {
        _layerAlbedo = LayerArray("TerrainTrackLayerAlbedo", RenderTextureReadWrite.sRGB);
        _layerNormal = LayerArray("TerrainTrackLayerNormal", RenderTextureReadWrite.Linear);
        _layerMask = LayerArray("TerrainTrackLayerMask", RenderTextureReadWrite.Linear);
        for (int i = 0; i < _layers.Count; i++)
        {
          var layer = _layers[i];
          Fill(_layerAlbedo, i, layer.diffuseTexture, Color.grey);
          Fill(_layerNormal, i, layer.normalMapTexture, new Color(0.5f, 0.5f, 1f, 1f));
          Fill(_layerMask, i, layer.maskMapTexture, new Color(0f, 1f, 0.5f, 0f));
          var size = new Vector2(Mathf.Max(layer.tileSize.x, 0.01f), Mathf.Max(layer.tileSize.y, 0.01f));
          st[i] = new Vector4(1f / size.x, 1f / size.y, layer.tileOffset.x / size.x, layer.tileOffset.y / size.y);
          tint[i] = layer.diffuseRemapMax;
          parameters[i] = new Vector4(layer.normalMapTexture != null ? layer.normalScale : 0f,
            Mathf.Max(layer.diffuseRemapMax.w, 0.01f), layer.maskMapTexture != null ? 1f : 0f, 0f);
        }
        _layerAlbedo.GenerateMips();
        _layerNormal.GenerateMips();
        _layerMask.GenerateMips();
        Shader.SetGlobalTexture(LayerAlbedoId, _layerAlbedo);
        Shader.SetGlobalTexture(LayerNormalId, _layerNormal);
        Shader.SetGlobalTexture(LayerMaskId, _layerMask);
      }
      Shader.SetGlobalVectorArray(LayerStId, st);
      Shader.SetGlobalVectorArray(LayerTintId, tint);
      Shader.SetGlobalVectorArray(LayerParamsId, parameters);
    }

    RenderTexture LayerArray(string name, RenderTextureReadWrite space)
    {
      var descriptor = new RenderTextureDescriptor(LayerSize, LayerSize, RenderTextureFormat.ARGB32, 0)
      {
        dimension = UnityEngine.Rendering.TextureDimension.Tex2DArray,
        volumeDepth = Mathf.Max(_layers.Count, 1),
        useMipMap = true,
        autoGenerateMips = false,
        sRGB = space == RenderTextureReadWrite.sRGB,
      };
      var target = new RenderTexture(descriptor)
      {
        name = name,
        hideFlags = HideFlags.HideAndDontSave,
        wrapMode = TextureWrapMode.Repeat,
        filterMode = FilterMode.Trilinear,
        anisoLevel = 4,
      };
      target.Create();
      return target;
    }

    // One layer map into its slice, or a flat value where the layer has none.
    static void Fill(RenderTexture target, int slice, Texture? source, Color flat)
    {
      if (source != null)
      {
        UnityEngine.Graphics.Blit(source, target, 0, slice);
        return;
      }
      var active = RenderTexture.active;
      UnityEngine.Graphics.SetRenderTarget(target, 0, CubemapFace.Unknown, slice);
      GL.Clear(false, true, flat);
      RenderTexture.active = active;
    }

    void ReleaseLayers()
    {
      foreach (var target in new[] { _layerAlbedo, _layerNormal, _layerMask })
        if (target != null) { target.Release(); if (Application.isPlaying) Destroy(target); else DestroyImmediate(target); }
      _layerAlbedo = _layerNormal = _layerMask = null;
    }

    // The index over every page from the first to the last, one around: slice + 1 (0 = no page) and the deepest sink
    // within one page, which the parallax adds below the ground there.
    void Publish()
    {
      if (_pages.Count == 0 || _array == null)
      {
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
        return;
      }
      int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
      foreach (var key in _pages.Keys)
      {
        minX = Mathf.Min(minX, KeyX(key)); maxX = Mathf.Max(maxX, KeyX(key));
        minZ = Mathf.Min(minZ, KeyZ(key)); maxZ = Mathf.Max(maxZ, KeyZ(key));
      }
      minX--; minZ--; maxX++; maxZ++;
      int w = maxX - minX + 1, h = maxZ - minZ + 1;
      var data = new float[w * h * 2];
      foreach (var pair in _pages)
      {
        int x = KeyX(pair.Key) - minX, z = KeyZ(pair.Key) - minZ;
        data[(z * w + x) * 2] = pair.Value.Slice + 1;
        for (int nz = z - 1; nz <= z + 1; nz++)
        for (int nx = x - 1; nx <= x + 1; nx++)
        {
          int i = (nz * w + nx) * 2 + 1;
          data[i] = Mathf.Max(data[i], pair.Value.Deepest);
        }
      }
      if (_index == null || _index.width != w || _index.height != h)
      {
        Release(ref _index);
        _index = new Texture2D(w, h, GraphicsFormat.R32G32_SFloat, TextureCreationFlags.None)
        {
          name = "TerrainTrackIndex",
          hideFlags = HideFlags.HideAndDontSave,
          wrapMode = TextureWrapMode.Clamp,
          filterMode = FilterMode.Point,
        };
      }
      _index.SetPixelData(data, 0);
      _index.Apply(false, false);
      Shader.SetGlobalTexture(PagesId, _array);
      Shader.SetGlobalTexture(IndexId, _index);
      Shader.SetGlobalVector(GridId, new Vector4(minX * _pageSize, minZ * _pageSize, _pageSize, 1f / _pageSize));
      Shader.SetGlobalVector(ParamsId, new Vector4(w, h, PageTexels, 1f));
    }
  }
}
