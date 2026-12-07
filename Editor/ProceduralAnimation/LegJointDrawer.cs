using System;
using UnityEditor;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    [CustomPropertyDrawer(typeof(LegJoint))]
    public class LegJointDrawer : PropertyDrawer
    {
        private const string ArrayMarker = ".Array.data[";
        private const float NumberWidth = 44f;
        private const float Spacing = 4f;

        private static readonly GUIContent RootLabel = new GUIContent("Root");
        private static readonly GUIContent TipLabel = new GUIContent("Tip");
        private static readonly GUIContent SwingLabel = new GUIContent("Aim Swing");
        private static readonly GUIContent SideLabel = new GUIContent("Aim Side");
        private static readonly GUIContent BendLabel = new GUIContent("Bend");

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            int lines = 1;
            if (TryGetIndex(property, out int index, out int count))
                lines += index == 0 ? 2 : index < count - 1 ? 1 : 0;
            return lines * EditorGUIUtility.singleLineHeight + (lines - 1) * EditorGUIUtility.standardVerticalSpacing;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            bool known = TryGetIndex(property, out int index, out int count);
            GUIContent boneLabel = !known ? label : index == 0 ? RootLabel : index == count - 1 ? TipLabel : new GUIContent($"Joint {index}");
            Rect line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.PropertyField(line, property.FindPropertyRelative("_bone"), boneLabel);
            EditorGUI.indentLevel++;
            if (known && index == 0)
            {
                line.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                DrawRange(line, property.FindPropertyRelative("_swing"), SwingLabel, Leg.MaxSwing);
                line.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                DrawRange(line, property.FindPropertyRelative("_side"), SideLabel, Leg.MaxSide);
            }
            else if (known && index < count - 1)
            {
                line.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                DrawRange(line, property.FindPropertyRelative("_swing"), BendLabel, LegIK.MaxBend);
            }
            EditorGUI.indentLevel--;
            EditorGUI.EndProperty();
        }

        private static bool TryGetIndex(SerializedProperty property, out int index, out int count)
        {
            string path = property.propertyPath;
            int marker = path.LastIndexOf(ArrayMarker, StringComparison.Ordinal);
            index = 0;
            count = 0;
            if (marker < 0 || !path.EndsWith("]")) return false;
            int start = marker + ArrayMarker.Length;
            if (!int.TryParse(path.Substring(start, path.Length - start - 1), out index)) return false;
            SerializedProperty array = property.serializedObject.FindProperty(path.Substring(0, marker));
            if (array == null || !array.isArray) return false;
            count = array.arraySize;
            return true;
        }

        private static void DrawRange(Rect rect, SerializedProperty range, GUIContent label, float max)
        {
            Rect field = EditorGUI.PrefixLabel(rect, label);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            Rect low = new Rect(field.x, field.y, NumberWidth, field.height);
            Rect high = new Rect(field.xMax - NumberWidth, field.y, NumberWidth, field.height);
            Rect slider = new Rect(low.xMax + Spacing, field.y, Mathf.Max(field.width - 2f * (NumberWidth + Spacing), 0f), field.height);
            Vector2 value = range.vector2Value;
            EditorGUI.BeginChangeCheck();
            value.x = EditorGUI.FloatField(low, value.x);
            EditorGUI.MinMaxSlider(slider, ref value.x, ref value.y, -max, max);
            value.y = EditorGUI.FloatField(high, value.y);
            if (EditorGUI.EndChangeCheck())
            {
                float min = Mathf.Clamp(value.x, -max, max);
                range.vector2Value = new Vector2(min, Mathf.Clamp(value.y, min, max));
            }
            EditorGUI.indentLevel = indent;
        }
    }
}
