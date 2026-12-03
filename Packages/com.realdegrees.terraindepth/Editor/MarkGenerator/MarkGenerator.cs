#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TerrainDepth.Marks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainDepth.Editor
{
  /// <summary>
  /// Generates a <see cref="MarkRecipe"/>'s textures and writes them into its mark shapes. A mark is a shape pressed into
  /// the ground, seen from above with its front up and drawn as a right foot: a crumbly floor, firm walls, its tread (from
  /// how low each part of a mesh's underside sits), a lip of ground pushed up and broken into clumps around it, and
  /// cracks running out from its edge, seeded per look. The shade is a multiplier around mid grey (the ground keeps its
  /// own colour) and the normal is the impression.
  /// </summary>
  static class MarkGenerator
  {
    const float PixelsPerMetre = 985f;
    const int Pad = 112, BrakePad = 176;
    // The darkest shade a mark takes, so a crack at full strength never turns the ground black.
    const float ShadeFloor = 0.12f;

    sealed class Field
    {
      public readonly int W, H;
      public readonly float[] V;
      public Field(int w, int h) { W = w; H = h; V = new float[w * h]; }
      public float this[int x, int y] { get => V[y * W + x]; set => V[y * W + x] = value; }
    }

    public static string Run(MarkRecipe recipe)
    {
      var (inside, tread) = recipe.Sole != null ? FromMesh(recipe) : FromOutline(recipe);
      if (recipe.Mirror) { Flip(inside); Flip(tread); }
      string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(recipe))!.Replace('\\', '/');
      var variants = new List<(string Suffix, int Pad, bool Brake, Func<float, float> Keep, Func<MarkShape?> Get, Action<MarkShape> Set)>
      {
        ("", Pad, false, _ => 1f, () => recipe.Shape, s => recipe.Shape = s),
      };
      if (recipe.Front) variants.Add(("_Front", Pad, false, t => 1f - Smooth(0.42f, 0.6f, t), () => recipe.FrontShape, s => recipe.FrontShape = s));
      if (recipe.Heel) variants.Add(("_Heel", Pad, false, t => Smooth(0.55f, 0.72f, t), () => recipe.HeelShape, s => recipe.HeelShape = s));
      if (recipe.Brake) variants.Add(("_Brake", BrakePad, true, _ => 1f, () => recipe.BrakeShape, s => recipe.BrakeShape = s));

      int written = 0;
      foreach (var variant in variants)
      {
        var paddedInside = PadField(inside, variant.Pad);
        var paddedTread = PadField(tread, variant.Pad);
        // How far from the front each row lies, 0 at the front of the shape and 1 at its back.
        var keep = new Field(paddedInside.W, paddedInside.H);
        for (int y = 0; y < keep.H; y++)
        {
          float fromFront = (keep.H - 1 - y - variant.Pad + 0.5f) / inside.H;
          for (int x = 0; x < keep.W; x++) keep[x, y] = variant.Keep(fromFront);
        }
        var looks = new List<(string Shade, string Normal)>();
        for (int look = 1; look <= recipe.Looks; look++)
        {
          int seed = recipe.Seed + 1000 * look + (variant.Brake ? 300 : 0);
          string stem = $"{folder}/{recipe.name}{variant.Suffix}{look}";
          Write(recipe, paddedInside, paddedTread, keep, seed, variant.Brake, stem);
          looks.Add((stem + "_Albedo.png", stem + "_Normal.png"));
          written++;
        }
        foreach (var (shade, normal) in looks)
        {
          Import(shade, false);
          Import(normal, true);
        }
        var shape = variant.Get();
        if (shape == null)
        {
          shape = ScriptableObject.CreateInstance<MarkShape>();
          AssetDatabase.CreateAsset(shape, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{recipe.name}{variant.Suffix} Shape.asset"));
          variant.Set(shape);
        }
        var so = new SerializedObject(shape);
        var list = so.FindProperty("looks");
        list.arraySize = looks.Count;
        for (int i = 0; i < looks.Count; i++)
        {
          list.GetArrayElementAtIndex(i).FindPropertyRelative("shade").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(looks[i].Shade);
          list.GetArrayElementAtIndex(i).FindPropertyRelative("normal").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(looks[i].Normal);
        }
        so.FindProperty("size").vector2Value = new Vector2(paddedInside.W, paddedInside.H) / PixelsPerMetre;
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssetIfDirty(shape);
      }
      EditorUtility.SetDirty(recipe);
      AssetDatabase.SaveAssetIfDirty(recipe);
      return $"{recipe.name}: {written} looks over {variants.Count} variant(s), {inside.W}x{inside.H} px shape";
    }

    // The shape from a mesh's underside: for every pixel seen from above, the lowest point of the mesh over it. Every
    // pixel within the contact depth of the lowest point presses, the lower the deeper.
    static (Field, Field) FromMesh(MarkRecipe recipe)
    {
      var scene = EditorSceneManager.NewPreviewScene();
      var baked = new List<Mesh>();
      try
      {
        var instance = (GameObject)UnityEngine.Object.Instantiate(recipe.Sole!);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance, scene);
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var renderer in instance.GetComponentsInChildren<Renderer>())
        {
          Mesh? mesh = null;
          Matrix4x4 toWorld = renderer.transform.localToWorldMatrix;
          if (renderer is SkinnedMeshRenderer skinned)
          {
            mesh = new Mesh();
            skinned.BakeMesh(mesh, true);
            baked.Add(mesh);
            toWorld = Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one);
          }
          else if (renderer.TryGetComponent(out MeshFilter filter))
          {
            mesh = filter.sharedMesh;
          }
          if (mesh == null) continue;
          int offset = vertices.Count;
          foreach (var v in mesh.vertices) vertices.Add(toWorld.MultiplyPoint3x4(v));
          foreach (var t in mesh.triangles) triangles.Add(offset + t);
        }
        if (triangles.Count == 0) throw new InvalidOperationException($"{recipe.Sole!.name} has no meshes.");

        var min = vertices[0];
        var max = vertices[0];
        foreach (var v in vertices) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        int w = Mathf.CeilToInt((max.x - min.x) * PixelsPerMetre) + 4, h = Mathf.CeilToInt((max.z - min.z) * PixelsPerMetre) + 4;
        var lowest = new float[w * h];
        Array.Fill(lowest, float.MaxValue);
        Vector2 Pixel(Vector3 v) => new((v.x - min.x) * PixelsPerMetre + 2f, (v.z - min.z) * PixelsPerMetre + 2f);
        for (int t = 0; t < triangles.Count; t += 3)
        {
          var a = vertices[triangles[t]]; var b = vertices[triangles[t + 1]]; var c = vertices[triangles[t + 2]];
          Vector2 pa = Pixel(a), pb = Pixel(b), pc = Pixel(c);
          float area = (pb.x - pa.x) * (pc.y - pa.y) - (pc.x - pa.x) * (pb.y - pa.y);
          if (Mathf.Abs(area) < 1e-8f) continue;
          int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x))));
          int x1 = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
          int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y))));
          int y1 = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y))));
          for (int y = y0; y <= y1; y++)
          for (int x = x0; x <= x1; x++)
          {
            float px = x + 0.5f, py = y + 0.5f;
            float wa = ((pb.x - px) * (pc.y - py) - (pc.x - px) * (pb.y - py)) / area;
            float wb = ((pc.x - px) * (pa.y - py) - (pa.x - px) * (pc.y - py)) / area;
            float wc = 1f - wa - wb;
            if (wa < 0f || wb < 0f || wc < 0f) continue;
            float height = wa * a.y + wb * b.y + wc * c.y;
            int i = y * w + x;
            if (height < lowest[i]) lowest[i] = height;
          }
        }

        // Only one side of a pair: the right foot is on the right, seen from above (+X).
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
          if (recipe.Side == MarkSide.Right ? x < w / 2 : recipe.Side == MarkSide.Left && x >= w / 2)
            lowest[y * w + x] = float.MaxValue;
        float floor = lowest.Min(), contact = Mathf.Max(recipe.ContactCm / 100f, 0.001f);
        var inside = new Field(w, h);
        var tread = new Field(w, h);
        for (int i = 0; i < w * h; i++)
        {
          float depth = lowest[i] == float.MaxValue ? 0f : Mathf.Clamp01((floor + contact - lowest[i]) / contact);
          inside.V[i] = depth > 0f ? 1f : 0f;
          tread.V[i] = depth;
        }
        var (croppedInside, croppedTread) = Trim(inside, tread, 4);
        return (Blur(croppedInside, 2f), croppedTread);
      }
      finally
      {
        EditorSceneManager.ClosePreviewScene(scene);
        foreach (var mesh in baked) UnityEngine.Object.DestroyImmediate(mesh);
      }
    }

    // Both fields cut down to the pressing part's bounds, with a margin.
    static (Field, Field) Trim(Field inside, Field tread, int margin)
    {
      int minX = inside.W, minY = inside.H, maxX = -1, maxY = -1;
      for (int y = 0; y < inside.H; y++)
      for (int x = 0; x < inside.W; x++)
        if (inside[x, y] > 0f) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
      if (maxX < 0) throw new InvalidOperationException("Nothing of the mesh lies within the contact depth.");
      minX = Math.Max(0, minX - margin); minY = Math.Max(0, minY - margin);
      maxX = Math.Min(inside.W - 1, maxX + margin); maxY = Math.Min(inside.H - 1, maxY + margin);
      var a = new Field(maxX - minX + 1, maxY - minY + 1);
      var b = new Field(a.W, a.H);
      for (int y = 0; y < a.H; y++)
      for (int x = 0; x < a.W; x++)
      {
        a[x, y] = inside[minX + x, minY + y];
        b[x, y] = tread[minX + x, minY + y];
      }
      return (a, b);
    }

    // The shape from a drawn outline: white or opaque where it presses, grey for shallower.
    static (Field, Field) FromOutline(MarkRecipe recipe)
    {
      if (recipe.Outline == null) throw new InvalidOperationException("The recipe has neither a sole nor an outline.");
      int w = Mathf.Max(8, Mathf.RoundToInt(recipe.OutlineSize.x * PixelsPerMetre));
      int h = Mathf.Max(8, Mathf.RoundToInt(recipe.OutlineSize.y * PixelsPerMetre));
      var image = MarkImage.Read(recipe.Outline, w, h);
      var inside = new Field(w, h);
      var tread = new Field(w, h);
      for (int i = 0; i < w * h; i++)
      {
        float grey = (image[0][i] + image[1][i] + image[2][i]) / 3f * image[3][i];
        inside.V[i] = grey > 0.05f ? 1f : 0f;
        tread.V[i] = grey;
      }
      return (Blur(inside, 2f), tread);
    }

    // One look of a mark: its shade and its impression, written beside the recipe.
    static void Write(MarkRecipe recipe, Field inside, Field tread, Field keep, int seed, bool brake, string stem)
    {
      int w = inside.W, h = inside.H, n = w * h;
      var rng = new System.Random(seed);
      var grain = Noise(w, h, 6, seed);
      var blotch = Noise(w, h, 28, seed + 1);
      var crumb = Noise(w, h, 7, seed + 2);
      var soft = Blur(inside, 2.5f);

      // Firm walls a couple of pixels wide, the floor uneven where the ground crumbled under it.
      var depth = new float[n];
      var groove = new float[n];
      for (int i = 0; i < n; i++)
      {
        float floor = soft.V[i] * (0.85f + 0.25f * blotch.V[i]) * (0.92f + 0.16f * crumb.V[i]) * keep.V[i] * (brake ? 1.4f : 1f);
        float lug = tread.V[i];
        depth[i] = floor * (0.72f + 0.28f * lug);
        groove[i] = (1f - lug) * inside.V[i] * keep.V[i];
      }

      // The band of ground just outside the edge, pushed up: a low lip broken along its length, and clumps on it.
      var band = Blur(inside, brake ? 11f : 7f);
      float bandMax = 1e-6f;
      for (int i = 0; i < n; i++) { band.V[i] = Mathf.Clamp01(band.V[i] - inside.V[i]); bandMax = Mathf.Max(bandMax, band.V[i]); }
      var lipNoise = Noise(w, h, 9, seed + 3);
      var clumpNoise = Noise(w, h, 5, seed + 4);
      float clumpFrom = Mathf.Lerp(0.78f, 0.4f, recipe.Clumps) - (brake ? 0.1f : 0f);
      var cracks = Cracks(recipe, inside, rng, brake);

      var height = new float[n];
      var shade = new float[n];
      var alpha = new float[n];
      for (int i = 0; i < n; i++)
      {
        float b = band.V[i] / bandMax;
        float lip = b * (0.4f + 0.6f * lipNoise.V[i]) * keep.V[i];
        float clumps = Smooth(clumpFrom, clumpFrom + 0.23f, clumpNoise.V[i]) * b * keep.V[i];
        float crack = cracks.V[i] * (1f - inside.V[i]) * keep.V[i];
        height[i] = lip * (brake ? 0.18f : 0.12f) + clumps * (brake ? 0.38f : 0.28f) - depth[i] - crack * (brake ? 1.3f : 1f);
        shade[i] = Mathf.Clamp01(0.5f - 0.06f * depth[i] - 0.025f * groove[i] - 0.22f * crack + 0.015f * clumps + 0.015f * (grain.V[i] - 0.5f));
        alpha[i] = Mathf.Clamp01(soft.V[i] * (0.85f + 0.25f * grain.V[i]) * keep.V[i] + crack * 0.9f + clumps * 0.35f + lip * 0.2f);
      }

      // Shade and impression drawn at the recipe's contrast; the impression's normal from the height's slope.
      float contrast = recipe.Contrast, strength = 14f * contrast;
      MarkImage.WritePng(stem + "_Albedo.png", w, h, i =>
      {
        float s = Mathf.Clamp(0.5f + contrast * (shade[i] - 0.5f), ShadeFloor, 1f);
        return new Color(s, s, s, alpha[i]);
      });
      MarkImage.WritePng(stem + "_Normal.png", w, h, i =>
      {
        int x = i % w, y = i / w;
        float dx = (height[y * w + Math.Min(x + 1, w - 1)] - height[y * w + Math.Max(x - 1, 0)]) * 0.5f;
        float dy = (height[Math.Min(y + 1, h - 1) * w + x] - height[Math.Max(y - 1, 0) * w + x]) * 0.5f;
        var normal = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
        return new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
      });
    }

    // Hairline cracks running out from the mark's edge: each starts on the edge, heads outward and wanders, thinning
    // toward its end, and some fork. A braking foot's are more, longer, wider and fork more.
    static Field Cracks(MarkRecipe recipe, Field inside, System.Random rng, bool brake)
    {
      int w = inside.W, h = inside.H;
      var lines = new Field(w, h);
      var soft = Blur(inside, 6f);
      var edge = new List<int>();
      for (int i = 0; i < w * h; i++) if (inside.V[i] > 0.35f && inside.V[i] < 0.65f) edge.Add(i);
      if (edge.Count == 0) return lines;
      float cm = PixelsPerMetre / 100f;
      int count = rng.Next(recipe.Cracks.x, Math.Max(recipe.Cracks.x, recipe.Cracks.y) + 1);
      if (brake) count = Mathf.RoundToInt(count * 1.6f);

      void Crack(ref float x, ref float y, ref float angle, float outward, float length, float strength, float width)
      {
        const float step = 3f;
        int steps = Mathf.Max(1, (int)(length / step));
        for (int i = 0; i < steps; i++)
        {
          // Wanders, but keeps heading away from the mark.
          angle += Gauss(rng) * 0.25f + 0.12f * Mathf.DeltaAngle(angle * Mathf.Rad2Deg, outward * Mathf.Rad2Deg) * Mathf.Deg2Rad;
          float nx = x + Mathf.Cos(angle) * step, ny = y + Mathf.Sin(angle) * step;
          float progress = i * step / length;
          Segment(lines, x, y, nx, ny, strength * (1f - 0.6f * progress), Mathf.Max(1f, width * (1f - 0.6f * progress)));
          x = nx;
          y = ny;
        }
      }

      for (int c = 0; c < count; c++)
      {
        int start = edge[rng.Next(edge.Count)];
        float x = start % w, y = start / w;
        int sx = Mathf.Clamp((int)x, 1, w - 2), sy = Mathf.Clamp((int)y, 1, h - 2);
        float gx = soft[sx + 1, sy] - soft[sx - 1, sy], gy = soft[sx, sy + 1] - soft[sx, sy - 1];
        float outward = Mathf.Atan2(-gy, -gx);
        float length = Mathf.Lerp(recipe.CrackLengthCm.x, recipe.CrackLengthCm.y, (float)rng.NextDouble()) * cm * (brake ? 1.4f : 1f);
        float strength = Mathf.Lerp(0.7f, 1f, (float)rng.NextDouble());
        float width = Mathf.Lerp(recipe.CrackWidthCm.x, recipe.CrackWidthCm.y, (float)rng.NextDouble()) * cm * (brake ? 1.45f : 1f);
        float angle = outward + Gauss(rng) * 0.3f;
        Crack(ref x, ref y, ref angle, outward, length * 0.5f, strength, width);
        float mx = x, my = y, ma = angle;
        Crack(ref x, ref y, ref angle, outward, length * 0.5f, strength * 0.7f, width * 0.6f);
        int forks = rng.Next(brake ? 1 : 0, brake ? 4 : 3);
        for (int f = 0; f < forks; f++)
        {
          float fx = mx, fy = my, fa = ma + (rng.Next(2) == 0 ? -1f : 1f) * Mathf.Lerp(0.5f, 1f, (float)rng.NextDouble());
          Crack(ref fx, ref fy, ref fa, outward, length * Mathf.Lerp(0.25f, 0.5f, (float)rng.NextDouble()), strength * 0.6f, width * 0.5f);
        }
      }
      return Blur(lines, 1f);
    }

    // An anti-aliased line of a width, its value kept where it is the strongest.
    static void Segment(Field field, float ax, float ay, float bx, float by, float value, float width)
    {
      float half = width * 0.5f;
      int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - half - 1)), x1 = Mathf.Min(field.W - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + half + 1));
      int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, by) - half - 1)), y1 = Mathf.Min(field.H - 1, Mathf.CeilToInt(Mathf.Max(ay, by) + half + 1));
      float dx = bx - ax, dy = by - ay, length2 = Mathf.Max(dx * dx + dy * dy, 1e-6f);
      for (int y = y0; y <= y1; y++)
      for (int x = x0; x <= x1; x++)
      {
        float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / length2);
        float ex = x - (ax + dx * t), ey = y - (ay + dy * t);
        float cover = Mathf.Clamp01(half + 0.5f - Mathf.Sqrt(ex * ex + ey * ey));
        float v = value * cover;
        if (v > field[x, y]) field[x, y] = v;
      }
    }

    // Seeded value noise, 0 to 1: random values on a coarse grid, smoothly interpolated.
    static Field Noise(int w, int h, int cell, int seed)
    {
      var rng = new System.Random(seed);
      int gw = Math.Max(2, Mathf.RoundToInt((float)w / cell)) + 2, gh = Math.Max(2, Mathf.RoundToInt((float)h / cell)) + 2;
      var grid = new float[gw * gh];
      for (int i = 0; i < grid.Length; i++) grid[i] = (float)rng.NextDouble();
      var field = new Field(w, h);
      float sx = (gw - 2f) / w, sy = (gh - 2f) / h;
      for (int y = 0; y < h; y++)
      for (int x = 0; x < w; x++)
      {
        float gx = x * sx, gy = y * sy;
        int ix = (int)gx, iy = (int)gy;
        float tx = gx - ix, ty = gy - iy;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);
        float a = Mathf.Lerp(grid[iy * gw + ix], grid[iy * gw + ix + 1], tx);
        float b = Mathf.Lerp(grid[(iy + 1) * gw + ix], grid[(iy + 1) * gw + ix + 1], tx);
        field[x, y] = Mathf.Lerp(a, b, ty);
      }
      return field;
    }

    static Field Blur(Field field, float sigma)
    {
      var result = new Field(field.W, field.H);
      var blurred = MarkImage.Blur(field.V, field.W, field.H, Mathf.Max(1, Mathf.RoundToInt(sigma * 0.9f)));
      Array.Copy(blurred, result.V, blurred.Length);
      return result;
    }

    static Field PadField(Field field, int pad)
    {
      var result = new Field(field.W + pad * 2, field.H + pad * 2);
      for (int y = 0; y < field.H; y++)
      for (int x = 0; x < field.W; x++)
        result[x + pad, y + pad] = field[x, y];
      return result;
    }

    static void Flip(Field field)
    {
      for (int y = 0; y < field.H; y++)
      for (int x = 0; x < field.W / 2; x++)
        (field[x, y], field[field.W - 1 - x, y]) = (field[field.W - 1 - x, y], field[x, y]);
    }

    static float Smooth(float a, float b, float x)
    {
      float t = Mathf.Clamp01((x - a) / (b - a));
      return t * t * (3f - 2f * t);
    }

    static float Gauss(System.Random rng)
    {
      double u = 1.0 - rng.NextDouble(), v = rng.NextDouble();
      return (float)(Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2.0 * Math.PI * v));
    }

    static void Import(string path, bool normal)
    {
      AssetDatabase.ImportAsset(path);
      if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return;
      importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
      importer.sRGBTexture = false;
      importer.alphaSource = normal ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
      importer.wrapMode = TextureWrapMode.Clamp;
      importer.SaveAndReimport();
    }
  }
}
