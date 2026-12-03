using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Reason = MeshTools.Dismemberment.Editor.SkinnedMeshCutBonePlan.Reason;

namespace MeshTools.Dismemberment.Editor
{
    public partial class SkinnedMeshCutterWindowBase
    {
        private readonly Dictionary<Transform, Reason> m_sceneBones = new Dictionary<Transform, Reason>();
        private readonly Dictionary<Transform, Transform> m_boneSources = new Dictionary<Transform, Transform>();
        private SkinnedMeshCutBonePlan m_sceneBonePlan;
        private bool m_sceneBonesDirty;
        private string m_sceneBoneStatus;
        private Vector3 m_boneSeparationNormal;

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
            m_boneSources.Clear();
            m_sceneBonePlan = null;
            m_sceneBoneStatus = null;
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
            m_sceneBones.Clear();
            m_boneSources.Clear();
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
                    m_boneSources.Add(clone, source);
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
                m_boneSources.Clear();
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
            HandleBoneClick(offset);
            if (Event.current.type != EventType.Repaint) return;
            var depthTest = Handles.zTest;
            Transform hovered = null;
            float nearest = 100f;
            try
            {
                Handles.zTest = CompareFunction.Always;
                if (!m_sceneBonesDirty)
                    foreach (var pair in m_boneSources)
                    {
                        var bone = pair.Key;
                        if (bone == null) continue;
                        var position = bone.position + offset;
                        var point = HandleUtility.WorldToGUIPointWithDepth(position);
                        if (point.z <= 0f) continue;
                        bool retained = m_sceneBones.TryGetValue(bone, out var reason);
                        using (new Handles.DrawingScope(retained ? BoneColors[(int)reason] : ExclusionColor))
                        {
                            if (retained && bone.parent != null && m_sceneBones.ContainsKey(bone.parent))
                                Handles.DrawAAPolyLine(2f, bone.parent.position + offset, position);
                            float radius = HandleUtility.GetHandleSize(position) * 0.055f;
                            if (retained) Handles.DrawSolidDisc(position, view.camera.transform.forward, radius);
                            if (m_sceneBonePlan.ExcludedBranches.Contains(pair.Value))
                                using (new Handles.DrawingScope(ExclusionColor))
                                    Handles.DrawWireDisc(position, view.camera.transform.forward, radius * 1.7f);
                        }
                        float distance = ((Vector2)point - Event.current.mousePosition).sqrMagnitude;
                        if (distance < nearest) { nearest = distance; hovered = bone; }
                    }
            }
            finally { Handles.zTest = depthTest; }

            Handles.BeginGUI();
            try
            {
                string detail = m_sceneBonesDirty ? "계산 중…" : m_sceneBoneStatus;
                if (hovered != null) detail = hovered.name + " · " +
                    (m_sceneBones.TryGetValue(hovered, out var reason) ? BoneRoles[(int)reason] : "제외 가지");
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
                GUI.Label(new Rect(20f, 143f, width - 12f, 18f), "본 점 클릭 · 자식 가지 편집", EditorStyles.miniLabel);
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

        private void HandleBoneClick(Vector3 offset)
        {
            var ev = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (m_sceneBonesDirty || m_sceneBonePlan == null || ev.alt || m_maskBrushEnabled
                || Tools.current == Tool.View || GUIUtility.hotControl != 0) return;
            if (ev.type != EventType.Layout && (ev.type != EventType.MouseDown || ev.button != 0
                || HandleUtility.nearestControl != id)) return;
            var hits = new List<Transform>();
            foreach (var pair in m_boneSources)
            {
                if (pair.Key == null) continue;
                var p = HandleUtility.WorldToGUIPointWithDepth(pair.Key.position + offset);
                if (p.z > 0 && ((Vector2)p - ev.mousePosition).sqrMagnitude <= 64f)
                    hits.Add(pair.Value);
            }
            if (hits.Count == 0) return;
            if (ev.type == EventType.Layout) { HandleUtility.AddControl(id, 0f); return; }
            var plan = m_sceneBonePlan;
            var menu = new GenericMenu();
            foreach (var bone in hits)
            {
                string prefix = hits.Count == 1 ? "" : AnimationUtility.CalculateTransformPath(bone, null).Replace("/", " › ") + "/";
                if (hits.Count == 1) menu.AddDisabledItem(new GUIContent(bone.name));
                bool blocked = plan.ExcludedBranches.Any(root => bone.IsChildOf(root));
                if (plan.ExcludedBranches.Contains(bone))
                    Add("이 제외 가지 복원", true, () => plan.ExcludedBranches.Where(t => t != bone).ToArray());
                bool children = bone.childCount > 0 && !blocked;
                Add("자식 가지 포함", children, () => plan.EditChildBranches(bone, true));
                Add("자식 가지 스트립", children, () => plan.EditChildBranches(bone, false));
                void Add(string label, bool enabled, Func<Transform[]> edit)
                {
                    var item = new GUIContent(prefix + label);
                    if (!enabled) { menu.AddDisabledItem(item); return; }
                    menu.AddItem(item, false, () =>
                    {
                        if (m_sceneBonesDirty || m_sceneBonePlan != plan) return;
                        try { StoreSceneBoneExclusions(edit()); MarkPreviewDirty(); }
                        catch (Exception error) { ShowNotification(new GUIContent(error.Message)); }
                        Repaint();
                    });
                }
            }
            menu.ShowAsContext();
            ev.Use();
        }
    }
}
