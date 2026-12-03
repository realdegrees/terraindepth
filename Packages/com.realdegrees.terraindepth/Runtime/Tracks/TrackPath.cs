#nullable enable
using System;
using System.Collections.Generic;
using TerrainDepth.Marks;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Splines;

namespace TerrainDepth.Tracks
{
  /// <summary>
  /// A pair of wheel ruts pressed into the ground along this object's spline, with the ground between them trodden down,
  /// broken up by noise and cracks, and walked by foot trails. A trail's prints are mark shapes laid as decals on the
  /// surface under each print, pressed in deeper by the track map. The parent
  /// <see cref="TrackMask"/> draws every track under it into the map the terrain sinks by, so it all gets real depth from
  /// the terrain's parallax on whatever layer it crosses.
  /// </summary>
  [ExecuteAlways]
  [RequireComponent(typeof(SplineContainer))]
  public sealed class TrackPath : MonoBehaviour
  {
    /// <summary>One print of a trail, in the track's frame: across (u) and along (s) in metres, the way its toe points
    /// (as across and along parts) and which foot and look it is.</summary>
    public struct Step
    {
      public float U, S, ToeU, ToeS, Age;
      public bool Left;
      public int Look;
    }

    // One trail as walked: its print and the values it drew from the track's ranges.
    sealed class Walker
    {
      public MarkShape Print = null!;
      public float Offset, Size, Stride, StepWidth, Depth, Age;
      // Walks from the spline's end to its start.
      public bool Reverse;
      // The print's extent at this walker's foot size, read on the main thread.
      public Vector2 Extent;
      public int Seed;
      public TrackStamp?[] Stamps = Array.Empty<TrackStamp?>();
    }

    [Header("Ruts")]
    [Tooltip("Distance between the two ruts' centres, in metres. The ground between them is the track's centre.")]
    public float Gauge = 1f;
    [Tooltip("Width of one rut, in metres.")]
    public float RutWidth = 0.15f;
    [Tooltip("How deep a rut is pressed, in metres.")]
    public float RutDepth = 0.02f;
    [Tooltip("The rut's shape, drawn on a texture: across the texture is across the rut, up the texture runs along the " +
             "track and repeats, so its top and bottom rows must match. White is untouched ground, black the full depth. " +
             "Empty uses a rounded rut.")]
    public Texture2D? Profile;
    [Tooltip("Length of track one repeat of the profile covers, in metres.")]
    public float ProfileLength = 1f;
    [Tooltip("How high the ground pushed up beside a rut stands, in metres.")]
    public float LipHeight = 0.01f;
    [Tooltip("Width of the pushed-up ground beside a rut, in metres.")]
    public float LipWidth = 0.05f;
    [Tooltip("How far each rut wanders from its line, in metres; the two wander apart.")]
    public float Wobble = 0.03f;
    [Tooltip("Length of one wander of a rut, in metres.")]
    public float WobbleScale = 0.6f;

    [Header("Centre")]
    [Tooltip("How deep the ground between the ruts is trodden down, in metres.")]
    public float CenterDepth = 0.02f;

    [Header("Breakup")]
    [Tooltip("How far a rut's edge wanders in and out, in metres.")]
    public float EdgeNoise = 0.015f;
    [Tooltip("Length of one wander of the edge, in metres.")]
    public float EdgeNoiseScale = 0.2f;
    [Range(0f, 1f), Tooltip("How much a rut's depth varies along it, as a share of its depth.")]
    public float DepthNoise = 0.326f;
    [Tooltip("Length of one swell of the depth, in metres.")]
    public float DepthNoiseScale = 1.51f;
    [Tooltip("Height of the small bumps over the whole track, in metres.")]
    public float Roughness = 0.01f;
    [Tooltip("Size of the small bumps, in metres.")]
    public float RoughnessScale = 0.5f;

    [Header("Cracks")]
    [Tooltip("The cracked lip along the ruts' edges: stretches of the same cracks a foot mark has, laid on the surface " +
             "under them, their looks taken at random. Empty draws no cracks.")]
    public MarkShape? CrackMarks;
    [Range(0f, 1f), Tooltip("Share of the stretches along the ruts' edges that are cracked.")]
    public float CrackAmount = 0.7f;
    [Tooltip("Size of the cracks: 1 is a foot mark's own.")]
    public float CrackScale = 1.3f;
    [Tooltip("Distance between the stretches of cracks along an edge, in metres; they overlap where they fade out.")]
    public float CrackSpacing = 2f;
    [Tooltip("How far beyond a rut's edge the cracks start, in metres. They fade in from there over a few centimetres.")]
    public float CrackOffset = 0f;
    [Tooltip("How deep the cracks press into the ground where they are widest, in metres; the clumps beside them rise " +
             "as much in proportion.")]
    public float CrackDepth = 0.02f;

    [Header("Foot trails")]
    [Tooltip("The prints the trails may leave: each trail is one walker in one of these, picked at random. Empty leaves " +
             "no trails.")]
    public List<MarkShape> Prints = new();
    [Tooltip("How many trails walk from the spline's start to its end.")]
    public int TrailsAlong = 2;
    [Tooltip("How many trails walk back, from the spline's end to its start.")]
    public int TrailsBack = 2;
    [Tooltip("Where the trails walk, across the track from its centre, in metres (from, to).")]
    [RangeSlider(-1f, 1f)]
    public Vector2 TrailOffset = new(-0.35f, 0.35f);
    [Tooltip("Foot size of the walkers: 1 is a body's usual foot (from, to).")]
    [RangeSlider(0.5f, 1.5f)]
    public Vector2 FootSize = new(0.9f, 1f);
    [Tooltip("Distance from one print to the next, in metres (from, to).")]
    [RangeSlider(0.2f, 1.5f)]
    public Vector2 Stride = new(0.65f, 0.8f);
    [Tooltip("Distance between the left and right feet, in metres (from, to).")]
    [RangeSlider(0f, 0.5f)]
    public Vector2 StepWidth = new(0.16f, 0.24f);
    [Tooltip("How deep a fresh print is pressed where its shade is darkest, in metres (from, to). Its lit rim is pushed " +
             "up instead.")]
    [RangeSlider(0f, 0.1f)]
    public Vector2 PrintDepth = new(0.02f, 0.04f);
    [Tooltip("How old the trails are, 0 fresh to 1 washed away (from, to). An older print is shallower and fainter; the " +
             "prints of one trail differ a little in age.")]
    [RangeSlider(0f, 1f)]
    public Vector2 Age = new(0f, 0.7f);
    [Range(0f, 1f), Tooltip("Share of the steps that left a print.")]
    public float StepChance = 0.9f;
    [Tooltip("How far each print strays from its place, in metres.")]
    public float StepJitter = 0.03f;
    [Tooltip("How far the toes turn out, in degrees, with as much again at random.")]
    public float ToeOut = 8f;

    [Header("Look")]
    [Range(0f, 1f), Tooltip("How much darker the floor of a rut is.")]
    public float RutShade = 0.415f;
    [Range(0f, 1f), Tooltip("How much darker the trodden centre is.")]
    public float CenterShade = 0.15f;
    [Tooltip("A terrain layer the ruts show instead of the ground they cross (mud in a grass track), blended in as the " +
             "rut shade is, with its own colour, normals and height. Empty keeps the ground's own.")]
    public TerrainLayer? RutSurface;
    [Range(0f, 1f), Tooltip("How fully the ruts take on their surface.")]
    public float RutSurfaceAmount = 1f;
    [Tooltip("Length over which the track fades in at its start and out at its end, in metres.")]
    public float EndFade = 2f;
    public int Seed = 1;

    public SplineContainer Container => GetComponent<SplineContainer>();

    /// <summary>Which of the map's surface slots the ruts' surface is drawn from (1 and up), 0 for none; set by the
    /// <see cref="TrackMask"/> before it draws.</summary>
    public int SurfaceSlot { get; set; }

    TrackStamp? _profile;
    float _reach;
    readonly List<Walker> _walkers = new();
    // How strongly each print takes on the surface under it (its mark's strength there, 0 where the surface takes no
    // marks), by spline, trail and step; filled when the prints are laid, read while the map is drawn.
    readonly Dictionary<(int, int, int), float> _strength = new();
    TrackStamp?[] _cracks = Array.Empty<TrackStamp?>();
    // Read from the assets on the main thread, so the map's worker threads never touch a Unity object.
    Vector2 _crackSize;
    bool _hasSurface;
    // The same for each crack stretch, by spline, edge and stretch.
    readonly Dictionary<(int, int, int), float> _crackStrength = new();

    /// <summary>The widest reach of the track either side of its spline, in metres.</summary>
    public float Reach
    {
      get
      {
        float cracks = CrackMarks != null ? MarkLook.SizeOf(CrackMarks).x * Mathf.Max(CrackScale, 0.05f) * (1f - CrackEdge) +
                                            Mathf.Max(CrackOffset, 0f) : 0f;
        float ruts = Gauge * 0.5f + RutWidth * 0.5f + EdgeNoise + Wobble + Mathf.Max(LipWidth * 1.5f, cracks);
        if (Prints.Count == 0 || TrailsAlong + TrailsBack <= 0) return ruts;
        float longest = 0f;
        foreach (var print in Prints) if (print != null) longest = Mathf.Max(longest, MarkLook.SizeOf(print).y);
        return Mathf.Max(ruts, Mathf.Max(Mathf.Abs(TrailOffset.x), Mathf.Abs(TrailOffset.y)) + StepWidth.y * 0.5f +
                               StepJitter + longest * FootSize.y * 0.6f);
      }
    }

    void OnEnable() => TrackMask.MarkDirty(this);

    void OnDisable()
    {
      TrackMask.MarkDirty(this);
      // A disabled track leaves no marks; the whole object going inactive takes them with it.
      if (!gameObject.activeInHierarchy) return;
      foreach (Transform child in transform)
        if (child.name.StartsWith(PrintsName)) child.gameObject.SetActive(false);
    }
    void OnValidate() => TrackMask.MarkDirty(this);

    /// <summary>Reads the drawn shapes and the settings derived from them; called once before every raster.</summary>
    public void Prepare()
    {
      _profile = TrackStamp.For(Profile);
      _cracks = CrackMarks != null && CrackMarks.Looks.Count > 0 ? new TrackStamp?[CrackMarks.Looks.Count] : Array.Empty<TrackStamp?>();
      for (int i = 0; i < _cracks.Length; i++) _cracks[i] = TrackStamp.For(CrackMarks!.Looks[i].shade);
      _crackSize = CrackMarks != null ? MarkLook.SizeOf(CrackMarks) * Mathf.Max(CrackScale, 0.05f) : Vector2.zero;
      _hasSurface = RutSurface != null;
      _walkers.Clear();
      var prints = Prints.FindAll(p => p != null);
      int along = Mathf.Max(TrailsAlong, 0), trails = along + Mathf.Max(TrailsBack, 0);
      for (int w = 0; prints.Count > 0 && w < trails; w++)
      {
        float Pick(Vector2 range, int k) => Mathf.Lerp(range.x, range.y, TrackNoise.Hash(w, k, Seed + 97));
        var print = prints[Mathf.Min((int)(TrackNoise.Hash(w, 0, Seed + 97) * prints.Count), prints.Count - 1)];
        var walker = new Walker
        {
          Print = print,
          Offset = Pick(TrailOffset, 1),
          Size = Pick(FootSize, 2),
          Stride = Mathf.Max(Pick(Stride, 3), 0.05f),
          StepWidth = Pick(StepWidth, 4),
          Depth = Pick(PrintDepth, 5),
          Age = Mathf.Clamp01(Pick(Age, 6)),
          Seed = Seed * 31 + w,
          Reverse = w >= along,
          Stamps = new TrackStamp?[Mathf.Max(print.Looks.Count, 1)],
        };
        walker.Extent = MarkLook.SizeOf(print) * walker.Size;
        for (int i = 0; i < print.Looks.Count; i++) walker.Stamps[i] = TrackStamp.For(print.Looks[i].shade);
        _walkers.Add(walker);
      }
      _reach = Reach;
    }

    /// <summary>
    /// How far the ground sinks (metres, negative where it is pushed up) and how much darker it is, at a point across the
    /// track (u, metres from the spline, positive to the left) and along it (s, metres from its start of total).
    /// </summary>
    public void Evaluate(int spline, float u, float s, float total, out float sink, out float shade, out float surface)
    {
      sink = 0f;
      shade = 0f;
      surface = 0f;
      float fade = Mathf.SmoothStep(0f, 1f, s / Mathf.Max(EndFade, 0.01f)) *
                   Mathf.SmoothStep(0f, 1f, (total - s) / Mathf.Max(EndFade, 0.01f));
      if (fade <= 0f) return;

      float rightRut = RutCentre(-1, s), leftRut = RutCentre(1, s);
      float rut = 0f, lip = 0f, inside = 0f;
      for (int side = -1; side <= 1; side += 2)
      {
        int sideSeed = Seed * 17 + side;
        float centre = side < 0 ? rightRut : leftRut;
        float half = RutWidth * 0.5f + EdgeNoise * (TrackNoise.Line(s / Mathf.Max(EdgeNoiseScale, 0.01f), sideSeed + 5) * 2f - 1f);
        half = Mathf.Max(half, 0.01f);
        float across = (u - centre) / half;
        float du = Mathf.Abs(u - centre);
        float depthScale = 1f + DepthNoise * (TrackNoise.Line(s / Mathf.Max(DepthNoiseScale, 0.01f), sideSeed + 9) * 2f - 1f);

        if (Mathf.Abs(across) < 1f)
        {
          float g = _profile != null
            ? _profile.Depth(across * 0.5f + 0.5f, s / Mathf.Max(ProfileLength, 0.01f), true)
            : 1f - across * across;
          rut = Mathf.Max(rut, g * depthScale);
          inside = Mathf.Max(inside, 1f - Mathf.Abs(across));
        }

        float tl = (du - half) / Mathf.Max(LipWidth, 0.005f);
        if (tl > -0.3f) lip = Mathf.Max(lip, Mathf.Exp(-(tl - 0.4f) * (tl - 0.4f) / 0.15f));

      }

      float innerEdge = (leftRut - rightRut) * 0.5f - RutWidth * 0.5f;
      float centreMask = 1f - Mathf.SmoothStep(0f, 1f,
        Mathf.InverseLerp(innerEdge * 0.6f, innerEdge + RutWidth * 0.25f, Mathf.Abs(u - (leftRut + rightRut) * 0.5f)));

      float trailSink = 0f;
      for (int w = 0; w < _walkers.Count; w++)
      {
        float ps = Pressed(spline, w, u, s);
        trailSink = Mathf.Abs(ps) > Mathf.Abs(trailSink) ? ps : trailSink;
      }

      float reach = _reach;
      float band = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(reach * 0.6f, reach, Mathf.Abs(u)));
      float rough = Roughness * (TrackNoise.Plane(u / Mathf.Max(RoughnessScale, 0.005f), s / Mathf.Max(RoughnessScale, 0.005f), Seed + 31) * 2f - 1f) * band;

      // Prints press into whatever ground they land on, the trodden centre included; a rut's floor takes them only partly.
      float pressed = Mathf.Max(RutDepth * rut, CenterDepth * centreMask) + trailSink * (1f - Mathf.Min(rut, 1f) * 0.7f);
      float cracks = CrackPressed(spline, u, s, rightRut, leftRut);
      sink = (pressed - LipHeight * lip * (1f - rut) + cracks + rough) * fade;
      shade = Mathf.Clamp01(Mathf.Max(RutShade * Mathf.Min(rut, 1f), CenterShade * centreMask)) * fade;
      if (_hasSurface) surface = Mathf.Clamp01(Mathf.Min(rut, 1f) * RutSurfaceAmount) * fade;
    }

    // The four edges cracks run from: each rut's outer and inner edge, as the rut's side and the way out of it.
    static readonly (int Side, int Out)[] Edges = { (-1, -1), (-1, 1), (1, 1), (1, -1) };
    // Share of a crack stretch's width inside the rut, left of its edge (RUT_EDGE / RUT_W in tools/foot-marks).
    const float CrackEdge = 56f / 352f;
    // A crack stretch along an edge, if that stretch is cracked: where it is centred along the track and its look.
    bool CrackAt(int edge, int index, out float centre, out int look)
    {
      int seed = Seed * 53 + edge * 7919;
      centre = (index + (TrackNoise.Hash(index, 1, seed) - 0.5f) * 0.4f) * Mathf.Max(CrackSpacing, 0.05f);
      look = (int)(TrackNoise.Hash(index, 2, seed) * 1024f);
      return TrackNoise.Hash(index, 0, seed) < CrackAmount;
    }

    // Where an edge runs across the track at a distance along it.
    float EdgeAt(int edge, float s) => RutCentre(Edges[edge].Side, s) + Edges[edge].Out * (RutWidth * 0.5f + CrackOffset);

    // How far the cracks press the ground in at a point (negative where their clumps push it up).
    float CrackPressed(int spline, float u, float s, float rightRut, float leftRut)
    {
      if (_cracks.Length == 0) return 0f;
      Vector2 size = _crackSize;
      float step = Mathf.Max(CrackSpacing, 0.05f);
      int k0 = Mathf.FloorToInt(s / step);
      float best = 0f;
      for (int e = 0; e < Edges.Length; e++)
      {
        float edgeU = (Edges[e].Side < 0 ? rightRut : leftRut) + Edges[e].Out * (RutWidth * 0.5f + CrackOffset);
        float x = CrackEdge + (u - edgeU) * Edges[e].Out / size.x;
        if (x <= 0f || x >= 1f) continue;
        int span = Mathf.CeilToInt(size.y * 0.5f / step) + 1;
        for (int k = k0 - span; k <= k0 + span; k++)
        {
          if (!CrackAt(e, k, out float centre, out int look)) continue;
          float y = 0.5f + (s - centre) / size.y;
          if (y <= 0f || y >= 1f) continue;
          var stamp = _cracks[look % _cracks.Length];
          if (stamp == null || !_crackStrength.TryGetValue((spline, e, k), out float strength)) continue;
          float pressed = stamp.Pressed(x, y) * CrackDepth * strength;
          if (Mathf.Abs(pressed) > Mathf.Abs(best)) best = pressed;
        }
      }
      return best;
    }

    // Where a rut runs across the track at a distance along it: its side of the gauge, wandering on its own.
    float RutCentre(int side, float s) =>
      side * Gauge * 0.5f + Wobble * (TrackNoise.Line(s / Mathf.Max(WobbleScale, 0.05f), Seed * 17 + side + 3) * 2f - 1f);

    // Print index of a trail, if that step left one.
    bool StepAt(Walker walker, int index, out Step step)
    {
      step = default;
      if (TrackNoise.Hash(index, 7, walker.Seed) >= StepChance) return false;
      // Even steps are the right foot. The track's u runs to its left, so the right foot is on the negative side, and
      // each foot's toe turns out, away from the other.
      bool left = (index & 1) != 0;
      float side = left ? 1f : -1f;
      step.Left = left;
      step.S = index * walker.Stride + (TrackNoise.Hash(index, 8, walker.Seed) * 2f - 1f) * StepJitter;
      step.U = walker.Offset + side * walker.StepWidth * 0.5f + (TrackNoise.Hash(index, 9, walker.Seed) * 2f - 1f) * StepJitter;
      float angle = ToeOut * (1f + TrackNoise.Hash(index, 10, walker.Seed)) * Mathf.Deg2Rad * side;
      step.ToeU = Mathf.Sin(angle);
      step.ToeS = Mathf.Cos(angle);
      step.Look = (int)(TrackNoise.Hash(index, 11, walker.Seed) * 1024f);
      // Walking the other way is the same pattern turned round about the trail's line: each foot stays the same foot.
      if (walker.Reverse)
      {
        step.U = 2f * walker.Offset - step.U;
        step.ToeU = -step.ToeU;
        step.ToeS = -step.ToeS;
      }
      step.Age = Mathf.Clamp01(walker.Age + (TrackNoise.Hash(index, 12, walker.Seed) - 0.5f) * 0.2f);
      return true;
    }

    // The impression of a trail's prints at a point: how far its shade presses the ground in (positive) or up.
    float Pressed(int spline, int w, float u, float s)
    {
      var walker = _walkers[w];
      Vector2 size = walker.Extent;
      if (size.x <= 0f || size.y <= 0f) return 0f;
      int k = Mathf.FloorToInt(s / walker.Stride);
      int reach = Mathf.CeilToInt(size.y / walker.Stride) + 1;
      float best = 0f;
      for (int c = k - reach; c <= k + reach; c++)
      {
        if (!StepAt(walker, c, out var step)) continue;
        var stamp = walker.Stamps[step.Look % walker.Stamps.Length];
        if (stamp == null || !_strength.TryGetValue((spline, w, c), out float strength) || strength <= 0f) continue;
        float du = u - step.U, ds = s - step.S;
        // The walker's right, facing the toe, in the track's frame (u to the left of s).
        float rightU = -step.ToeS, rightS = step.ToeU;
        float across = (du * rightU + ds * rightS) / size.x;
        float along = (du * step.ToeU + ds * step.ToeS) / size.y;
        if (Mathf.Abs(across) >= 0.5f || Mathf.Abs(along) >= 0.5f) continue;
        // Drawn as the right foot; the left foot is its mirror.
        float px = step.Left ? 0.5f - across : 0.5f + across;
        float pressed = stamp.Pressed(px, along + 0.5f) * walker.Depth * (1f - step.Age) * strength;
        if (Mathf.Abs(pressed) > Mathf.Abs(best)) best = pressed;
      }
      return best;
    }

    const string PrintsName = "__TrackPrints";

    // The marks hang under a hidden root that is never saved. The projectors themselves carry no flags: URP finds the
    // decals it draws by scanning the scene whenever it rebuilds its decal system, and that scan skips anything flagged
    // not to be saved.
    /// <summary>Removes every mark the track has laid; they come back when the track is next drawn.</summary>
    public void ClearPrints()
    {
      for (int i = transform.childCount - 1; i >= 0; i--)
      {
        var child = transform.GetChild(i);
        if (child.name.StartsWith(PrintsName)) DestroyImmediate(child.gameObject);
      }
      _strength.Clear();
      _crackStrength.Clear();
    }

    /// <summary>
    /// Lays the foot marks of every trail along one of the track's splines, given as a polyline in the ground plane
    /// (<paramref name="x"/>, <paramref name="z"/>, with the distance along it at each point): each on the terrain under
    /// it, as the surface there takes marks (<paramref name="surfaces"/> names it; without, none is drawn). They are
    /// rebuilt with the track and never saved. Call after <see cref="Prepare"/>.
    /// </summary>
    public void LayPrints(int spline, float[] x, float[] z, float[] along, float total, IMarkSurfaces? surfaces)
    {
      var root = transform.Find(PrintsName + spline);
      if (root != null) DestroyImmediate(root.gameObject);
      foreach (var key in new List<(int, int, int)>(_strength.Keys)) if (key.Item1 == spline) _strength.Remove(key);
      foreach (var key in new List<(int, int, int)>(_crackStrength.Keys)) if (key.Item1 == spline) _crackStrength.Remove(key);
      if ((_walkers.Count == 0 && _cracks.Length == 0) || surfaces == null) return;
      root = new GameObject(PrintsName + spline) { hideFlags = HideFlags.HideAndDontSave }.transform;
      root.SetParent(transform, false);
      LayCracks(root, spline, x, z, along, total, surfaces);
      for (int w = 0; w < _walkers.Count; w++)
      {
        var walker = _walkers[w];
        int count = Mathf.FloorToInt(total / walker.Stride) + 1;
        for (int c = 0; c <= count; c++)
        {
          if (!StepAt(walker, c, out var step) || step.S < 0f || step.S > total) continue;
          float fade = Mathf.SmoothStep(0f, 1f, step.S / Mathf.Max(EndFade, 0.01f)) *
                       Mathf.SmoothStep(0f, 1f, (total - step.S) / Mathf.Max(EndFade, 0.01f));
          if (fade <= 0.05f) continue;
          Frame(x, z, along, step.S, out var point, out var dir);
          var acrossDir = new Vector3(-dir.z, 0f, dir.x);
          var at = point + acrossDir * step.U;
          var toe = acrossDir * step.ToeU + dir * step.ToeS;
          var normal = Ground(ref at, out var collider);
          var surface = surfaces.Resolve(collider, at, out float share);
          if (surface == null || surface.MarkMaterial == null) continue;
          float strength = MarkLook.Fade(surface, share, 0f);
          if (strength <= 0.01f) continue;
          _strength[(spline, w, c)] = strength;
          var projector = MarkLook.Create(root);
          MarkLook.Place(projector, at, normal, toe, step.Left, surface, walker.Print, walker.Size, null, step.Look);
          projector.fadeFactor = strength * fade * (1f - step.Age * 0.85f);
          projector.gameObject.SetActive(true);
        }
      }
    }

    // The crack stretches along every rut edge, each a foot mark of CrackMarks pointing along the track with its cracks
    // running outward: mirrored where outward is to the track's left.
    void LayCracks(Transform root, int spline, float[] x, float[] z, float[] along, float total, IMarkSurfaces surfaces)
    {
      if (_cracks.Length == 0 || CrackMarks == null) return;
      Vector2 size = _crackSize;
      float step = Mathf.Max(CrackSpacing, 0.05f);
      int count = Mathf.CeilToInt(total / step) + 1;
      for (int e = 0; e < Edges.Length; e++)
      for (int k = -1; k <= count; k++)
      {
        if (!CrackAt(e, k, out float centre, out int look) || centre < 0f || centre > total) continue;
        float fade = Mathf.SmoothStep(0f, 1f, centre / Mathf.Max(EndFade, 0.01f)) *
                     Mathf.SmoothStep(0f, 1f, (total - centre) / Mathf.Max(EndFade, 0.01f));
        if (fade <= 0.05f) continue;
        Frame(x, z, along, centre, out var point, out var dir);
        var acrossDir = new Vector3(-dir.z, 0f, dir.x);
        float middle = EdgeAt(e, centre) + Edges[e].Out * (0.5f - CrackEdge) * size.x;
        var at = point + acrossDir * middle;
        var normal = Ground(ref at, out var collider);
        var surface = surfaces.Resolve(collider, at, out float share);
        if (surface == null || surface.MarkMaterial == null) continue;
        float strength = MarkLook.Fade(surface, share, 0f);
        if (strength <= 0.01f) continue;
        _crackStrength[(spline, e, k)] = strength;
        var projector = MarkLook.Create(root);
        MarkLook.Place(projector, at, normal, dir, Edges[e].Out > 0, surface, CrackMarks, Mathf.Max(CrackScale, 0.05f), null, look);
        projector.fadeFactor = strength * fade;
        projector.gameObject.SetActive(true);
      }
    }

    // The point at a distance along a polyline and the way it runs there, in the ground plane.
    static void Frame(float[] x, float[] z, float[] along, float s, out Vector3 point, out Vector3 dir)
    {
      int i = 0;
      while (i + 2 < along.Length && along[i + 1] < s) i++;
      float len = Mathf.Max(along[i + 1] - along[i], 1e-5f);
      float t = Mathf.Clamp01((s - along[i]) / len);
      point = new Vector3(Mathf.Lerp(x[i], x[i + 1], t), 0f, Mathf.Lerp(z[i], z[i + 1], t));
      dir = new Vector3(x[i + 1] - x[i], 0f, z[i + 1] - z[i]).normalized;
    }

    // Puts a point on the terrain under it and returns the ground's normal there; up where no terrain is.
    static Vector3 Ground(ref Vector3 point, out Collider? collider)
    {
      collider = null;
      foreach (var terrain in Terrain.activeTerrains)
      {
        var origin = terrain.transform.position;
        var size = terrain.terrainData.size;
        float nx = (point.x - origin.x) / size.x, nz = (point.z - origin.z) / size.z;
        if (nx < 0f || nx > 1f || nz < 0f || nz > 1f) continue;
        point.y = terrain.SampleHeight(point) + origin.y;
        collider = terrain.GetComponent<TerrainCollider>();
        return terrain.terrainData.GetInterpolatedNormal(nx, nz);
      }
      return Vector3.up;
    }
  }
}
