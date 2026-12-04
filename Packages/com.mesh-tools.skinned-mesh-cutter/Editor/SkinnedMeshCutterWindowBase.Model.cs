using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    public partial class SkinnedMeshCutterWindowBase
    {
        /// <summary>선택된 원본만 포즈·절단·마스크로 표시한다. 오류 시에도 같은 선택을 유지한다.</summary>
        protected void DrawSelectedModelPreview(SkinnedMeshCutModelPreview preview, SkinnedMeshRenderer[] selected,
            Func<SkinnedMeshRenderer, SkinnedMeshRenderer> authorRenderer,
            Func<SkinnedMeshRenderer, SkinnedMeshCutMaskMode[]> triangleMask,
            Func<SkinnedMeshRenderer, SkinnedMeshCutMaskEditor> activeMask, bool showResult)
        {
            preview.Clear();
            m_previewStage.HideModelRenderers();
            try
            {
                var authors = selected.Select(authorRenderer).ToArray();
                m_previewStage.SamplePose(m_poseClip, m_poseTime);
                m_previewStage.HideModelRenderers();
                if (selected.Length == 0) { m_previewError = null; return; }
                var settings = BuildSettings();
                Material cap = m_partCapMaterial != null ? m_partCapMaterial
                    : m_capMaterialOverride != null ? m_capMaterialOverride : SkinnedMeshCutDefaults.instance.CapMaterial;
                if (m_checkerPreview || cap == null) { EnsureCheckerMaterial(); cap = m_checkerMaterial; }
                for (int i = 0; i < selected.Length; i++)
                {
                    var source = selected[i];
                    var author = authors[i];
                    var mask = m_maskBrushEnabled ? activeMask(source) : null;
                    if (mask != null)
                    {
                        if (mask.DisplayMesh != null) preview.AddMask(source, author, mask.DisplayMesh, mask.DisplayMaterials);
                    }
                    else if (!showResult || m_maskBrushEnabled)
                        Add(author.sharedMesh, null, Vector3.zero, "MODEL");
                    else
                    {
                        using (var cut = SkinnedMeshCutMultiSource.Cut(settings, AuthoringSource(), author, triangleMask(source)))
                        {
                            Vector3 offset = settings.Rotation * Vector3.forward * m_previewSeparation;
                            Add(cut.Part, cap, offset, "PART");
                            Add(cut.Remainder, !m_checkerPreview && m_remainingCapMaterial != null
                                ? m_remainingCapMaterial : cap, -offset, "REMAIN");
                        }
                    }

                    void Add(Mesh mesh, Material material, Vector3 offset, string suffix)
                    {
                        if (mesh != null) preview.Add(source, author, mesh, ModelOutputMaterials(source, mesh, material),
                            offset, suffix, showDisabledSource: true);
                    }
                }
                m_previewError = null;
            }
            catch (Exception error)
            {
                preview.Clear();
                m_previewStage.HideModelRenderers();
                foreach (var skin in selected) m_previewStage.IncludeRenderer(skin).enabled = true;
                m_previewError = error.Message;
            }
        }

        /// <summary>원본 표면 재질을 보존하고 추가된 절단면에 캡 재질을 적용합니다.</summary>
        protected Material[] ModelOutputMaterials(SkinnedMeshRenderer source, Mesh mesh, Material cap)
        {
            var original = source == m_source ? SurfaceMaterials() : ResolveSurfaceMaterials(source, SurfaceMaterialOwner);
            var materials = new Material[mesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++)
                materials[i] = i < source.sharedMesh.subMeshCount
                    ? original.Length > 0 ? original[Mathf.Min(i, original.Length - 1)] : null : cap;
            return materials;
        }

        /// <summary>원본 계층·렌더러 설정을 보존하며 출력 본을 다시 연결합니다.</summary>
        protected SkinnedMeshRenderer CreateModelOutputRenderer(SkinnedMeshRenderer source,
            SkinnedMeshRenderer author, Mesh mesh, int[] boneIndices, Transform root, Matrix4x4 toOutput,
            Dictionary<Transform, Transform> map, Transform fallbackRootBone, Material cap)
        {
            return CreateModelOutputRenderer(source, author, mesh, boneIndices, root, toOutput, map, fallbackRootBone, cap, true);
        }

        protected SkinnedMeshRenderer CreateModelOutputRenderer(SkinnedMeshRenderer source,
            SkinnedMeshRenderer author, Mesh mesh, int[] boneIndices, Transform root, Matrix4x4 toOutput,
            Dictionary<Transform, Transform> map, Transform fallbackRootBone, Material cap, bool keepAccessoryBones)
        {
            Transform node = CloneTransformPath(author.transform, root, toOutput, map);
            var output = node.gameObject.AddComponent<SkinnedMeshRenderer>();
            EditorUtility.CopySerialized(author, output);
            output.sharedMesh = mesh;
            output.bones = boneIndices.Select(index => CloneTransformPath(author.bones[index], root, toOutput, map)).ToArray();
            output.rootBone = author.rootBone != null
                ? CloneTransformPath(author.rootBone, root, toOutput, map) : fallbackRootBone;
            // 이 출력에 면이 남은 부속 스킨만 수동 설정용 본 계층을 보존한다.
            if (keepAccessoryBones && SkinnedMeshCutModelUtility.GetAccessoryBoneRoot(source, m_source) != null)
                foreach (Transform bone in author.rootBone.GetComponentsInChildren<Transform>(true))
                    CloneTransformPath(bone, root, toOutput, map);
            output.sharedMaterials = ModelOutputMaterials(source, mesh, cap);
            output.enabled = source.enabled;
            return output;
        }
    }
}
