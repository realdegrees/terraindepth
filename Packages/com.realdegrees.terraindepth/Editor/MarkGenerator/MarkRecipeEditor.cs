#nullable enable
using UnityEditor;
using UnityEngine;

namespace TerrainDepth.Editor
{
  [CustomEditor(typeof(MarkRecipe))]
  sealed class MarkRecipeEditor : UnityEditor.Editor
  {
    string _last = "";

    public override void OnInspectorGUI()
    {
      DrawDefaultInspector();
      EditorGUILayout.Space();
      var recipe = (MarkRecipe)target;
      using (new EditorGUI.DisabledScope(recipe.Sole == null && recipe.Outline == null))
        if (GUILayout.Button("Generate", GUILayout.Height(28)))
        {
          try
          {
            _last = MarkGenerator.Run(recipe);
            Debug.Log($"[MarkGenerator] {_last}");
          }
          catch (System.Exception e)
          {
            _last = e.Message;
            Debug.LogException(e);
          }
        }
      if (_last.Length > 0) EditorGUILayout.HelpBox(_last, MessageType.None);
      if (recipe.Shape != null && recipe.Shape.Looks.Count > 0)
      {
        var rect = GUILayoutUtility.GetAspectRect(2f);
        float w = rect.width / 2f;
        if (recipe.Shape.Looks[0].shade != null)
          EditorGUI.DrawTextureTransparent(new Rect(rect.x, rect.y, w - 2f, rect.height), recipe.Shape.Looks[0].shade, ScaleMode.ScaleToFit);
        if (recipe.Shape.Looks[0].normal != null)
          EditorGUI.DrawPreviewTexture(new Rect(rect.x + w, rect.y, w - 2f, rect.height), recipe.Shape.Looks[0].normal, null, ScaleMode.ScaleToFit);
      }
    }
  }
}
