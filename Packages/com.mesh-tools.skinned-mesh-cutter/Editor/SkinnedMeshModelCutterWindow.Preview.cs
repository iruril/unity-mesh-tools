using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    public sealed partial class SkinnedMeshModelCutterWindow
    {
        private readonly SkinnedMeshCutModelPreview m_modelPreview = new SkinnedMeshCutModelPreview();
        private double m_sourcePreviewAt = -1d;
        private UnityEngine.Object m_sourcePreviewStage;
        private string m_sourcePreviewDisplay;
        private object m_sourcePreviewResult;

        private void ClearModelPreview() => m_modelPreview.Clear();

        protected override void RefreshCutPreview()
        {
            FlushModelMasks();
            ClearPreview();
            m_previewDirty = false;
            m_previewError = GetSourceError();
            if (m_previewError != null) { Repaint(); return; }
            try
            {
                if (!IsPreviewSourceSelected(m_source))
                {
                    m_sourcePreviewAt = -1d;
                    UpdateStageResult();
                    Repaint();
                    SceneView.RepaintAll();
                    return;
                }
                foreach (var skin in ModelRenderers().Where(IsPreviewSourceSelected)) AuthorRenderer(skin);
                m_previewStage?.SamplePose(m_poseClip, m_poseTime);
                m_previewResult = SkinnedMeshCutMultiSource.Cut(BuildSettings(), AuthoringSource(), AuthoringSource(), RendererMask(m_source));
                m_previewBoundary = m_previewResult.Boundary;
                m_capUvPreview = m_previewResult.CapUvs;
                UpdateStageResult();
            }
            catch (Exception error) { m_previewError = error.Message; }
            Repaint();
            SceneView.RepaintAll();
        }

        protected override void UpdateStageResult()
        {
            UpdateModelPreview();
        }

        private void UpdateModelPreview()
        {
            if (m_model == null) return;
            if (m_previewStage == null)
            {
                ClearModelPreview();
                m_sourcePreviewStage = null;
                return;
            }
            if ((m_previewDirty && !m_maskBrushEnabled) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            string display = m_showResult + ":" + m_selectColliders + ":" + m_maskBrushEnabled + ":" + m_checkerPreview + ":" + m_previewSeparation;
            if (m_sourcePreviewStage == m_previewStage && m_sourcePreviewAt == m_previewRequestedAt
                && m_sourcePreviewDisplay == display && ReferenceEquals(m_sourcePreviewResult, m_previewResult)) return;
            m_sourcePreviewStage = m_previewStage;
            m_sourcePreviewAt = m_previewRequestedAt;
            m_sourcePreviewDisplay = display;
            m_sourcePreviewResult = m_previewResult;
            DrawSelectedModelPreview(m_modelPreview, ModelRenderers().Where(IsPreviewSourceSelected).ToArray(),
                AuthorRenderer, RendererMask, skin => RendererPath(skin) == m_maskRendererPath ? MaskEditor(skin) : null,
                m_showResult && !m_selectColliders);
            Repaint();
            SceneView.RepaintAll();
        }

    }
}
