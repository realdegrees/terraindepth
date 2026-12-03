#nullable enable
using System;
using UnityEngine;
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
    }

    readonly Mark[] _marks = new Mark[Capacity];
    int _next;
    int _created;
    Func<float> _now = () => 0f;
    Func<int> _clearVersion = () => 0;
    int _lastClear;
    float _nextRefresh;
    bool _enabled;

    /// <param name="now">The clock marks age on.</param>
    /// <param name="clearVersion">Changes whenever time jumps; every mark is then cleared.</param>
    public void Initialize(Func<float> now, Func<int> clearVersion)
    {
      _now = now;
      _clearVersion = clearVersion;
      _lastClear = clearVersion();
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
      MarkLook.Place(mark.projector, point, normal, forward, mirrored, surface, shape, scale, size);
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

    void OnDisable() => SceneManager.activeSceneChanged -= OnSceneChanged;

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
      if (now < _nextRefresh && _nextRefresh - now <= RefreshInterval) return;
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
          continue;
        }
        mark.projector.fadeFactor = fade;
      }
    }
  }
}
