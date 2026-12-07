using System;
using UnityEditor;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    [CustomEditor(typeof(Leg))]
    public class LegEditor : Editor
    {
        private const int MinBones = 3;
        private const float ArcRadius = 0.5f;
        private const float HandleSize = 0.08f;
        private const float DottedLineSize = 4f;
        private const float LimitedFill = 0.2f;
        private const float OpenFill = 0.06f;
        private const float MinSegmentSqr = 1e-8f;

        private static readonly Color BendColor = new Color(1f, 0.6f, 0.1f);
        private static readonly Color SwingColor = new Color(0.95f, 0.3f, 0.3f);
        private static readonly Color SideColor = new Color(0.3f, 0.85f, 0.4f);
        private static readonly Color OpenColor = new Color(0.6f, 0.6f, 0.6f);

        private SerializedProperty _joints;
        private SerializedProperty _restAim;
        private SerializedProperty _restBendNormal;

        private void OnEnable()
        {
            _joints = serializedObject.FindProperty("_joints");
            _restAim = serializedObject.FindProperty("_restAim");
            _restBendNormal = serializedObject.FindProperty("_restBendNormal");
        }

        private void OnSceneGUI()
        {
            Leg leg = (Leg)target;
            if (!leg.IsValid) return;
            ReadOnlySpan<Transform> bones = leg.Bones;
            if (bones.Length < MinBones) return;
            serializedObject.Update();
            DrawRoot(leg, bones);
            DrawKnees(leg, bones);
            serializedObject.ApplyModifiedProperties();
        }

        private static bool DrawRange(Vector3 center, Vector3 axis, Vector3 from, Vector2 range, float max, float radius, Color color, out Vector2 moved)
        {
            bool limited = range.x > -max || range.y < max;
            DrawFan(center, axis, Quaternion.AngleAxis(range.x, axis) * from, range.y - range.x, radius, limited ? color : OpenColor, limited);
            moved = range;
            bool changed = false;
            Vector3 low = center + Quaternion.AngleAxis(range.x, axis) * from * radius;
            Vector3 high = center + Quaternion.AngleAxis(range.y, axis) * from * radius;
            Handles.DrawLine(center, low);
            Handles.DrawLine(center, high);
            Handles.Label(low, range.x > -max ? $"{range.x:0}°" : "No limit");
            Handles.Label(high, range.y < max ? $"{range.y:0}°" : "No limit");
            if (DragOnArc(center, axis, from, low, out float dragged))
            {
                moved.x = Mathf.Clamp(dragged, -max, range.y);
                changed = true;
            }
            if (DragOnArc(center, axis, from, high, out dragged))
            {
                moved.y = Mathf.Clamp(dragged, range.x, max);
                changed = true;
            }
            return changed;
        }

        private static void DrawFan(Vector3 center, Vector3 axis, Vector3 from, float angle, float radius, Color color, bool limited)
        {
            Handles.color = new Color(color.r, color.g, color.b, limited ? LimitedFill : OpenFill);
            Handles.DrawSolidArc(center, axis, from, angle, radius);
            Handles.color = color;
            Handles.DrawWireArc(center, axis, from, angle, radius);
        }

        private static bool DragOnArc(Vector3 center, Vector3 axis, Vector3 from, Vector3 position, out float angle)
        {
            EditorGUI.BeginChangeCheck();
            Vector3 handle = Handles.FreeMoveHandle(position, HandleUtility.GetHandleSize(position) * HandleSize, Vector3.zero, Handles.DotHandleCap);
            angle = 0f;
            if (!EditorGUI.EndChangeCheck())
                return false;
            angle = Vector3.SignedAngle(from, Vector3.ProjectOnPlane(handle - center, axis), axis);
            return true;
        }

        private void DrawRoot(Leg leg, ReadOnlySpan<Transform> bones)
        {
            Vector3 root = bones[0].position;
            float radius = Vector3.Distance(root, bones[1].position) * ArcRadius;
            Transform parent = bones[0].parent;
            Quaternion frame = parent != null ? parent.rotation : Quaternion.identity;
            Vector3 aim = frame * leg.RestAim;
            Vector3 normal = frame * leg.RestBendNormal;
            if (aim.sqrMagnitude < MinSegmentSqr || normal.sqrMagnitude < MinSegmentSqr || radius * radius < MinSegmentSqr) return;
            Vector3 sideAxis = Vector3.Cross(aim, normal);
            Handles.color = OpenColor;
            Handles.DrawDottedLine(root, root + aim * radius * 2f, DottedLineSize);
            SerializedProperty joint = _joints.GetArrayElementAtIndex(0);
            SerializedProperty swing = joint.FindPropertyRelative("_swing");
            SerializedProperty side = joint.FindPropertyRelative("_side");
            bool changed = false;
            if (DrawRange(root, normal, aim, swing.vector2Value, Leg.MaxSwing, radius, SwingColor, out Vector2 movedSwing))
            {
                swing.vector2Value = movedSwing;
                changed = true;
            }
            if (DrawRange(root, sideAxis, aim, side.vector2Value, Leg.MaxSide, radius, SideColor, out Vector2 movedSide))
            {
                side.vector2Value = movedSide;
                changed = true;
            }
            if (!changed || _restAim.vector3Value != Vector3.zero) return;
            _restAim.vector3Value = leg.RestAim;
            _restBendNormal.vector3Value = leg.RestBendNormal;
        }

        private void DrawKnees(Leg leg, ReadOnlySpan<Transform> bones)
        {
            ReadOnlySpan<Vector3> normals = leg.SegmentNormals;
            for (int i = 1; i < bones.Length - 1; i++)
            {
                Vector3 joint = bones[i].position;
                Vector3 previous = joint - bones[i - 1].position;
                float length = Vector3.Distance(joint, bones[i + 1].position);
                if (previous.sqrMagnitude < MinSegmentSqr || length * length < MinSegmentSqr) continue;
                SerializedProperty swing = _joints.GetArrayElementAtIndex(i).FindPropertyRelative("_swing");
                Vector3 normal = bones[i - 1].rotation * normals[i - 1];
                if (DrawRange(joint, normal, previous.normalized, swing.vector2Value, LegIK.MaxBend, length * ArcRadius, BendColor, out Vector2 moved))
                    swing.vector2Value = moved;
            }
        }
    }
}
