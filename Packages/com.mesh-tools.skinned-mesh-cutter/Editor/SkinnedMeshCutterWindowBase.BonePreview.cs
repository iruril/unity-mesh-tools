using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace MeshTools.Dismemberment.Editor
{
    public partial class SkinnedMeshCutterWindowBase
    {
        private readonly Dictionary<Transform, (Transform source, bool included)> m_bonePoints
            = new Dictionary<Transform, (Transform, bool)>();
        private SkinnedMeshCutBonePlan m_sceneBonePlan;
        private bool m_sceneBonesDirty;
        private string m_sceneBoneStatus;
        private Vector3 m_boneSeparationNormal;
        private Transform m_lastClickedBone;
        private Vector2 m_lastBoneClickPosition;

        protected bool SceneBonePreviewVisible { get; private set; }

        /// <summary>현재 선택과 출력 설정에 대응하는 원본 본 목록을 제공한다.</summary>
        protected virtual SkinnedMeshCutBonePlan BuildSceneBonePlan() => null;

        /// <summary>씬에서 편집한 원본 Transform 목록을 현재 프리셋에 저장한다.</summary>
        protected virtual void StoreSceneBoneExclusions(Transform[] branches) { }

        /// <summary>벌림 표시를 PART는 1, REMAIN은 -1, 원본 포즈는 0으로 지정한다.</summary>
        protected virtual int SceneBonePreviewSide => 1;

        protected void StartSceneBonePreview()
        {
            if (m_source == null) return;
            GetWindow<SceneView>();
            OpenPosePreview();
            if (StageUtility.GetCurrentStage() != m_previewStage) StageUtility.GoToStage(m_previewStage, false);
            if (!SceneBonePreviewVisible)
            {
                SceneView.duringSceneGui += DrawSceneBones;
                SceneBonePreviewVisible = true;
            }
            m_sceneBonesDirty = true;
            SceneView.RepaintAll();
        }

        protected void StopSceneBonePreview()
        {
            if (!SceneBonePreviewVisible) return;
            SceneView.duringSceneGui -= DrawSceneBones;
            SceneBonePreviewVisible = false;
            m_bonePoints.Clear();
            m_sceneBonePlan = null;
            m_sceneBoneStatus = null;
            m_lastClickedBone = null;
            Repaint();
            SceneView.RepaintAll();
        }

        private void UpdateSceneBonePreview()
        {
            if (!SceneBonePreviewVisible) return;
            if (m_previewStage == null || StageUtility.GetCurrentStage() != m_previewStage
                || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                StopSceneBonePreview();
                return;
            }
            if (!m_sceneBonesDirty || GUIUtility.hotControl != 0 || EditorApplication.isCompiling
                || EditorApplication.isUpdating || EditorApplication.timeSinceStartup - m_previewRequestedAt < 0.25d) return;
            RefreshSceneBones();
        }

        private void RefreshSceneBones()
        {
            m_bonePoints.Clear();
            m_sceneBonePlan = null;
            try
            {
                var plan = BuildSceneBonePlan();
                if (plan == null) { StopSceneBonePreview(); return; }
                bool addedPath = false;
                foreach (var branch in plan.GetBranchInclusion())
                {
                    var source = branch.Key;
                    var clone = m_previewStage.Map(source);
                    if (clone == null)
                    {
                        clone = m_previewStage.IncludePath(source);
                        addedPath = true;
                    }
                    m_bonePoints.Add(clone, (source, branch.Value));
                }
                if (addedPath) m_previewStage.SamplePose(m_poseClip, m_poseTime);
                m_boneSeparationNormal = BuildSettings().Rotation * Vector3.forward;
                m_sceneBonePlan = plan;
                m_sceneBoneStatus = m_bonePoints.Count == 0 ? "표시할 가지가 없습니다." : null;
            }
            catch (Exception error)
            {
                m_bonePoints.Clear();
                m_sceneBoneStatus = error.Message;
            }
            m_sceneBonesDirty = false;
            SceneView.RepaintAll();
        }

        private static readonly Color InclusionColor = new Color(0.43f, 1f, 0.45f);
        private static readonly Color ExclusionColor = new Color(1f, 0.35f, 0.30f);

        private void DrawSceneBones(SceneView view)
        {
            if (m_previewStage == null || StageUtility.GetCurrentStage() != m_previewStage) return;
            // 본은 월드 좌표다. 그리기와 클릭 검사가 같은 좌표계를 사용해야 한다.
            using (WorldHandleScope())
                DrawSceneBoneOverlay(view);
        }

        private void DrawSceneBoneOverlay(SceneView view)
        {
            if (Event.current.type == EventType.MouseMove) view.Repaint();
            var offset = m_showResult && !m_maskBrushEnabled && string.IsNullOrEmpty(m_previewError)
                ? m_boneSeparationNormal * (m_previewSeparation * SceneBonePreviewSide) : Vector3.zero;
            var ev = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (ev.type != EventType.Layout && ev.type != EventType.MouseDown && ev.type != EventType.Repaint) return;
            Transform hovered = m_sceneBonesDirty ? null : PickSceneBone(offset, ev.mousePosition);
            if (HandleBoneClick(ev.GetTypeForControl(control), ev, control, hovered)) ev.Use();
            if (Event.current.type != EventType.Repaint) return;
            var depthTest = Handles.zTest;
            try
            {
                Handles.zTest = CompareFunction.Always;
                if (!m_sceneBonesDirty)
                    foreach (var pair in m_bonePoints)
                    {
                        var bone = pair.Key;
                        if (bone == null) continue;
                        var position = bone.position + offset;
                        var point = HandleUtility.WorldToGUIPointWithDepth(position);
                        if (point.z <= 0f) continue;
                        using (new Handles.DrawingScope(pair.Value.included ? InclusionColor : ExclusionColor))
                        {
                            if (bone.parent != null && m_bonePoints.ContainsKey(bone.parent))
                                Handles.DrawAAPolyLine(2f, bone.parent.position + offset, position);
                            float radius = HandleUtility.GetHandleSize(position) * 0.055f;
                            if (pair.Value.included) Handles.DrawSolidDisc(position, view.camera.transform.forward, radius);
                            else Handles.DrawWireDisc(position, view.camera.transform.forward, radius);
                            if (bone == hovered)
                                using (new Handles.DrawingScope(Color.white))
                                    Handles.DrawWireDisc(position, view.camera.transform.forward, radius * 2.2f);
                        }
                    }
            }
            finally { Handles.zTest = depthTest; }

            Handles.BeginGUI();
            try
            {
                string detail = m_sceneBonesDirty ? "계산 중…" : m_sceneBoneStatus;
                if (hovered != null) detail = hovered.name;
                GUI.Box(new Rect(12f, 12f, 158f, 24f), GUIContent.none, EditorStyles.helpBox);
                EditorGUI.DrawRect(new Rect(20f, 20f, 9f, 9f), InclusionColor);
                GUI.Label(new Rect(33f, 15f, 62f, 18f), "포함 가지");
                EditorGUI.DrawRect(new Rect(95f, 20f, 9f, 9f), ExclusionColor);
                GUI.Label(new Rect(108f, 15f, 61f, 18f), "제외 가지");
                if (detail != null)
                {
                    var content = new GUIContent(detail);
                    float available = Mathf.Max(80f, view.position.width - 24f);
                    float w = Mathf.Min(available, EditorStyles.helpBox.CalcSize(content).x + 12f);
                    GUI.Box(new Rect(12f, 38f, w, EditorStyles.helpBox.CalcHeight(content, w) + 4f), content, EditorStyles.helpBox);
                }
            }
            finally { Handles.EndGUI(); }
        }

        private bool HandleBoneClick(EventType controlEvent, Event ev, int control, Transform hovered)
        {
            if (hovered == null || ev.alt || m_maskBrushEnabled || Tools.current == Tool.View || GUIUtility.hotControl != 0) return false;
            if (controlEvent == EventType.Layout) HandleUtility.AddControl(control, 0f);
            if (controlEvent != EventType.MouseDown || ev.button != 0 || HandleUtility.nearestControl != control) return false;
            try
            {
                var point = m_bonePoints[hovered];
                StoreSceneBoneExclusions(m_sceneBonePlan.SetBranchIncluded(point.source, !point.included));
                m_lastClickedBone = hovered;
                m_lastBoneClickPosition = ev.mousePosition;
                MarkPreviewDirty();
                RefreshSceneBones();
            }
            catch (Exception error) { ShowNotification(new GUIContent(error.Message)); }
            Repaint();
            return true;
        }

        private Transform PickSceneBone(Vector3 offset, Vector2 mouse)
        {
            Transform nearest = null;
            const float hitRadiusSquared = 64f;
            float bestDistance = hitRadiusSquared;
            float bestDepth = float.PositiveInfinity;
            int bestId = int.MaxValue;
            foreach (var pair in m_bonePoints)
            {
                if (pair.Key == null) continue;
                var point = HandleUtility.WorldToGUIPointWithDepth(pair.Key.position + offset);
                float distance = ((Vector2)point - mouse).sqrMagnitude;
                if (point.z <= 0f || distance > hitRadiusSquared) continue;
                // 본이 겹쳐도 같은 점을 다시 클릭하면 방금 바꾼 가지를 전환한다.
                if (pair.Key == m_lastClickedBone && (mouse - m_lastBoneClickPosition).sqrMagnitude <= 1f) return pair.Key;
                if (distance > bestDistance) continue;
                int id = pair.Value.source.GetInstanceID();
                if (distance == bestDistance && (point.z > bestDepth || (point.z == bestDepth && id >= bestId))) continue;
                nearest = pair.Key;
                bestDistance = distance;
                bestDepth = point.z;
                bestId = id;
            }
            return nearest;
        }
    }
}
