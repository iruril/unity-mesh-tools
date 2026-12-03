using System;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    /// <summary>하나의 원본 스킨에서 마스크의 원본 삼각형 번호를 유지하며 여러 모듈을 순서대로 꺼냅니다.</summary>
    public sealed class SkinnedMeshCutSequence : IDisposable
    {
        private readonly Mesh m_original;
        private readonly int m_triangleCount;
        private int[] m_origins;
        private SkinnedMeshRenderer m_work;
        private bool m_started;
        private bool m_disposed;
        public Mesh Remainder { get; private set; }

        public SkinnedMeshCutSequence(Mesh original)
        {
            m_original = original != null ? original : throw new ArgumentNullException(nameof(original));
            for (int i = 0; i < original.subMeshCount; i++)
                m_triangleCount += checked((int)original.GetIndexCount(i) / 3);
        }

        /// <summary>PART는 호출자가 소유합니다. 남은 메시는 다음 호출 또는 Dispose 전까지 유효합니다.</summary>
        public SkinnedMeshCutEngine.Result Cut(SkinnedMeshCutEngine.Settings settings,
            SkinnedMeshRenderer reference, SkinnedMeshRenderer source, SkinnedMeshCutMaskMode[] mask = null)
        {
            if (m_disposed) throw new ObjectDisposedException(nameof(SkinnedMeshCutSequence));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (source == null || source.sharedMesh != m_original)
                throw new ArgumentException("원본 스킨이 바뀌었습니다.", nameof(source));
            var originalMask = mask ?? (source == reference ? settings.TriangleMask : null);
            if (originalMask != null && originalMask.Length != 0 && originalMask.Length != m_triangleCount)
                throw new ArgumentException("원본 메시와 삼각형 마스크 크기가 다릅니다.", nameof(mask));
            if (m_started && Remainder == null)
                return new SkinnedMeshCutEngine.Result(null, null, Array.Empty<Vector3>(), 0, Array.Empty<Vector3>(), 0, null);
            var input = source;
            if (m_started)
            {
                if (m_work == null)
                {
                    var go = new GameObject("Skeletal Mesh Cutter • Remainder") { hideFlags = HideFlags.HideAndDontSave };
                    m_work = go.AddComponent<SkinnedMeshRenderer>();
                    m_work.enabled = false;
                }
                m_work.transform.SetParent(source.transform, false);
                m_work.sharedMesh = Remainder;
                m_work.bones = source.bones;
                m_work.rootBone = source.rootBone;
                m_work.quality = source.quality;
                for (int i = 0; i < Remainder.blendShapeCount; i++)
                {
                    int index = m_original.GetBlendShapeIndex(Remainder.GetBlendShapeName(i));
                    if (index >= 0) m_work.SetBlendShapeWeight(i, source.GetBlendShapeWeight(index));
                }
                input = m_work;
                if (originalMask != null && originalMask.Length != 0 && m_origins != null)
                {
                    mask = new SkinnedMeshCutMaskMode[m_origins.Length];
                    for (int i = 0; i < mask.Length; i++)
                        if (m_origins[i] >= 0) mask[i] = originalMask[m_origins[i]];
                }
                else mask = originalMask;
            }
            var result = SkinnedMeshCutMultiSource.CutTracked(settings, reference, input, mask);
            var next = result.RemainderOrigins;
            // 전체 유지 경로는 삼각형 순서가 같으므로 기존 표를 그대로 사용한다.
            if (next != null)
            {
                if (m_origins != null)
                    for (int i = 0; i < next.Length; i++)
                        if (next[i] >= 0) next[i] = m_origins[next[i]];
                m_origins = next;
            }
            if (Remainder != null) UnityEngine.Object.DestroyImmediate(Remainder);
            Remainder = result.Remainder;
            result.RemainderOwnedBySequence = true;
            m_started = true;
            return result;
        }

        public void Dispose()
        {
            if (m_work != null) UnityEngine.Object.DestroyImmediate(m_work.gameObject);
            if (Remainder != null) UnityEngine.Object.DestroyImmediate(Remainder);
            m_disposed = true;
            m_work = null;
            Remainder = null;
        }
    }
}
