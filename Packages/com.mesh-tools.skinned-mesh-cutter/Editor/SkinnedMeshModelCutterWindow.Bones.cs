using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    public sealed partial class SkinnedMeshModelCutterWindow
    {
        private int m_boneSide;
        private string m_boneReport;

        private void DrawBoneSettings()
        {
            bool enabled = EditorGUILayout.ToggleLeft("출력에 원본 본 연결 저장", m_modelSettings.ExportBoneMap);
            if (enabled != m_modelSettings.ExportBoneMap)
            {
                RecordSettings();
                m_modelSettings.ExportBoneMap = enabled;
                MarkPreviewDirty();
            }
            if (!enabled) return;
            int side = GUILayout.Toolbar(m_boneSide, new[] { "PART 본", "REMAIN 본" });
            if (side != m_boneSide) { m_boneSide = side; m_boneReport = null; }
            var paths = m_modelSettings.BoneExclusions(side == 0);
            EditorGUILayout.HelpBox("제외할 가지의 루트를 추가하세요. 스키닝에 쓰이는 본과 그 상위 경로는 항상 보존합니다.", MessageType.Info);
            var add = (Transform)EditorGUILayout.ObjectField("제외할 가지 추가", null, typeof(Transform), true);
            if (add != null)
            {
                if (add == m_model.transform || !add.IsChildOf(m_model.transform))
                    ShowNotification(new GUIContent("모델 하위의 본을 선택하세요."));
                else
                {
                    string path = AnimationUtility.CalculateTransformPath(add, m_model.transform);
                    if (!paths.Contains(path)) SetExclusions(paths.Append(path).ToArray());
                }
            }
            foreach (string path in paths)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(path);
                    if (GUILayout.Button("제거", GUILayout.Width(48)))
                        SetExclusions(paths.Where(value => value != path).ToArray());
                }
            }
            if (GUILayout.Button("현재 절단 결과의 본 미리보기"))
            {
                try
                {
                    var plan = PreviewBonePlan(side == 0);
                    m_boneReport = string.Join("\n", plan.Entries.Select(pair =>
                        (pair.Key == m_model.transform ? m_model.name : AnimationUtility.CalculateTransformPath(pair.Key, m_model.transform))
                        + "  ·  " + BoneReasonLabel(pair.Value)).OrderBy(line => line, StringComparer.Ordinal));
                    if (m_boneReport.Length == 0) m_boneReport = "이쪽에 출력할 메시가 없습니다.";
                }
                catch (Exception error) { m_boneReport = error.Message; }
            }
            if (m_boneReport != null) EditorGUILayout.HelpBox(m_boneReport, MessageType.None);
        }

        private void SetExclusions(string[] paths)
        {
            RecordSettings();
            if (m_boneSide == 0) m_modelSettings.ExcludedPartBoneBranches = paths;
            else m_modelSettings.ExcludedRemainingBoneBranches = paths;
            MarkPreviewDirty();
        }

        private static string BoneReasonLabel(SkinnedMeshCutBonePlan.Reason reason)
        {
            switch (reason)
            {
                case SkinnedMeshCutBonePlan.Reason.SkinWeight: return "스키닝 가중치";
                case SkinnedMeshCutBonePlan.Reason.RootBone: return "스킨 루트";
                case SkinnedMeshCutBonePlan.Reason.Renderer: return "렌더러";
                case SkinnedMeshCutBonePlan.Reason.RetainedBranch: return "유지한 가지";
                default: return "상위 경로";
            }
        }

        protected override void MarkPreviewDirty()
        {
            m_boneReport = null;
            base.MarkPreviewDirty();
        }

        private SkinnedMeshCutBonePlan NewBonePlan(bool part)
            => new SkinnedMeshCutBonePlan(m_model.transform, ModelRenderers(), m_modelSettings.BoneExclusions(part));

        public SkinnedMeshCutBonePlan PreviewBonePlan(bool part)
        {
            FlushModelMasks();
            var sources = SelectedRenderers();
            var authors = sources.Select(AuthorRenderer).ToArray();
            m_previewStage?.SamplePose(m_poseClip, m_poseTime);
            var plan = NewBonePlan(part);
            var settings = BuildSettings();
            for (int i = 0; i < sources.Length; i++)
                using (var result = SkinnedMeshCutMultiSource.Cut(settings, AuthoringSource(), authors[i], RendererMask(sources[i])))
                {
                    var cut = part ? result.Part : result.Remainder;
                    if (cut != null) plan.AddRenderer(sources[i], SkinnedMeshCutExportMesh.GetUsedBoneIndices(cut));
                }
            plan.IncludeRetainedBranches();
            return plan;
        }
    }
}
