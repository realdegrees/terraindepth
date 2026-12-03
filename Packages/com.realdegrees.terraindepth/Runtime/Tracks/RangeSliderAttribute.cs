using UnityEngine;

namespace TerrainDepth.Tracks
{
  /// <summary>Shows a Vector2 as a from-to range: one slider with two handles between the limits, and the two values.</summary>
  public sealed class RangeSliderAttribute : PropertyAttribute
  {
    public readonly float Min, Max;

    public RangeSliderAttribute(float min, float max)
    {
      Min = min;
      Max = max;
    }
  }

#if UNITY_EDITOR
  [UnityEditor.CustomPropertyDrawer(typeof(RangeSliderAttribute))]
  sealed class RangeSliderDrawer : UnityEditor.PropertyDrawer
  {
    const float FieldWidth = 48f;
    const float Gap = 4f;

    public override UnityEngine.UIElements.VisualElement CreatePropertyGUI(UnityEditor.SerializedProperty property)
    {
      if (property.propertyType != UnityEditor.SerializedPropertyType.Vector2) return null;
      var range = (RangeSliderAttribute)attribute;
      var slider = new UnityEngine.UIElements.MinMaxSlider(preferredLabel ?? property.displayName, property.vector2Value.x,
        property.vector2Value.y, range.Min, range.Max) { tooltip = property.tooltip };
      slider.AddToClassList(UnityEngine.UIElements.BaseField<Vector2>.alignedFieldUssClassName);
      slider.style.flexGrow = 1f;
      slider.style.flexShrink = 1f;
      var from = new UnityEngine.UIElements.FloatField { style = { width = FieldWidth, flexShrink = 0f } };
      var to = new UnityEngine.UIElements.FloatField { style = { width = FieldWidth, flexShrink = 0f } };
      var row = new UnityEngine.UIElements.VisualElement { style = { flexDirection = UnityEngine.UIElements.FlexDirection.Row } };
      row.Add(slider);
      row.Add(from);
      row.Add(to);
      UnityEditor.UIElements.BindingExtensions.BindProperty(slider, property);
      void Show(Vector2 v)
      {
        from.SetValueWithoutNotify(v.x);
        to.SetValueWithoutNotify(v.y);
      }
      Show(property.vector2Value);
      UnityEngine.UIElements.INotifyValueChangedExtensions.RegisterValueChangedCallback(slider, e => Show(e.newValue));
      void Write(float a, float b)
      {
        property.serializedObject.Update();
        property.vector2Value = new Vector2(Mathf.Min(a, b), Mathf.Max(a, b));
        property.serializedObject.ApplyModifiedProperties();
      }
      UnityEngine.UIElements.INotifyValueChangedExtensions.RegisterValueChangedCallback(from, e => Write(e.newValue, property.vector2Value.y));
      UnityEngine.UIElements.INotifyValueChangedExtensions.RegisterValueChangedCallback(to, e => Write(property.vector2Value.x, e.newValue));
      return row;
    }

    public override void OnGUI(Rect position, UnityEditor.SerializedProperty property, GUIContent label)
    {
      var range = (RangeSliderAttribute)attribute;
      if (property.propertyType != UnityEditor.SerializedPropertyType.Vector2)
      {
        UnityEditor.EditorGUI.PropertyField(position, property, label);
        return;
      }
      label = UnityEditor.EditorGUI.BeginProperty(position, label, property);
      var rest = UnityEditor.EditorGUI.PrefixLabel(position, label);
      int indent = UnityEditor.EditorGUI.indentLevel;
      UnityEditor.EditorGUI.indentLevel = 0;
      var value = property.vector2Value;
      float from = value.x, to = value.y;
      var fromRect = new Rect(rest.x, rest.y, FieldWidth, rest.height);
      var toRect = new Rect(rest.xMax - FieldWidth, rest.y, FieldWidth, rest.height);
      var sliderRect = new Rect(fromRect.xMax + Gap, rest.y, toRect.x - fromRect.xMax - Gap * 2f, rest.height);
      UnityEditor.EditorGUI.BeginChangeCheck();
      from = UnityEditor.EditorGUI.FloatField(fromRect, from);
      UnityEditor.EditorGUI.MinMaxSlider(sliderRect, ref from, ref to, range.Min, range.Max);
      to = UnityEditor.EditorGUI.FloatField(toRect, to);
      if (UnityEditor.EditorGUI.EndChangeCheck())
        property.vector2Value = new Vector2(Mathf.Min(from, to), Mathf.Max(from, to));
      UnityEditor.EditorGUI.indentLevel = indent;
      UnityEditor.EditorGUI.EndProperty();
    }
  }
#endif
}
