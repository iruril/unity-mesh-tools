using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    public sealed partial class SkinnedMeshModelCutterWindow
    {
        private int m_boneSide;
        protected override SkinnedMeshCutBonePlan BuildSceneBonePlan()
            => m_modelSettings != null && m_modelSettings.ExportBoneMap ? PreviewBonePlan(m_boneSide == 0) : null;

        protected override int SceneBonePreviewSide => m_selectColliders ? 0 : m_boneSide == 0 ? 1 : -1;

        protected override void StoreSceneBoneExclusions(Transform[] branches)
            => SetExclusions(branches.Select(t => AnimationUtility.CalculateTransformPath(t, m_model.transform))
                .OrderBy(path => path, System.StringComparer.Ordinal).ToArray());

        private void DrawBoneSettings()
        {
            bool enabled = EditorGUILayout.ToggleLeft("출력에 원본 본 연결 저장", m_modelSettings.ExportBoneMap);
            if (enabled != m_modelSettings.ExportBoneMap)
            {
                RecordSettings();
                m_modelSettings.ExportBoneMap = enabled;
                if (!enabled) StopSceneBonePreview();
                MarkPreviewDirty();
            }
            if (!enabled) return;
            int side = GUILayout.Toolbar(m_boneSide, new[] { "PART 본", "REMAIN 본" });
            if (side != m_boneSide) { m_boneSide = side; MarkPreviewDirty(); }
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
            if (GUILayout.Button(SceneBonePreviewVisible ? "씬에서 영향 본 숨기기" : "씬에서 영향 본 보기"))
            {
                if (SceneBonePreviewVisible) StopSceneBonePreview();
                else
                {
                    StopColliderSelection();
                    StopModelPainting();
                    StartSceneBonePreview();
                }
            }
        }

        private void SetExclusions(string[] paths)
        {
            RecordSettings();
            if (m_boneSide == 0) m_modelSettings.ExcludedPartBoneBranches = paths;
            else m_modelSettings.ExcludedRemainingBoneBranches = paths;
            MarkPreviewDirty();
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
