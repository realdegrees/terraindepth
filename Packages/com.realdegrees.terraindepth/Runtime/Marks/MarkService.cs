#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TerrainDepth.Marks
{
  /// <summary>
  /// The marks left on the ground as things happen (steps, burrows, drags): a fixed ring of decal projectors, the oldest
  /// reused once all are down, each fading over its surface's life on the clock its owner hands in, so a paused clock
  /// holds them and a jump in time or a scene change wipes them. Every mark of a surface shares that surface's material,
  /// so they draw instanced. A mark can be flagged (left under water, say) for the owner to find again through
  /// <see cref="Flagged"/>.
  /// A mark whose shape has a depth also presses into the ground: the service draws every live mark's dent into a square
  /// top-down map around a focus point (the camera) and publishes it to the terrain (the package's Shaders/Marks.hlsl),
  /// where the parallax sinks the ground by it. Beyond the map a mark stays a decal only.
  /// </summary>
  [DisallowMultipleComponent]
  public sealed class MarkService : MonoBehaviour
  {
    const int Capacity = 2048;
    // The share of the ring nearest reuse over which marks fade by their place in it, so a mark reused before its
    // surface's life is up is already gone instead of vanishing at full depth.
    const float Recycling = 0.25f;
    // Fades run over minutes; a few updates a second read as continuous.
    const float RefreshInterval = 0.2f;
    // Texels of the dent map per cell of its headroom grid; the map moves in whole cells.
    const int CellTexels = 64;
    const int BatchSize = 1023;

    static readonly int DentsId = Shader.PropertyToID("_TerrainMarkDepth");
    static readonly int HeadroomId = Shader.PropertyToID("_TerrainMarkHeadroom");
    static readonly int GridId = Shader.PropertyToID("_TerrainMarkGrid");
    static readonly int ParamsId = Shader.PropertyToID("_TerrainMarkParams");
    static readonly int ShadeId = Shader.PropertyToID("_MarkShade");
    static readonly int NormId = Shader.PropertyToID("_MarkNorm");

    [Tooltip("Marks whose shape has a depth press into terrains that show depth, near the focus point.")]
    [SerializeField] bool dents = true;
    [Tooltip("Texels across the dent map, which is centred on the focus point. A multiple of 64.")]
    [SerializeField] int dentResolution = 2048;
    [Tooltip("Size of one texel of the dent map, in metres. With the resolution it sets how far from the focus marks " +
             "have depth: 2048 texels of 2 cm reach about 20 m every way.")]
    [SerializeField] float dentTexel = 0.02f;

    /// <summary>A live flagged mark: where it lies, the way it points in the ground plane, how far through its life it
    /// is (0 to 1) and how clear it is of being reused (1 or more is clear, 0 is next).</summary>
    public struct FlaggedMark
    {
      public Vector3 Position;
      public Vector2 Heading;
      public float Age;
      public float Spare;
    }

    struct Mark
    {
      public DecalProjector projector;
      public IMarkSurface surface;
      public float born;
      public float life;
      public bool flagged;
      public float share;
      public bool live;
      // the dent at full strength in metres (0 for none), the shade it is pressed from and that shade's normaliser
      public float dent;
      public Texture? shade;
      public float norm;
    }

    readonly Mark[] _marks = new Mark[Capacity];
    int _next;
    int _created;
    Func<float> _now = () => 0f;
    Func<int> _clearVersion = () => 0;
    int _lastClear;
    float _nextRefresh;
    bool _enabled;

    Func<Vector3>? _focus;
    bool _dentsDirty;
    Vector2 _origin = new(float.NaN, float.NaN);
    RenderTexture? _dentMap;
    Texture2D? _headroom;
    float[] _headroomData = Array.Empty<float>();
    Material? _dentMaterial;
    Mesh? _quad;
    CommandBuffer? _commands;
    MaterialPropertyBlock? _block;
    readonly Dictionary<Texture, List<int>> _byShade = new();
    readonly Matrix4x4[] _batch = new Matrix4x4[BatchSize];

    /// <param name="now">The clock marks age on.</param>
    /// <param name="clearVersion">Changes whenever time jumps; every mark is then cleared.</param>
    /// <param name="focus">Where dents are drawn around (the camera); none draws no dents.</param>
    public void Initialize(Func<float> now, Func<int> clearVersion, Func<Vector3>? focus = null)
    {
      _now = now;
      _clearVersion = clearVersion;
      _lastClear = clearVersion();
      _focus = focus;
      _enabled = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
    }

    /// <summary>Whether marks are drawn at all: never on a machine without graphics.</summary>
    public bool Enabled => _enabled;

    /// <summary>Leave a mark on <paramref name="surface"/>, which makes up <paramref name="share"/> of the ground
    /// there, in the shape of <paramref name="shape"/> (null for the surface material's own maps) at
    /// <paramref name="scale"/>, mirrored on request, lasting <paramref name="life"/> seconds (the surface's own when
    /// null). A surface without a mark material takes none.</summary>
    public void Stamp(Vector3 point, Vector3 normal, Vector3 forward, bool mirrored, IMarkSurface? surface, float share,
      MarkShape? shape = null, float scale = 1f, float? life = null, bool flagged = false) =>
      Lay(point, normal, forward, mirrored, surface, share, shape, scale, null, life, flagged);

    /// <summary>Drag a streak of <paramref name="smear"/> along the ground from <paramref name="from"/> to
    /// <paramref name="to"/> over <paramref name="surface"/>, <paramref name="width"/> metres wide (the streak's own
    /// width when null). Each streak reaches half its length past either end and fades out toward both, so the streaks
    /// of one slide overlap into a single scrape.</summary>
    public void Smear(Vector3 from, Vector3 to, Vector3 normal, IMarkSurface? surface, float share, MarkShape? smear,
      float? life = null, float? width = null)
    {
      if (smear == null) return;
      Vector3 along = to - from;
      float length = along.magnitude;
      if (length < 0.01f) return;
      Lay((from + to) * 0.5f, normal, along / length, false, surface, share, smear, 1f,
        new Vector2(width ?? smear.Size.x, length * 2f), life, false);
    }

    void Lay(Vector3 point, Vector3 normal, Vector3 forward, bool mirrored, IMarkSurface? surface, float share,
      MarkShape? shape, float scale, Vector2? size, float? life, bool flagged)
    {
      if (!_enabled || surface == null || surface.MarkMaterial == null) return;
      float lasts = life ?? surface.MarkLife;
      float depth = MarkLook.Fade(surface, share, 0f, lasts);
      if (depth <= 0.01f) return;
      ref Mark mark = ref _marks[_next];
      _next = (_next + 1) % Capacity;
      if (mark.projector == null)
      {
        mark.projector = MarkLook.Create(transform);
        _created++;
      }
      int look = shape != null && shape.Looks.Count > 0 ? UnityEngine.Random.Range(0, shape.Looks.Count) : 0;
      MarkLook.Place(mark.projector, point, normal, forward, mirrored, surface, shape, scale, size, look);
      mark.dent = 0f;
      mark.shade = null;
      if (dents && size == null && shape != null && shape.Depth > 0f && shape.Looks.Count > 0 &&
          shape.Looks[look].shade is { } shade && TrackStamp.For(shade) is { DeepestPress: > 1e-3f } stamp)
      {
        mark.dent = shape.Depth * surface.MarkStrength * share;
        mark.shade = shade;
        mark.norm = 1f / stamp.DeepestPress;
        _dentsDirty = true;
      }
      mark.surface = surface;
      mark.born = _now();
      mark.life = lasts;
      mark.flagged = flagged;
      mark.share = share;
      mark.live = true;
      mark.projector.fadeFactor = depth;
      mark.projector.gameObject.SetActive(true);
    }

    /// <summary>Lift every mark at once.</summary>
    public void Clear()
    {
      for (int i = 0; i < _created; i++)
      {
        if (!_marks[i].live) continue;
        _marks[i].live = false;
        if (_marks[i].projector != null) _marks[i].projector.gameObject.SetActive(false);
      }
      _dentsDirty = true;
    }

    /// <summary>Fills <paramref name="into"/> with the newest live flagged marks, newest first, and returns how many.</summary>
    public int Flagged(FlaggedMark[] into)
    {
      float now = _now();
      int count = 0;
      for (int n = 1; n <= _created && count < into.Length; n++)
      {
        int index = ((_next - n) % Capacity + Capacity) % Capacity;
        ref Mark mark = ref _marks[index];
        if (!mark.live || !mark.flagged) continue;
        float age = (now - mark.born) / Mathf.Max(mark.life, 0.01f);
        if (age >= 1f) continue;
        Vector3 along = mark.projector.transform.up;
        var heading = new Vector2(along.x, along.z);
        into[count++] = new FlaggedMark
        {
          Position = mark.projector.transform.position,
          Heading = heading.sqrMagnitude > 1e-6f ? heading.normalized : Vector2.up,
          Age = age,
          Spare = Spare(index),
        };
      }
      return count;
    }

    // How far a mark is from the stretch of the ring about to be reused: 1 or more is clear of it, 0 is next.
    float Spare(int index) => ((index - _next + Capacity) % Capacity) / (Capacity * Recycling);

    void OnEnable() => SceneManager.activeSceneChanged += OnSceneChanged;

    void OnDisable()
    {
      SceneManager.activeSceneChanged -= OnSceneChanged;
      Shader.SetGlobalVector(ParamsId, Vector4.zero);
      if (_dentMap != null) { _dentMap.Release(); Destroy(_dentMap); _dentMap = null; }
      if (_headroom != null) { Destroy(_headroom); _headroom = null; }
      if (_dentMaterial != null) { Destroy(_dentMaterial); _dentMaterial = null; }
      if (_quad != null) { Destroy(_quad); _quad = null; }
      _commands?.Release();
      _commands = null;
      _origin = new Vector2(float.NaN, float.NaN);
    }

    void OnSceneChanged(Scene from, Scene to) => Clear();

    void Update()
    {
      if (!_enabled) return;
      int clear = _clearVersion();
      if (clear != _lastClear)
      {
        _lastClear = clear;
        Clear();
      }
      float now = _now();
      // A clock that has jumped back past the last refresh refreshes at once.
      if (now < _nextRefresh && _nextRefresh - now <= RefreshInterval)
      {
        DrawDents();
        return;
      }
      _nextRefresh = now + RefreshInterval;
      for (int i = 0; i < _created; i++)
      {
        ref Mark mark = ref _marks[i];
        if (!mark.live) continue;
        float fade = MarkLook.Fade(mark.surface, mark.share, now - mark.born, mark.life) * Mathf.Clamp01(Spare(i));
        if (fade <= 0f)
        {
          mark.live = false;
          mark.projector.gameObject.SetActive(false);
          _dentsDirty |= mark.dent > 0f;
          continue;
        }
        mark.projector.fadeFactor = fade;
        _dentsDirty |= mark.dent > 0f;
      }
      DrawDents();
    }

    // Redraws the dent map when a mark with a dent was laid, faded or lifted, or the focus has moved a cell. A dent's
    // headroom is its full depth for as long as it lives, so fading never changes the parallax's steps around it.
    void DrawDents()
    {
      if (!dents || _focus == null) return;
      int resolution = Mathf.Max(CellTexels, dentResolution / CellTexels * CellTexels);
      float texel = Mathf.Max(dentTexel, 0.002f);
      float size = resolution * texel, cell = CellTexels * texel;
      Vector3 focus = _focus();
      var origin = new Vector2(Mathf.Round((focus.x - size * 0.5f) / cell) * cell, Mathf.Round((focus.z - size * 0.5f) / cell) * cell);
      if (origin != _origin) { _origin = origin; _dentsDirty = true; }
      if (!_dentsDirty) return;
      _dentsDirty = false;

      foreach (var list in _byShade.Values) list.Clear();
      int cells = resolution / CellTexels;
      if (_headroomData.Length != cells * cells) _headroomData = new float[cells * cells];
      else Array.Clear(_headroomData, 0, _headroomData.Length);
      bool any = false;
      for (int i = 0; i < _created; i++)
      {
        ref Mark mark = ref _marks[i];
        if (!mark.live || mark.dent <= 0f) continue;
        Transform t = mark.projector.transform;
        Vector3 at = t.position;
        float reach = 0.5f * new Vector2(mark.projector.size.x, mark.projector.size.y).magnitude;
        int x0 = Mathf.FloorToInt((at.x - reach - origin.x) / cell) - 1, x1 = Mathf.FloorToInt((at.x + reach - origin.x) / cell) + 1;
        int z0 = Mathf.FloorToInt((at.z - reach - origin.y) / cell) - 1, z1 = Mathf.FloorToInt((at.z + reach - origin.y) / cell) + 1;
        if (x1 < 0 || z1 < 0 || x0 >= cells || z0 >= cells) continue;
        for (int z = Mathf.Max(z0, 0); z <= Mathf.Min(z1, cells - 1); z++)
        for (int x = Mathf.Max(x0, 0); x <= Mathf.Min(x1, cells - 1); x++)
          _headroomData[z * cells + x] = Mathf.Max(_headroomData[z * cells + x], mark.dent);
        if (!_byShade.TryGetValue(mark.shade!, out var group)) _byShade[mark.shade!] = group = new List<int>();
        group.Add(i);
        any = true;
      }
      if (!any)
      {
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
        return;
      }

      EnsureDentResources(resolution, cells);
      var grid = new Vector4(origin.x, origin.y, size, 1f / size);
      Shader.SetGlobalVector(GridId, grid);
      _headroom!.SetPixelData(_headroomData, 0);
      _headroom.Apply(false, false);

      _commands!.Clear();
      _commands.SetRenderTarget(_dentMap);
      _commands.ClearRenderTarget(false, true, Color.clear);
      _commands.SetGlobalVector(GridId, grid);
      foreach (var pair in _byShade)
      {
        var group = pair.Value;
        if (group.Count == 0) continue;
        for (int start = 0; start < group.Count; start += BatchSize)
        {
          int count = Mathf.Min(BatchSize, group.Count - start);
          for (int k = 0; k < count; k++)
          {
            ref Mark mark = ref _marks[group[start + k]];
            float fade = mark.projector.fadeFactor;
            float strength = mark.surface.MarkStrength * mark.share;
            float now = strength > 1e-4f ? mark.dent * fade / strength : 0f;
            Vector3 extent = mark.projector.size;
            _batch[k] = mark.projector.transform.localToWorldMatrix *
                        Matrix4x4.Scale(new Vector3(extent.x * Mathf.Sign(mark.projector.uvScale.x), extent.y, Mathf.Max(now, 1e-5f)));
          }
          _block!.Clear();
          _block.SetTexture(ShadeId, pair.Key);
          _block.SetFloat(NormId, _marks[group[start]].norm);
          _commands.DrawMeshInstanced(_quad, 0, _dentMaterial, 0, _batch, count, _block);
        }
      }
      UnityEngine.Graphics.ExecuteCommandBuffer(_commands);
      Shader.SetGlobalTexture(DentsId, _dentMap);
      Shader.SetGlobalTexture(HeadroomId, _headroom);
      Shader.SetGlobalVector(ParamsId, new Vector4(cells, 0f, 0f, 1f));
    }

    void EnsureDentResources(int resolution, int cells)
    {
      if (_dentMap == null || _dentMap.width != resolution)
      {
        if (_dentMap != null) { _dentMap.Release(); Destroy(_dentMap); }
        _dentMap = new RenderTexture(resolution, resolution, GraphicsFormat.R16G16_SFloat, GraphicsFormat.None)
        {
          name = "TerrainMarkDents",
          wrapMode = TextureWrapMode.Clamp,
          filterMode = FilterMode.Bilinear,
        };
        _dentMap.Create();
      }
      if (_headroom == null || _headroom.width != cells)
      {
        if (_headroom != null) Destroy(_headroom);
        _headroom = new Texture2D(cells, cells, GraphicsFormat.R32_SFloat, TextureCreationFlags.None)
        {
          name = "TerrainMarkHeadroom",
          wrapMode = TextureWrapMode.Clamp,
          filterMode = FilterMode.Point,
        };
      }
      if (_dentMaterial == null)
        _dentMaterial = new Material(Resources.Load<Shader>("TerrainDepthMarkDents")) { enableInstancing = true };
      if (_quad == null)
      {
        _quad = new Mesh { name = "MarkDentQuad" };
        _quad.SetVertices(new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) });
        _quad.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) });
        _quad.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
      }
      _commands ??= new CommandBuffer { name = "Mark Dents" };
      _block ??= new MaterialPropertyBlock();
    }
  }
}
