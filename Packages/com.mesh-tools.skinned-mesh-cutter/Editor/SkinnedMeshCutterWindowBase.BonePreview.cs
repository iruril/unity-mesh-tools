using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Reason = MeshTools.Dismemberment.Editor.SkinnedMeshCutBonePlan.Reason;
using BranchToggle = MeshTools.Dismemberment.Editor.SkinnedMeshCutBonePlan.BranchToggle;

namespace MeshTools.Dismemberment.Editor
{
    public partial class SkinnedMeshCutterWindowBase
    {
        private readonly Dictionary<Transform, Reason> m_sceneBones = new Dictionary<Transform, Reason>();
        private readonly Dictionary<Transform, (Transform source, BranchToggle toggle)> m_bonePoints
            = new Dictionary<Transform, (Transform, BranchToggle)>();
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
            m_sceneBones.Clear();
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
            m_sceneBones.Clear();
            m_bonePoints.Clear();
            m_sceneBonePlan = null;
            try
            {
                var plan = BuildSceneBonePlan();
                if (plan == null) { StopSceneBonePreview(); return; }
                bool addedPath = false;
                foreach (var source in plan.Entries.Keys.Union(plan.ExcludedBranches))
                {
                    var clone = m_previewStage.Map(source);
                    if (clone == null)
                    {
                        clone = m_previewStage.IncludePath(source);
                        addedPath = true;
                    }
                    m_bonePoints.Add(clone, (source, plan.GetBranchToggle(source)));
                    if (plan.Entries.TryGetValue(source, out var reason)) m_sceneBones.Add(clone, reason);
                }
                if (addedPath) m_previewStage.SamplePose(m_poseClip, m_poseTime);
                m_boneSeparationNormal = BuildSettings().Rotation * Vector3.forward;
                m_sceneBonePlan = plan;
                m_sceneBoneStatus = m_sceneBones.Count == 0 ? "표시할 본이 없습니다." : null;
            }
            catch (Exception error)
            {
                m_sceneBones.Clear();
                m_bonePoints.Clear();
                m_sceneBoneStatus = error.Message;
            }
            m_sceneBonesDirty = false;
            SceneView.RepaintAll();
        }

        private static readonly Color[] BoneColors = {
            new Color(0.84f, 0.86f, 0.90f), new Color(1f, 0.72f, 0.20f), new Color(0.94f, 0.52f, 1f),
            new Color(0.43f, 1f, 0.45f), new Color(0.18f, 0.85f, 1f)
        };
        private static readonly string[] BoneRoles = { "상위 경로", "보조 가지", "렌더러", "스킨 루트", "스키닝 가중치" };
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
            Transform readOnlyPoint = null;
            float readOnlyDistance = 64f;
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
                        if (hovered == null)
                        {
                            float distance = ((Vector2)point - ev.mousePosition).sqrMagnitude;
                            if (distance < readOnlyDistance) { readOnlyDistance = distance; readOnlyPoint = bone; }
                        }
                        bool retained = m_sceneBones.TryGetValue(bone, out var reason);
                        using (new Handles.DrawingScope(retained ? BoneColors[(int)reason] : ExclusionColor))
                        {
                            if (retained && bone.parent != null && m_sceneBones.ContainsKey(bone.parent))
                                Handles.DrawAAPolyLine(2f, bone.parent.position + offset, position);
                            float radius = HandleUtility.GetHandleSize(position) * 0.055f;
                            if (retained) Handles.DrawSolidDisc(position, view.camera.transform.forward, radius);
                            if (pair.Value.toggle == BranchToggle.Include || m_sceneBonePlan.ExcludedBranches.Contains(pair.Value.source))
                                using (new Handles.DrawingScope(ExclusionColor))
                                    Handles.DrawWireDisc(position, view.camera.transform.forward, radius * 1.7f);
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
                if (hovered != null) detail = hovered.name +
                    (m_bonePoints[hovered].toggle == BranchToggle.Include ? " · 클릭하면 포함" : " · 클릭하면 자식 가지 자르기");
                else if (readOnlyPoint != null) detail = readOnlyPoint.name + " · " +
                    (m_sceneBones.TryGetValue(readOnlyPoint, out var reason) ? BoneRoles[(int)reason] : "제외 가지");
                const float width = 168f;
                GUI.Box(new Rect(12f, 12f, width, 156f), GUIContent.none, EditorStyles.helpBox);
                GUI.Label(new Rect(20f, 15f, width - 12f, 20f), "영향 본", EditorStyles.boldLabel);
                for (int i = 0; i < BoneRoles.Length; i++)
                {
                    float y = 37f + 17f * i;
                    EditorGUI.DrawRect(new Rect(22f, y + 4f, 9f, 9f), BoneColors[i]);
                    GUI.Label(new Rect(37f, y, width - 25f, 18f), BoneRoles[i]);
                }
                EditorGUI.DrawRect(new Rect(22f, 126f, 9f, 9f), ExclusionColor);
                GUI.Label(new Rect(37f, 122f, width - 25f, 18f), "제외 가지");
                GUI.Label(new Rect(20f, 143f, width - 12f, 18f), "클릭으로 자르기 / 다시 포함", EditorStyles.miniLabel);
                if (detail != null)
                {
                    var content = new GUIContent(detail);
                    float available = Mathf.Max(80f, view.position.width - 24f);
                    float w = Mathf.Min(available, EditorStyles.helpBox.CalcSize(content).x + 12f);
                    GUI.Box(new Rect(12f, 170f, w, EditorStyles.helpBox.CalcHeight(content, w) + 4f), content, EditorStyles.helpBox);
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
                StoreSceneBoneExclusions(m_sceneBonePlan.ToggleBranch(m_bonePoints[hovered].source));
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
                if (pair.Key == null || pair.Value.toggle == BranchToggle.None) continue;
                var point = HandleUtility.WorldToGUIPointWithDepth(pair.Key.position + offset);
                float distance = ((Vector2)point - mouse).sqrMagnitude;
                if (point.z <= 0f || distance > hitRadiusSquared) continue;
                // 자른 뒤 같은 위치에 자식의 복원 점이 나타나도 같은 점을 다시 클릭해 되돌릴 수 있다.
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
